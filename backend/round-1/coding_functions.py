# coding_functions.py
# All helper functions, business logic, and utilities for coding routes

from pymongo import MongoClient
from bson import ObjectId
from datetime import datetime
import os
import uuid
import time
import json
import logging
import requests
import asyncio
import random
import subprocess
import tempfile
import shutil
from pathlib import Path
from dotenv import load_dotenv
from enum import Enum

load_dotenv()

# Configure logging
logging.basicConfig(level=logging.INFO)
logger = logging.getLogger(__name__)

# MongoDB configuration
mongo_uri = os.getenv("MONGO_URI")
client = MongoClient(mongo_uri)
db = client["ProctorLockExamNext"]
collection = db["coding_questions"]

# Judge0 configuration
JUDGE0_URL = os.getenv("JUDGE0_URL")
RAPIDAPI_KEY = os.getenv("RAPIDAPI_KEY")

# Judge0 Language IDs
LANGUAGE_MAPPING = {
    'python': 71,  # Python 3.8.1
    'java': 62,    # Java 13.0.1
    'javascript': 63,  # JavaScript (Node.js 12.14.0)
    'c': 50,       # C (GCC 9.2.0)
    'cpp': 54,     # C++ 17
}

def setup_database():
    """Setup database indexes and constraints"""
    try:
        # Check if the index already exists to avoid conflicts
        existing_indexes = collection.list_indexes()
        index_names = [index['name'] for index in existing_indexes]
        
        # Only drop the problematic index if it exists and is causing issues
        if "id_1" in index_names:
            try:
                collection.drop_index("id_1")
                logger.info("Dropped problematic id index")
            except Exception as drop_error:
                logger.warning(f"Could not drop id index: {drop_error}")
        
        # Only create the new index if it doesn't already exist
        if "id_1" not in index_names:
            try:
                collection.create_index([("id", 1)], unique=True, sparse=True)
                logger.info("Created sparse unique index on id field")
            except Exception as create_error:
                logger.warning(f"Could not create id index: {create_error}")
        else:
            logger.info("Index already exists, skipping creation")
        
    except Exception as e:
        logger.warning(f"Could not setup database indexes: {e}")

def convert_objectid_to_string(obj):
    """Convert ObjectId and datetime to string for JSON serialization"""
    if isinstance(obj, ObjectId):
        return str(obj)
    elif isinstance(obj, datetime):
        return obj.isoformat()
    elif isinstance(obj, dict):
        return {k: convert_objectid_to_string(v) for k, v in obj.items()}
    elif isinstance(obj, list):
        return [convert_objectid_to_string(item) for item in obj]
    return obj

def get_all_questions():
    """Get all available coding questions"""
    try:
        questions = list(collection.find())
        questions = convert_objectid_to_string(questions)
        return questions
    except Exception as e:
        logger.error(f"Error getting questions: {str(e)}")
        raise e

def get_random_questions(count=2):
    """Get random coding questions with only sample test cases"""
    try:
        questions = list(collection.aggregate([{'$sample': {'size': count}}]))
        
        # Filter out hidden test cases and keep only sample test cases
        for question in questions:
            if 'test_cases' in question:
                # Keep only sample test cases
                sample_test_cases = [tc for tc in question['test_cases'] if tc.get('is_sample', False)]
                question['test_cases'] = sample_test_cases
                logger.info(f"Question '{question.get('title', 'Unknown')}': Kept {len(sample_test_cases)} sample test cases")
        
        questions = convert_objectid_to_string(questions)
        return questions
    except Exception as e:
        logger.error(f"Error getting random questions: {str(e)}")
        raise e

def get_sample_test_cases(question_id):
    """Get sample test cases for a specific question"""
    try:
        q = collection.find_one({'_id': ObjectId(question_id)})
        if not q:
            raise ValueError("Question not found")
        sample_cases = [tc for tc in q.get('test_cases', []) if tc.get('is_sample')]
        sample_cases = convert_objectid_to_string(sample_cases)
        return sample_cases
    except Exception as e:
        logger.error(f"Error getting sample test cases: {str(e)}")
        raise e

def create_question(question_data):
    """Create a new coding question"""
    try:
        logger.info(f"Creating question: {question_data['title']}")
        logger.info(f"Sample test cases: {len(question_data.get('sample_test_cases', []))}")
        logger.info(f"Hidden test cases: {len(question_data.get('hidden_test_cases', []))}")
        
        # Convert test cases format if needed
        test_cases = []
        
        if question_data.get('test_cases'):
            # If test_cases is provided directly, use it
            test_cases = question_data['test_cases']
        else:
            # Convert from sample_test_cases and hidden_test_cases format
            if question_data.get('sample_test_cases'):
                for i, test_case in enumerate(question_data['sample_test_cases']):
                    test_cases.append({
                        '_id': ObjectId(),
                        'input': test_case['input'],
                        'expected_output': test_case['output'],
                        'is_sample': True,
                        'test_case_number': i + 1
                    })
            
            if question_data.get('hidden_test_cases'):
                start_number = len(question_data.get('sample_test_cases', [])) + 1
                for i, test_case in enumerate(question_data['hidden_test_cases']):
                    test_cases.append({
                        '_id': ObjectId(),
                        'input': test_case['input'],
                        'expected_output': test_case['output'],
                        'is_sample': False,
                        'test_case_number': start_number + i
                    })
        
        # Check if question with this id already exists
        if question_data.get('id') is not None:
            existing_question = collection.find_one({'id': question_data['id']})
            if existing_question:
                raise ValueError(f"Question with id {question_data['id']} already exists")
        
        question_doc = {
            '_id': ObjectId(),
            'id': question_data.get('id'),
            'title': question_data['title'],
            'description': question_data['description'],
            'level': question_data['level'],
            'input_format': question_data['input_format'],
            'output_format': question_data['output_format'],
            'test_cases': test_cases,
            'core_concept': question_data.get('core_concept'),
            'main_logic': question_data.get('main_logic'),
            'created_at': datetime.utcnow(),
            'updated_at': datetime.utcnow()
        }
        
        try:
            result = collection.insert_one(question_doc)
            question_doc['_id'] = str(result.inserted_id)
            question_doc['created_at'] = question_doc['created_at'].isoformat()
            question_doc['updated_at'] = question_doc['updated_at'].isoformat()
            
            # Convert ObjectIds in test_cases to strings
            question_doc = convert_objectid_to_string(question_doc)
            # logger.info(f"Question created successfully with ID: {question_doc['_id']}")
            # logger.info(f"Test cases count: {len(question_doc.get('test_cases', []))}")
            
            return question_doc
        except Exception as insert_error:
            if "duplicate key error" in str(insert_error).lower():
                logger.error(f"Duplicate key error: {str(insert_error)}")
                raise ValueError("Question with this ID already exists")
            else:
                raise insert_error
    except Exception as e:
        logger.error(f"Error creating question: {str(e)}")
        raise e

def get_single_question(question_id):
    """Get a single coding question by ID"""
    try:
        q = collection.find_one({'_id': ObjectId(question_id)})
        if not q:
            raise ValueError("Question not found")
        q = convert_objectid_to_string(q)
        return q
    except Exception as e:
        logger.error(f"Error getting question: {str(e)}")
        raise e

def update_question(question_id, update_data):
    """Update a single coding question"""
    try:
        update_fields = {}
        if update_data.get('title') is not None:
            update_fields['title'] = update_data['title']
        if update_data.get('description') is not None:
            update_fields['description'] = update_data['description']
        if update_data.get('level') is not None:
            update_fields['level'] = update_data['level']
        if update_data.get('input_format') is not None:
            update_fields['input_format'] = update_data['input_format']
        if update_data.get('output_format') is not None:
            update_fields['output_format'] = update_data['output_format']
        if update_data.get('test_cases') is not None:
            update_fields['test_cases'] = update_data['test_cases']
        elif update_data.get('sample_test_cases') is not None or update_data.get('hidden_test_cases') is not None:
            # Convert from sample_test_cases and hidden_test_cases format
            test_cases = []
            
            if update_data.get('sample_test_cases'):
                for i, test_case in enumerate(update_data['sample_test_cases']):
                    test_cases.append({
                        '_id': ObjectId(),
                        'input': test_case['input'],
                        'expected_output': test_case['output'],
                        'is_sample': True,
                        'test_case_number': i + 1
                    })
            
            if update_data.get('hidden_test_cases'):
                start_number = len(update_data.get('sample_test_cases', [])) + 1
                for i, test_case in enumerate(update_data['hidden_test_cases']):
                    test_cases.append({
                        '_id': ObjectId(),
                        'input': test_case['input'],
                        'expected_output': test_case['output'],
                        'is_sample': False,
                        'test_case_number': start_number + i
                    })
            
            update_fields['test_cases'] = test_cases
        
        if update_data.get('core_concept') is not None:
            update_fields['core_concept'] = update_data['core_concept']
        if update_data.get('main_logic') is not None:
            update_fields['main_logic'] = update_data['main_logic']
        
        update_fields['updated_at'] = datetime.utcnow()
        
        result = collection.update_one(
            {'_id': ObjectId(question_id)},
            {'$set': update_fields}
        )
        
        if result.matched_count == 0:
            raise ValueError("Question not found")
        
        # Return updated question
        q = collection.find_one({'_id': ObjectId(question_id)})
        q = convert_objectid_to_string(q)
        return q
    except Exception as e:
        logger.error(f"Error updating question: {str(e)}")
        raise e

def delete_question(question_id):
    """Delete a single coding question"""
    try:
        result = collection.delete_one({'_id': ObjectId(question_id)})
        if result.deleted_count == 0:
            raise ValueError("Question not found")
        
        return {
            "status": "success",
            "message": f"Question {question_id} deleted successfully",
            "deleted_count": result.deleted_count
        }
    except Exception as e:
        logger.error(f"Error deleting question: {str(e)}")
        raise e

def delete_all_questions():
    """Delete all coding questions"""
    try:
        result = collection.delete_many({})
        # Reset the database setup after clearing
        setup_database()
        return {
            "status": "success",
            "message": f"All questions deleted successfully",
            "deleted_count": result.deleted_count
        }
    except Exception as e:
        logger.error(f"Error deleting all questions: {str(e)}")
        raise e

def bulk_update_questions(updates):
    """Bulk update coding questions"""
    try:
        # This is a placeholder for bulk update functionality
        # You can implement specific bulk update logic here
        return {
            "status": "success",
            "message": "Bulk update completed",
            "updated_count": 0
        }
    except Exception as e:
        logger.error(f"Error bulk updating questions: {str(e)}")
        raise e

def check_judge0_status():
    """Check Judge0 status and supported languages"""
    try:
        # RapidAPI headers
        headers = {
            "X-RapidAPI-Key": RAPIDAPI_KEY,
            "X-RapidAPI-Host": "judge0-ce.p.rapidapi.com"
        }
        
        # Check if Judge0 is accessible
        response = requests.get(f"{JUDGE0_URL}/about", headers=headers, timeout=5)
        response.raise_for_status()
        
        # Get available languages from Judge0
        lang_response = requests.get(f"{JUDGE0_URL}/languages", headers=headers, timeout=5)
        lang_response.raise_for_status()
        
        return {
            "status": "healthy",
            "judge_type": "judge0",
            "judge0_info": response.json(),
            "supported_languages": list(LANGUAGE_MAPPING.keys())
        }
    except Exception as e:
        logger.error(f"Error checking Judge0 status: {str(e)}")
        return {
            "status": "error",
            "judge_type": "judge0", 
            "error": str(e)
        }

# --- PISTON JUDGE CLASS ---
class Language(Enum):
    PYTHON = 'python'
    CPP = 'cpp'
    JAVA = 'java'
    CSHARP = 'csharp'
    C = 'c'

class CompileRequest:
    def __init__(self, language, code, input_data=None):
        self.language = language
        self.code = code
        self.input_data = input_data
    def get_code_string(self):
        return self.code

class CompileResponse:
    def __init__(self, success, output=None, error=None, execution_time=None):
        self.success = success
        self.output = output
        self.error = error
        self.execution_time = execution_time

class PistonJudge:
    def __init__(self):
        self.api_url = "https://emkc.org/api/v2/piston"
        self.language_map = {
            Language.PYTHON: "python",
            Language.CPP: "cpp",
            Language.JAVA: "java",
            Language.CSHARP: "csharp",
            Language.C: "c"
        }
        self.version_map = {
            Language.PYTHON: "3.10.0",
            Language.CPP: "10.2.0",
            Language.JAVA: "15.0.2",
            Language.CSHARP: "6.12.0",
            Language.C: "10.2.0"
        }
    def _get_extension(self, language):
        return {
            Language.PYTHON: ".py",
            Language.CPP: ".cpp",
            Language.JAVA: ".java",
            Language.CSHARP: ".cs",
            Language.C: ".c"
        }.get(language, "")
    def compile_and_execute(self, request: CompileRequest) -> CompileResponse:
        if request.language not in self.language_map:
            return CompileResponse(
                success=False,
                error=f"Unsupported language: {request.language}"
            )
        code_string = request.get_code_string()
        if request.language == Language.JAVA:
            files = [{"name": "Main.java", "content": code_string}]
        else:
            files = [{"name": f"main{self._get_extension(request.language)}", "content": code_string}]
        submission_data = {
            "language": self.language_map[request.language],
            "version": self.version_map[request.language],
            "files": files,
            "stdin": request.input_data or "",
            "compile_timeout": 10000,
            "run_timeout": 3000,
            "compile_memory_limit": -1,
            "run_memory_limit": -1
        }
        try:
            response = requests.post(
                f"{self.api_url}/execute",
                json=submission_data,
                headers={"Content-Type": "application/json"},
                timeout=30
            )
            if response.status_code == 200:
                result = response.json()
                compile_output = result.get("compile", {})
                run_output = result.get("run", {})
                if compile_output.get("stderr"):
                    return CompileResponse(
                        success=False,
                        error=f"Compilation Error: {compile_output['stderr']}",
                        execution_time=0
                    )
                if run_output.get("stderr") and run_output.get("code", 0) != 0:
                    return CompileResponse(
                        success=False,
                        error=f"Runtime Error: {run_output['stderr']}",
                        execution_time=0
                    )
                return CompileResponse(
                    success=True,
                    output=run_output.get("stdout", ""),
                    execution_time=0
                )
            else:
                return CompileResponse(
                    success=False,
                    error=f"API Error {response.status_code}: {response.text}"
                )
        except requests.RequestException as e:
            return CompileResponse(
                success=False,
                error=f"Network error: {str(e)}"
            )
        except Exception as e:
            return CompileResponse(
                success=False,
                error=f"Unexpected error: {str(e)}"
            )

async def submit_code(question_id, source_code, language):
    """Submit code for evaluation with compilation and execution (using Piston API)"""
    try:
        submission_id = str(uuid.uuid4())
        q = collection.find_one({'_id': ObjectId(question_id)})
        if not q:
            raise ValueError("Question not found")
        test_cases = q.get('test_cases', [])
        results = []
        # Map string language to Language enum
        lang_enum_map = {
            'python': Language.PYTHON,
            'cpp': Language.CPP,
            'java': Language.JAVA,
            'csharp': Language.CSHARP,
            'c': Language.C
        }
        if language not in lang_enum_map:
            raise ValueError(f"Language '{language}' not supported")
        judge = PistonJudge()
        for tc in test_cases:
            compile_req = CompileRequest(
                language=lang_enum_map[language],
                code=source_code,
                input_data=tc['input']
            )
            compile_resp = judge.compile_and_execute(compile_req)
            passed = False
            actual_output = (compile_resp.output or '').strip() if compile_resp.success else ''
            expected_output = tc['expected_output'].strip()
            if compile_resp.success:
                passed = actual_output == expected_output
            results.append({
                'test_case_id': str(tc['_id']),
                'is_sample': tc.get('is_sample', False),
                'status': 'passed' if passed else 'failed',
                'stdout': compile_resp.output or '',
                'stderr': compile_resp.error or '',
                'expected_output': tc['expected_output'],
                'output': compile_resp.output or '',
                'compile_output': '',
                'status_id': 3 if passed else 6,
                'status_description': 'Accepted' if passed else (compile_resp.error or 'Wrong Answer'),
                'time': compile_resp.execution_time or 0
            })
        db.submissions.insert_one({
            '_id': submission_id,
            'question_id': question_id,
            'source_code': source_code,
            'language': language,
            'status': 'completed',
            'results': results,
            'submitted_at': time.time(),
            'completed_at': time.time()
        })
        sample_results = [r for r in results if r['is_sample']]
        hidden_results = [r for r in results if not r['is_sample']]
        response = {
            'submission_id': submission_id,
            'status': 'completed',
            'sample_test_cases': sample_results,
            'hidden_test_cases_passed': [r['test_case_id'] for r in hidden_results if r['status'] == 'passed'],
            'total_test_cases': len(test_cases),
            'passed_test_cases': len([r for r in results if r['status'] == 'passed']),
            'failed_test_cases': len([r for r in results if r['status'] == 'failed'])
        }
        return response
    except Exception as e:
        logger.error(f"Error submitting code: {str(e)}")
        raise e

def autosave_code(question_id, source_code, language):
    """Auto-save draft code"""
    try:
        db.drafts.update_one(
            {
                'question_id': question_id
            },
            {
                '$set': {
                    'source_code': source_code,
                    'language': language,
                    'last_saved': time.time(),
                    'status': 'draft'
                }
            },
            upsert=True
        )
        return {
            'status': 'draft_saved',
            'message': 'Draft saved successfully',
            'timestamp': time.time()
        }
    except Exception as e:
        logger.error(f"Error autosaving draft: {str(e)}")
        raise e

def get_submission_result(submission_id):
    """Get submission results"""
    try:
        sub = db.submissions.find_one({'_id': submission_id})
        if not sub:
            raise ValueError("Submission not found")
        results = sub.get('results', [])
        sample_results = [r for r in results if r.get('is_sample', False)]
        hidden_results = [r for r in results if not r.get('is_sample', False)]
        response = {
            'submission_id': submission_id,
            'status': sub.get('status', 'completed'),
            'sample_test_cases': sample_results,
            'hidden_test_cases_passed': [r['test_case_id'] for r in hidden_results if r['status'] == 'passed']
        }
        response = convert_objectid_to_string(response)
        return response
    except Exception as e:
        logger.error(f"Error fetching submission result: {str(e)}")
        raise e



# Local Judge functionality
class LocalJudge:
    def __init__(self):
        self.temp_dir = Path(tempfile.gettempdir()) / "local_judge"
        self.temp_dir.mkdir(exist_ok=True)
        
        # Language configurations
        self.language_configs = {
            'python': {
                'extension': '.py',
                'compile_cmd': None,  # No compilation needed
                'run_cmd': ['python', '{file}'],
                'timeout': 10
            },
            'java': {
                'extension': '.java',
                'compile_cmd': ['javac', '{file}'],
                'run_cmd': ['java', '-cp', '{dir}', '{classname}'],
                'timeout': 10
            },
            'c': {
                'extension': '.c',
                'compile_cmd': ['gcc', '{file}', '-o', '{exe}'],
                'run_cmd': ['{exe}'],
                'timeout': 10
            },
            'cpp': {
                'extension': '.cpp',
                'compile_cmd': ['g++', '{file}', '-o', '{exe}'],
                'run_cmd': ['{exe}'],
                'timeout': 10
            },
            'javascript': {
                'extension': '.js',
                'compile_cmd': None,  # No compilation needed
                'run_cmd': ['node', '{file}'],
                'timeout': 10
            }
        }
    
    def create_submission(self, source_code, language, stdin="", expected_output="", time_limit=5, memory_limit=512):
        """Create a submission similar to Judge0 API"""
        try:
            submission_id = str(uuid.uuid4())
            
            # Get language config
            if language not in self.language_configs:
                return {
                    'token': submission_id,
                    'status': {'id': 6, 'description': 'Compilation Error'},
                    'compile_output': f'Unsupported language: {language}'
                }
            
            config = self.language_configs[language]
            
            # Create temporary directory for this submission
            submission_dir = self.temp_dir / submission_id
            submission_dir.mkdir(exist_ok=True)
            
            # Create source file
            source_file = submission_dir / f"Main{config['extension']}"
            source_file.write_text(source_code, encoding='utf-8')
            
            # Compile if needed
            compile_output = ""
            if config['compile_cmd']:
                compile_result = self._compile_code(source_file, config, submission_dir)
                if not compile_result['success']:
                    return {
                        'token': submission_id,
                        'status': {'id': 6, 'description': 'Compilation Error'},
                        'compile_output': compile_result['output'],
                        'stderr': compile_result['output']
                    }
                compile_output = compile_result['output']
            
            # Execute code
            execution_result = self._execute_code(source_file, config, submission_dir, stdin, time_limit)
            
            # Cleanup
            shutil.rmtree(submission_dir, ignore_errors=True)
            
            # Determine status
            if execution_result['timeout']:
                status = {'id': 5, 'description': 'Time Limit Exceeded'}
            elif execution_result['error']:
                status = {'id': 11, 'description': 'Runtime Error'}
            elif execution_result['stdout'].strip() == expected_output.strip():
                status = {'id': 3, 'description': 'Accepted'}
            else:
                status = {'id': 4, 'description': 'Wrong Answer'}
            
            return {
                'token': submission_id,
                'status': status,
                'stdout': execution_result['stdout'],
                'stderr': execution_result['stderr'],
                'compile_output': compile_output,
                'time': execution_result['time']
            }
            
        except Exception as e:
            return {
                'token': submission_id,
                'status': {'id': 13, 'description': 'Internal Error'},
                'stderr': str(e)
            }
    
    def _compile_code(self, source_file, config, work_dir):
        """Compile code if compilation is needed"""
        try:
            # Prepare compilation command
            cmd = config['compile_cmd'].copy()
            
            # Replace placeholders
            exe_file = work_dir / "Main.exe"
            classname = source_file.stem
            
            for i, arg in enumerate(cmd):
                cmd[i] = arg.replace('{file}', str(source_file))
                cmd[i] = cmd[i].replace('{exe}', str(exe_file))
                cmd[i] = cmd[i].replace('{dir}', str(work_dir))
                cmd[i] = cmd[i].replace('{classname}', classname)
            
            # Run compilation
            result = subprocess.run(
                cmd,
                cwd=work_dir,
                capture_output=True,
                text=True,
                timeout=30
            )
            
            if result.returncode == 0:
                return {'success': True, 'output': result.stdout}
            else:
                return {'success': False, 'output': result.stderr}
                
        except subprocess.TimeoutExpired:
            return {'success': False, 'output': 'Compilation timeout'}
        except Exception as e:
            return {'success': False, 'output': str(e)}
    
    def _execute_code(self, source_file, config, work_dir, stdin, time_limit):
        """Execute compiled code"""
        try:
            # Prepare execution command
            cmd = config['run_cmd'].copy()
            
            # Replace placeholders
            exe_file = work_dir / "Main.exe"
            classname = source_file.stem
            
            for i, arg in enumerate(cmd):
                cmd[i] = arg.replace('{file}', str(source_file))
                cmd[i] = cmd[i].replace('{exe}', str(exe_file))
                cmd[i] = cmd[i].replace('{dir}', str(work_dir))
                cmd[i] = cmd[i].replace('{classname}', classname)
            
            # Execute with timeout
            start_time = time.time()
            
            result = subprocess.run(
                cmd,
                cwd=work_dir,
                input=stdin,
                capture_output=True,
                text=True,
                timeout=time_limit
            )
            
            execution_time = time.time() - start_time
            
            return {
                'stdout': result.stdout,
                'stderr': result.stderr,
                'error': result.returncode != 0,
                'timeout': False,
                'time': execution_time
            }
            
        except subprocess.TimeoutExpired:
            return {
                'stdout': '',
                'stderr': 'Time limit exceeded',
                'error': True,
                'timeout': True,
                'time': time_limit
            }
        except Exception as e:
            return {
                'stdout': '',
                'stderr': str(e),
                'error': True,
                'timeout': False,
                'time': 0
            }
    
    def check_language_support(self):
        """Check which languages are supported on this system"""
        supported = {}
        
        for lang, config in self.language_configs.items():
            if config['compile_cmd']:
                # Check if compiler is available
                try:
                    cmd = config['compile_cmd'][0]
                    result = subprocess.run([cmd, '--version'], capture_output=True, timeout=5)
                    supported[lang] = result.returncode == 0
                except:
                    supported[lang] = False
            else:
                # Check if interpreter is available
                try:
                    cmd = config['run_cmd'][0]
                    result = subprocess.run([cmd, '--version'], capture_output=True, timeout=5)
                    supported[lang] = result.returncode == 0
                except:
                    supported[lang] = False
        
        return supported

# Question import and management functions
def load_coding_questions_from_json(json_file_path="Coding_questions.json"):
    """Load coding questions from JSON file into MongoDB"""
    try:
        # Clear existing questions
        collection.delete_many({})
        print("Cleared existing coding questions from database")
        
        # Load questions from JSON file
        with open(json_file_path, 'r', encoding='utf-8') as file:
            questions = json.load(file)
        
        print(f"Loaded {len(questions)} questions from JSON file")
        
        # Process and insert questions
        inserted_count = 0
        for question in questions:
            # Convert test cases format
            test_cases = []
            
            # Add sample test cases
            if 'sample_test_cases' in question:
                for i, test_case in enumerate(question['sample_test_cases']):
                    test_cases.append({
                        '_id': ObjectId(),
                        'input': test_case['input'],
                        'expected_output': test_case['output'],
                        'is_sample': True,
                        'test_case_number': i + 1
                    })
            
            # Add hidden test cases
            if 'hidden_test_cases' in question:
                start_number = len(question.get('sample_test_cases', [])) + 1
                for i, test_case in enumerate(question['hidden_test_cases']):
                    test_cases.append({
                        '_id': ObjectId(),
                        'input': test_case['input'],
                        'expected_output': test_case['output'],
                        'is_sample': False,
                        'test_case_number': start_number + i
                    })
            
            # Create question document
            question_doc = {
                '_id': ObjectId(),
                'id': question.get('id'),
                'title': question['title'],
                'description': question['description'],
                'level': question['level'],
                'input_format': question['input_format'],
                'output_format': question['output_format'],
                'test_cases': test_cases,
                'core_concept': question.get('core_concept'),
                'main_logic': question.get('main_logic'),
                'created_at': datetime.utcnow(),
                'updated_at': datetime.utcnow()
            }
            
            # Insert into database
            result = collection.insert_one(question_doc)
            inserted_count += 1
            print(f"Inserted question {inserted_count}: {question['title']} (ID: {result.inserted_id})")
            print(f"  - Sample test cases: {len([tc for tc in test_cases if tc['is_sample']])}")
            print(f"  - Hidden test cases: {len([tc for tc in test_cases if not tc['is_sample']])}")
        
        print(f"\n✅ Successfully loaded {inserted_count} coding questions into MongoDB")
        
        # Verify the data
        total_questions = collection.count_documents({})
        print(f"Total questions in database: {total_questions}")
        
        return True
        
    except Exception as e:
        print(f"❌ Error loading coding questions: {e}")
        return False

def get_all_questions_from_mongo():
    """Get all questions from MongoDB"""
    try:
        questions = list(collection.find({}))
        
        # Convert ObjectId to string for JSON serialization
        for question in questions:
            question['_id'] = str(question['_id'])
        
        print(f"Found {len(questions)} questions in MongoDB")
        return questions
    except Exception as e:
        print(f"Error connecting to MongoDB: {e}")
        return []

def get_all_questions_from_api():
    """Get all questions from API"""
    try:
        # Use the same base URL as the main application
        base_url = "http://13.203.184.0:8000"
        response = requests.get(f'{base_url}/coding/questions')
        if response.status_code == 200:
            questions = response.json()
            
            # Handle case where API returns a string instead of list
            if isinstance(questions, str):
                try:
                    questions = json.loads(questions)
                except json.JSONDecodeError:
                    print("Error parsing API response as JSON")
                    return []
            
            # Handle case where questions is a dict with 'questions' key
            if isinstance(questions, dict) and 'questions' in questions:
                questions = questions['questions']
            
            # Ensure we have a list
            if not isinstance(questions, list):
                print(f"Unexpected API response format: {type(questions)}")
                return []
            
            print(f"Found {len(questions)} questions from API")
            return questions
        else:
            print(f"API error: {response.status_code}")
            return []
    except Exception as e:
        print(f"Error connecting to API: {e}")
        return []

def get_random_questions_from_list(questions, count=2):
    """Get random questions from the list"""
    if len(questions) < count:
        print(f"Warning: Only {len(questions)} questions available, less than requested {count}")
        return questions
    
    random_questions = random.sample(questions, count)
    return random_questions

def display_question(question, index):
    """Display question details"""
    print(f"\n{'='*60}")
    print(f"QUESTION {index + 1}")
    print(f"{'='*60}")
    
    # Handle case where question might be a string
    if isinstance(question, str):
        try:
            question = json.loads(question)
        except json.JSONDecodeError:
            print(f"Error: Question data is not valid JSON")
            return
    
    # Ensure question is a dict
    if not isinstance(question, dict):
        print(f"Error: Question data is not a dictionary, got {type(question)}")
        return
    
    print(f"ID: {question.get('_id', 'N/A')}")
    print(f"Title: {question.get('title', 'N/A')}")
    print(f"Difficulty: {question.get('difficulty', 'N/A')}")
    print(f"Category: {question.get('category', 'N/A')}")
    print(f"\nDescription:")
    print(question.get('description', 'N/A'))
    print(f"\nInput Format:")
    print(question.get('input_format', 'N/A'))
    print(f"\nOutput Format:")
    print(question.get('output_format', 'N/A'))
    print(f"\nSample Input:")
    print(question.get('sample_input', 'N/A'))
    print(f"\nSample Output:")
    print(question.get('sample_output', 'N/A'))
    print(f"\nTest Cases: {len(question.get('test_cases', []))}")

def generate_test_commands(questions):
    """Generate commands to test the random questions"""
    print(f"\n{'='*60}")
    print("COMMANDS TO TEST THESE QUESTIONS")
    print(f"{'='*60}")
    
    for i, question in enumerate(questions):
        # Handle case where question might be a string
        if isinstance(question, str):
            try:
                question = json.loads(question)
            except json.JSONDecodeError:
                print(f"Error: Question {i+1} data is not valid JSON")
                continue
        
        if not isinstance(question, dict):
            print(f"Error: Question {i+1} data is not a dictionary")
            continue
            
        question_id = question.get('_id', 'N/A')
        title = question.get('title', 'N/A')
        
        print(f"\n--- Question {i + 1}: {title} ---")
        
        # Test with specific question ID
        print(f"# Test specific question:")
        print(f"python test_all_languages.py --question-id {question_id}")
        
        # Test with API
        print(f"# Test via API:")
        print(f"python test_compiler_api.py --question-id {question_id}")
        
        # Submit solutions command
        print(f"# Submit solution (replace with your code):")
        print(f"curl -X POST http://13.203.184.0:8000/coding/submissions/submit \\")
        print(f'  -H "Content-Type: application/json" \\')
        print(f'  -d \'{{"question_id": "{question_id}", "language": "python", "source_code": "# Your solution here"}}\'')

# Initialize database setup
try:
    setup_database()
except Exception as e:
    logger.error(f"Failed to setup database during module load: {e}")
    # Don't let this crash the application 