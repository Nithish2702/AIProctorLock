from fastapi import APIRouter, HTTPException, Query, Depends, Path, BackgroundTasks
from typing import Dict, Any
import logging
from bson import ObjectId
from collections import OrderedDict
from datetime import datetime

# Import models from base_models
from base_models import (
    SubmitRequest, DraftRequest, QuestionResponse, QuestionsResponse,
    SubmitResponse, DraftResponse, CreateQuestionRequest, UpdateQuestionRequest, DeleteResponse
)

# Import all functions from coding_functions
from coding_functions import (
    get_all_questions, get_random_questions, get_sample_test_cases,
    create_question, get_single_question, update_question, delete_question,
    delete_all_questions, bulk_update_questions, check_judge0_status,
    submit_code, autosave_code, get_submission_result, collection, PistonJudge, CompileRequest, Language
)

from fastapi import Depends
from motor.motor_asyncio import AsyncIOMotorClient
import os
from Auth.auth_service import AuthService

# Import round 2 assignment helper
from round2_assignment_helper import process_round1_completion

# Configure logging
logging.basicConfig(level=logging.INFO)
logger = logging.getLogger(__name__)

coding = APIRouter()

# Instantiate AuthService for authentication dependency
MONGO_URI = os.getenv("MONGO_URI")
async_client = AsyncIOMotorClient(MONGO_URI)
auth_service = AuthService(async_client)

# MongoDB collection for user coding questions
user_coding_questions_collection = async_client["ProctorLockExamNext"]["user_coding_questions"]

def convert_objectid_to_string(obj):
    if isinstance(obj, ObjectId):
        return str(obj)
    elif isinstance(obj, dict):
        result = {}
        for k, v in obj.items():
            if k == '_id':
                logger.info(f"Converting _id field: {v} (type: {type(v)})")
            result[k] = convert_objectid_to_string(v)
        return result
    elif isinstance(obj, list):
        return [convert_objectid_to_string(item) for item in obj]
    else:
        return obj

# Endpoints

@coding.get("/coding/judge/status", tags=["Judge0 Status"])
async def judge_status():
    """Check Judge0 status and supported languages"""
    try:
        return check_judge0_status()
    except Exception as e:
        logger.error(f"Error checking Judge0 status: {str(e)}")
        raise HTTPException(status_code=500, detail=str(e))

@coding.get("/coding/questions", response_model=QuestionsResponse, tags=["Question Management"])
async def get_questions():
    """Get all available coding questions"""
    try:
        questions = get_all_questions()
        return {'questions': questions}
    except Exception as e:
        logger.error(f"Error getting questions: {str(e)}")
        raise HTTPException(status_code=500, detail=str(e))

@coding.get("/coding/questions/random", tags=["Question Retrieval"])
async def get_random_coding_questions(
    count: int = Query(2, description="Number of random questions to return"),
    user_id: str = Query(..., description="The user ID to get questions for"),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """Get random coding questions with only sample test cases (no hidden test cases)"""
    # Only allow if the authenticated user is requesting their own questions, or is admin
    if str(current_user.get("_id")) != user_id and not current_user.get("is_admin", False):
        raise HTTPException(status_code=403, detail="Not authorized to access these questions.")
    try:
        # Check if user has passed the technical section
        users_collection = async_client["ProctorLockExamNext"]["users"]
        user = await users_collection.find_one({"_id": ObjectId(user_id)})
        if not user:
            raise HTTPException(status_code=404, detail="User not found. Please register first.")
        round_1 = user.get("round_1", {})
        technical_status = round_1.get("technical_status")
        if technical_status != "pass":
            raise HTTPException(status_code=403, detail="You must pass the technical round before accessing coding questions.")
        # Check if user already has assigned coding questions
        existing_user_questions = await user_coding_questions_collection.find_one({"userId": user_id})
        if existing_user_questions:
            # User already has assigned questions, return them in order
            question_ids = [q["questionId"] for q in existing_user_questions["questions"]]
            # Fetch the actual questions from the coding_questions collection in order
            questions = []
            coding_collection = async_client["ProctorLockExamNext"]["coding_questions"]
            for question_id in question_ids:
                question = await coding_collection.find_one({"_id": ObjectId(question_id)})
                if question:
                    # Filter out hidden test cases, keep only sample test cases
                    if 'test_cases' in question:
                        question['test_cases'] = [tc for tc in question['test_cases'] if tc.get('is_sample', False)]
                    # Keep the _id field for frontend to use as BackendId
                    questions.append(question)
            result = convert_objectid_to_string(questions)
            logger.info(f"Returning {len(result)} existing questions with IDs: {[q.get('_id', 'NO_ID') for q in result]}")
            return result
        # User doesn't have assigned questions, create new ones
        coding_collection = async_client["ProctorLockExamNext"]["coding_questions"]
        pipeline = [
            {"$sample": {"size": count}}
        ]
        selected_questions = []
        selected_question_ids = []
        user_questions_list = []
        async for q in coding_collection.aggregate(pipeline):
            question_id = str(q["_id"])
            logger.info(f"Raw question from aggregation: {q}")
            logger.info(f"Question _id: {q.get('_id')} (type: {type(q.get('_id'))})")
            selected_question_ids.append(question_id)
            # Filter out hidden test cases, keep only sample test cases
            if 'test_cases' in q:
                q['test_cases'] = [tc for tc in q['test_cases'] if tc.get('is_sample', False)]
            # Keep the _id field for frontend to use as BackendId
            selected_questions.append(q)
            user_questions_list.append({
                "questionId": question_id,
                "userCode": "",
                "totalTestCasesPassed": 0
            })
        # Save the assigned questions to the user_coding_questions collection
        user_questions_data = {
            "userId": user_id,
            "questions": user_questions_list
        }
        await user_coding_questions_collection.insert_one(user_questions_data)
        # Set coding round as ongoing in user profile
        await users_collection.update_one(
            {"_id": ObjectId(user_id)},
            {"$set": {"round_1.coding": "ongoing"}}
        )
        result = convert_objectid_to_string(selected_questions)
        logger.info(f"Returning {len(result)} new questions with IDs: {[q.get('_id', 'NO_ID') for q in result]}")
        logger.info(f"Full result: {result}")
        return result
    except Exception as e:
        logger.error(f"Error getting random questions: {str(e)}")
        raise HTTPException(status_code=500, detail=str(e))

@coding.post("/coding/verify_answers/{user_id}",tags=["Answer Verification"])
async def verify_coding_answers(user_id: str, background_tasks: BackgroundTasks, current_user: dict = Depends(auth_service.get_current_user)):
    """
    Re-evaluate user's coding answers using the Piston API, update results in DB, and set coding round status.
    Pass if all coding questions have totalTestCasesPassed > 0 (or set your own criteria).
    """
    try:
        logger.info(f"verify_coding_answers called for user_id: {user_id}")
        logger.info(f"current_user: {current_user}")
        

        users_collection = async_client["ProctorLockExamNext"]["users"]
        
        # Check if coding evaluation has already been completed
        user_profile = await users_collection.find_one({"_id": ObjectId(user_id)})
        if not user_profile:
            raise HTTPException(status_code=404, detail="User not found.")
        
        round_1 = user_profile.get("round_1", {})
        coding_status_existing = round_1.get("coding")
        
        if coding_status_existing == "completed":
            logger.info(f"⚠️ Coding evaluation already completed for user {user_id}. Checking Round 2 slot assignment.")
            
            # Get existing results for email
            coding_status = round_1.get("coding_status", "unknown")
            user_email = user_profile.get("email")
            user_name = user_profile.get("name", user_profile.get("email", user_id))
            
            # Check if all Round 1 sections are completed and determine overall status
            aptitude_status_val = round_1.get("aptitude_status")
            technical_status_val = round_1.get("technical_status")
            coding_status_val = round_1.get("coding_status")
            
            if aptitude_status_val == "pass" and technical_status_val == "pass" and coding_status_val == "pass":
                round1_status = "pass"
            else:
                round1_status = "fail"
            
            completed_sections = [round_1.get("aptitude"), round_1.get("technical"), round_1.get("coding")]
            if all(s == "completed" for s in completed_sections):
                round1_progress = "completed"
            else:
                round1_progress = "ongoing"
            
            # Check if Round 2 slot assignment is needed
            round2_slot_assigned = False
            if round1_progress == "completed" and round1_status == "pass":
                # Check if user already has Round 2 slot
                if not user_profile.get("round2"):
                    logger.info(f"User {user_id} passed Round 1 but has no Round 2 slot. Assigning slot.")
                    # Process Round 1 completion in background (assign Round 2 slot and send email)
                    background_tasks.add_task(process_round1_completion, user_id, round1_status)
                    round2_slot_assigned = True
                else:
                    logger.info(f"User {user_id} already has Round 2 slot assigned.")
            
            # Send email with existing results
            if user_email and user_name:
                # Import email service for coding results
                from r1_email_service import email_service
                
                # Send coding evaluation results email
                email_sent = email_service.send_coding_results_email(
                    user_email=user_email,
                    user_name=user_name,
                    coding_status=coding_status,
                    user_id=user_id
                )
                
                if email_sent:
                    logger.info(f"✅ Email sent successfully to {user_email} for existing coding evaluation results.")
                else:
                    logger.warning(f"⚠️ Failed to send email to {user_email} for existing coding evaluation results.")
            else:
                logger.warning(f"⚠️ User {user_id} does not have an email address. Cannot send coding evaluation results.")
            
            return {
                "message": "Coding evaluation already completed",
                "user_id": user_id,
                "coding_status": coding_status,
                "round_1_status": round1_status,
                "round_1_progress": round1_progress,
                "round2_slot_assigned": round2_slot_assigned,
                "note": "Evaluation was already performed previously, checked Round 2 slot assignment"
            }
        
        user_questions = await user_coding_questions_collection.find_one({"userId": user_id})
        if not user_questions:
            raise HTTPException(status_code=404, detail="User coding questions not found.")
        total_questions = len(user_questions["questions"])
        if total_questions == 0:
            raise HTTPException(status_code=400, detail="No coding questions found for user.")
        judge = PistonJudge()
        lang_enum_map = {
            'python': Language.PYTHON,
            'cpp': Language.CPP,
            'java': Language.JAVA,
            'csharp': Language.CSHARP,
            'c': Language.C
        }
        updated_questions = []
        passed = 0
        for q in user_questions["questions"]:
            question_id = q["questionId"]
            user_code = q.get("userCode", "")
            language = "python"  # Default to python since language is not stored in user_coding_questions
            if language not in lang_enum_map:
                q["totalTestCasesPassed"] = 0
                updated_questions.append(q)
                continue
            db_question = collection.find_one({'_id': ObjectId(question_id)})
            if not db_question:
                q["totalTestCasesPassed"] = 0
                updated_questions.append(q)
                continue
            test_cases = db_question.get('test_cases', [])
            total_passed = 0
            for tc in test_cases:
                compile_req = CompileRequest(
                    language=lang_enum_map[language],
                    code=user_code,
                    input_data=tc['input']
                )
                compile_resp = judge.compile_and_execute(compile_req)
                actual_output = (compile_resp.output or '').strip() if compile_resp.success else ''
                expected_output = tc['expected_output'].strip()
                if compile_resp.success and actual_output == expected_output:
                    total_passed += 1
            q["totalTestCasesPassed"] = total_passed
            if total_passed > 0:
                passed += 1
            updated_questions.append(q)
        # Overwrite the user's coding questions with the new results
        await user_coding_questions_collection.update_one(
            {"userId": user_id},
            {"$set": {"questions": updated_questions}}
        )
        percentage = (passed / total_questions) * 100 if total_questions > 0 else 0
        status = "pass" if percentage >= 65 else "fail"
        # Save status to user's profile
        user_profile = await users_collection.find_one({"_id": ObjectId(user_id)})
        round_1 = user_profile.get("round_1", {})
        await users_collection.update_one(
            {"_id": ObjectId(user_id)},
            {"$set": {"round_1.coding_status": status, "round_1.coding": "completed"}}
        )
        # Re-fetch after update
        user_profile = await users_collection.find_one({"_id": ObjectId(user_id)})
        round_1 = user_profile.get("round_1", {})
        aptitude = round_1.get("aptitude")
        aptitude_status = round_1.get("aptitude_status")
        technical = round_1.get("technical")
        technical_status = round_1.get("technical_status")
        coding = round_1.get("coding")
        coding_status = round_1.get("coding_status")
        round1_status = None
        aptitude_status_val = round_1.get("aptitude_status")
        technical_status_val = round_1.get("technical_status")
        coding_status_val = round_1.get("coding_status")
        if aptitude_status_val == "pass" and technical_status_val == "pass" and coding_status_val == "pass":
            round1_status = "pass"
        else:
            round1_status = "fail"
        completed_sections = [round_1.get("aptitude"), round_1.get("technical"), round_1.get("coding")]
        if all(s == "completed" for s in completed_sections):
            round1_progress = "completed"
        else:
            round1_progress = "ongoing"
        
        # Update overall Round 1 status
        await users_collection.update_one(
            {"_id": ObjectId(user_id)},
            {"$set": {"round_1.status": round1_progress, "round_1.status_overall": round1_status}}
        )
        # Return round_1 object in the requested order
        ordered_round_1 = OrderedDict()
        ordered_round_1["aptitude"] = aptitude
        ordered_round_1["aptitude_status"] = aptitude_status
        ordered_round_1["technical"] = technical
        ordered_round_1["technical_status"] = technical_status
        ordered_round_1["coding"] = coding
        ordered_round_1["coding_status"] = coding_status
        ordered_round_1["round_1"] = round1_progress
        ordered_round_1["round_1_status"] = round1_status
        
        logger.info(f"verify_coding_answers completed successfully for user_id: {user_id}")
        logger.info(f"Returning result: {{'round_1': {ordered_round_1}}}")
        
        # return {"round_1": ordered_round_1}
        
        # Process Round 1 completion in background (assign Round 2 slot and send email)
        if round1_progress == "completed":
            background_tasks.add_task(process_round1_completion, user_id, round1_status)
        
        return {
            "status": status, 
            "round_1_status": round1_status, 
            "round_1_progress": round1_progress,
            "message": f"Round 1 {round1_status}. Round 2 assignment and email notification will be processed in background."
        }
        
    except Exception as e:
        logger.error(f"Error verifying coding answers: {str(e)}")
        raise HTTPException(status_code=500, detail=str(e))

@coding.get("/coding/questions/{question_id}/sample-test-cases", tags=["Test Cases"])
async def get_sample_test_cases_endpoint(
    question_id: str,
    current_user: dict = Depends(auth_service.get_current_user)
):
    """Get sample test cases for a specific question"""
    try:
        sample_cases = get_sample_test_cases(question_id)
        return sample_cases
    except ValueError as e:
        raise HTTPException(status_code=404, detail=str(e))
    except Exception as e:
        logger.error(f"Error getting sample test cases: {str(e)}")
        raise HTTPException(status_code=500, detail=str(e))

@coding.post("/coding/questions", tags=["Question Management"])
async def create_question_endpoint(request: CreateQuestionRequest):
    """Create a new coding question"""
    try:
        question_data = request.dict()
        result = create_question(question_data)
        return result
    except ValueError as e:
        if "already exists" in str(e):
            raise HTTPException(status_code=409, detail=str(e))
        else:
            raise HTTPException(status_code=400, detail=str(e))
    except Exception as e:
        logger.error(f"Error creating question: {str(e)}")
        raise HTTPException(status_code=500, detail=str(e))

@coding.get("/coding/questions/{question_id}", response_model=QuestionResponse, tags=["Question Management"])
async def get_single_question_endpoint(question_id: str):
    """Get a single coding question by ID"""
    try:
        q = get_single_question(question_id)
        return q
    except ValueError as e:
        raise HTTPException(status_code=404, detail=str(e))
    except Exception as e:
        logger.error(f"Error getting question: {str(e)}")
        raise HTTPException(status_code=500, detail=str(e))

@coding.put("/coding/questions/{question_id}", response_model=QuestionResponse, tags=["Question Management"])
async def update_single_question_endpoint(question_id: str, request: UpdateQuestionRequest):
    """Update a single coding question"""
    try:
        update_data = request.dict(exclude_unset=True)
        q = update_question(question_id, update_data)
        return q
    except ValueError as e:
        raise HTTPException(status_code=404, detail=str(e))
    except Exception as e:
        logger.error(f"Error updating question: {str(e)}")
        raise HTTPException(status_code=500, detail=str(e))

@coding.delete("/coding/questions/{question_id}", response_model=DeleteResponse, tags=["Question Management"])
async def delete_single_question_endpoint(question_id: str):
    """Delete a single coding question"""
    try:
        result = delete_question(question_id)
        return result
    except ValueError as e:
        raise HTTPException(status_code=404, detail=str(e))
    except Exception as e:
        logger.error(f"Error deleting question: {str(e)}")
        raise HTTPException(status_code=500, detail=str(e))

@coding.delete("/coding/questions", response_model=DeleteResponse, tags=["Question Management"])
async def delete_all_questions_endpoint():
    """Delete all coding questions"""
    try:
        result = delete_all_questions()
        return result
    except Exception as e:
        logger.error(f"Error deleting all questions: {str(e)}")
        raise HTTPException(status_code=500, detail=str(e))

@coding.put("/coding/questions", response_model=Dict[str, Any], tags=["Question Management"])
async def bulk_update_questions_endpoint(updates: Dict[str, Any]):
    """Bulk update coding questions"""
    try:
        result = bulk_update_questions(updates)
        return result
    except Exception as e:
        logger.error(f"Error bulk updating questions: {str(e)}")
        raise HTTPException(status_code=500, detail=str(e))

@coding.post("/coding/submissions/submit", response_model=SubmitResponse, tags=["Code Submission"])
async def submit_code_endpoint(
    request: SubmitRequest,
    current_user: dict = Depends(auth_service.get_current_user)
):
    """Submit code for evaluation with compilation and execution"""
    try:
        # Authorization check - only allow if the authenticated user is submitting their own code, or is admin
        if str(current_user.get("_id")) != request.user_id and not current_user.get("is_admin", False):
            raise HTTPException(status_code=403, detail="Not authorized to submit code for this user.")
        
        user_id = request.user_id
        question_id = request.question_id
        user_questions = await user_coding_questions_collection.find_one({"userId": user_id})
        logger.info(f"user_id: {user_id}")
        if not user_questions:
            raise HTTPException(status_code=404, detail="User coding questions not found.")
        question_found = False
        for q in user_questions["questions"]:
            if q["questionId"] == question_id:
                question_found = True
                break
        if not question_found:
            raise HTTPException(status_code=404, detail="Question not assigned to this user.")
        result = await submit_code(request.question_id, request.source_code, request.language)
        # Update user's coding question document with code and test case pass count
        # Find the user_coding_questions document containing this question
        user_id = request.user_id if hasattr(request, 'user_id') else None
        if user_id:
            user_questions = await user_coding_questions_collection.find_one({"userId": user_id})
            if user_questions:
                updated_questions = []
                for q in user_questions["questions"]:
                    if q["questionId"] == request.question_id:
                        q["userCode"] = request.source_code
                        q["totalTestCasesPassed"] = result.get("passed_test_cases", 0)
                    updated_questions.append(q)
                await user_coding_questions_collection.update_one(
                    {"userId": user_id},
                    {"$set": {"questions": updated_questions}}
                )
        return result
    except ValueError as e:
        raise HTTPException(status_code=400, detail=str(e))
    except Exception as e:
        logger.error(f"Error submitting code: {str(e)}")
        raise HTTPException(status_code=500, detail=str(e))

@coding.post("/coding/submissions/autosave", response_model=DraftResponse, tags=["Code Submission"])
async def autosave_code_endpoint(request: DraftRequest):
    """Auto-save draft code (called every 5-10 seconds while user is typing)"""
    try:
        user_id = request.user_id
        question_id = request.question_id
        
        # Find user's coding questions
        user_questions = await user_coding_questions_collection.find_one({"userId": user_id})
        if not user_questions:
            raise HTTPException(status_code=404, detail="User coding questions not found.")
        
        # Check if question is assigned to this user
        question_found = False
        for q in user_questions["questions"]:
            if q["questionId"] == question_id:
                question_found = True
                break
        if not question_found:
            raise HTTPException(status_code=404, detail="Question not assigned to this user.")
        
        # Update user's coding question document with code only (preserve existing structure)
        updated_questions = []
        for q in user_questions["questions"]:
            if q["questionId"] == question_id:
                q["userCode"] = request.source_code
                # Preserve existing totalTestCasesPassed if it exists
                if "totalTestCasesPassed" not in q:
                    q["totalTestCasesPassed"] = 0
            updated_questions.append(q)
        
        await user_coding_questions_collection.update_one(
            {"userId": user_id},
            {"$set": {"questions": updated_questions}}
        )
        
        # Return success response
        return DraftResponse(
            status="success",
            message="Code autosaved successfully",
            timestamp=datetime.now().timestamp()
        )
    except Exception as e:
        logger.error(f"Error autosaving draft: {str(e)}")
        raise HTTPException(status_code=500, detail=str(e))

@coding.get("/coding/submissions/{submission_id}/result", tags=["Code Submission"])
async def get_submission_result_endpoint(
    submission_id: str,
    user_id: str = Query(..., description="The user ID to get questions for"),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """Get submission results"""
    try:
        result = get_submission_result(submission_id)
        return result
    except ValueError as e:
        raise HTTPException(status_code=404, detail=str(e))
    except Exception as e:
        logger.error(f"Error fetching submission result: {str(e)}")
        raise HTTPException(status_code=500, detail=str(e))

@coding.get("/coding/round1-status/{user_id}", tags=["Round 1 Status"])
async def get_round1_status(
    user_id: str,
    current_user: dict = Depends(auth_service.get_current_user)
):
    """Get Round 1 completion status and Round 2 assignment details for a user"""
    try:
        # Authorization check - only allow if the authenticated user is requesting their own status, or is admin
        if str(current_user.get("_id")) != user_id and not current_user.get("is_admin", False):
            raise HTTPException(status_code=403, detail="Not authorized to access this user's status.")
        
        users_collection = async_client["ProctorLockExamNext"]["users"]
        user = await users_collection.find_one({"_id": ObjectId(user_id)})
        if not user:
            raise HTTPException(status_code=404, detail="User not found")
        
        round_1 = user.get("round_1", {})
        round2 = user.get("round2", {})
        
        return {
            "user_id": user_id,
            "round_1": {
                "status": round_1.get("status"),
                "status_overall": round_1.get("status_overall"),
                "aptitude": round_1.get("aptitude"),
                "aptitude_status": round_1.get("aptitude_status"),
                "technical": round_1.get("technical"),
                "technical_status": round_1.get("technical_status"),
                "coding": round_1.get("coding"),
                "coding_status": round_1.get("coding_status")
            },
            "round_2": round2 if round2 else None,
            "exam_slot": user.get("exam_slot")
        }
    except Exception as e:
        logger.error(f"Error getting Round 1 status for user {user_id}: {str(e)}")
        raise HTTPException(status_code=500, detail=str(e))

@coding.get("/coding/debug-user/{user_id}", tags=["Debug"])
async def debug_user_data(user_id: str):
    """Debug endpoint to check user data structure"""
    try:
        users_collection = async_client["ProctorLockExamNext"]["users"]
        user = await users_collection.find_one({"_id": ObjectId(user_id)})
        if not user:
            raise HTTPException(status_code=404, detail="User not found")
        
        # Return all user data for debugging
        return {
            "user_id": user_id,
            "user_data": user,
            "email": user.get("email"),
            "firstName": user.get("firstName"),
            "lastName": user.get("lastName"),
            "has_email": "email" in user,
            "has_firstName": "firstName" in user,
            "has_lastName": "lastName" in user
        }
    except Exception as e:
        logger.error(f"Error getting user data for debugging {user_id}: {str(e)}")
        raise HTTPException(status_code=500, detail=str(e))

@coding.get("/coding/user/{user_id}/question/{question_id}/saved-code", tags=["Code Retrieval"])
async def get_saved_code(
    user_id: str = Path(..., description="The user ID"),
    question_id: str = Path(..., description="The question ID"),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Get saved code for a specific user and question.
    """
    try:
        # Only allow if the authenticated user is requesting their own code, or is admin
        if str(current_user.get("_id")) != user_id and not current_user.get("is_admin", False):
            raise HTTPException(status_code=403, detail="Not authorized to access this user's code.")
        
        # Get user's coding questions
        user_questions = await user_coding_questions_collection.find_one({"userId": user_id})
        if not user_questions:
            raise HTTPException(status_code=404, detail="User coding questions not found.")
        
        # Find the specific question
        question_data = None
        for q in user_questions["questions"]:
            if q["questionId"] == question_id:
                question_data = q
                break
        
        if not question_data:
            raise HTTPException(status_code=404, detail="Question not found for this user.")
        
        # Return the saved code
        saved_code = question_data.get("userCode", "")
        return {"saved_code": saved_code}
        
    except HTTPException:
        raise
    except Exception as e:
        logger.error(f"Error getting saved code: {str(e)}")
        raise HTTPException(status_code=500, detail=str(e))

 