from fastapi import APIRouter, UploadFile, File, HTTPException, Query, Path, Form, Depends
from fastapi.responses import JSONResponse
import motor.motor_asyncio
import os
from dotenv import load_dotenv
from typing import List, Dict, Any
import re
from bson import ObjectId
import random
from hr_interview_helpers import (
    users_collection,
    user_hr_questions_collection,
    upload_audio_to_supabase,
    evaluate_audio_answer
)
from Auth.auth_service import AuthService
# Import the correct email service from round-3
import sys
import os
current_dir = os.path.dirname(os.path.abspath(__file__))
if current_dir not in sys.path:
    sys.path.insert(0, current_dir)
from hr_email_service import email_service
 
# Load environment variables
load_dotenv()
 
# MongoDB connection
MONGO_URI = os.getenv("MONGO_URI")
client = motor.motor_asyncio.AsyncIOMotorClient(MONGO_URI)
db = client["ProctorLockExamNext"]
hr_questions_collection = db["hr_interview_questions"]
user_hr_questions_collection = db["user_hr_inter_que"]
users_collection = db["users"]
 
hr_interview = APIRouter()
 
# Initialize auth service
auth_service = AuthService(client)
 
def parse_questions_from_text(content: str) -> List[Dict[str, str]]:
    """
    Parse questions from text content and return list of question objects.
   
    Expected format:
    level: common
    question: Tell me about yourself.
   
    level: experienced
    question: What is your leadership style?
    question: Describe a situation where you needed to persuade a team to adopt your idea.
    """
    questions = []
    current_level = None
   
    # Split content into lines and process
    lines = content.strip().split('\n')
   
    for line in lines:
        line = line.strip()
        if not line:
            continue
           
        # Check if line starts with "level:"
        if line.lower().startswith('level:'):
            current_level = line.split(':', 1)[1].strip()
            continue
           
        # Check if line starts with "question:"
        if line.lower().startswith('question:'):
            if current_level is None:
                raise ValueError("Question found without a level specified")
           
            question_text = line.split(':', 1)[1].strip()
            if question_text:  # Only add if question is not empty
                questions.append({
                    "question": question_text,
                    "level": current_level
                })
   
    return questions
 
@hr_interview.post("/upload-questions", tags=["HR Interview - Question Management"])
async def upload_hr_questions(file: UploadFile = File(...)):
    """
    Upload HR interview questions from a text file.
   
    The text file should be in the format:
    level: common
    question: Tell me about yourself.
   
    level: experienced
    question: What is your leadership style?
    question: Describe a situation where you needed to persuade a team to adopt your idea.
    """
    try:
        # Validate file type
        if not file.filename or not file.filename.endswith('.txt'):
            raise HTTPException(status_code=400, detail="Only .txt files are allowed")
       
        # Read file content
        content = await file.read()
        content_str = content.decode('utf-8')
       
        # Parse questions from content
        questions = parse_questions_from_text(content_str)
       
        if not questions:
            raise HTTPException(status_code=400, detail="No valid questions found in the file")
       
        # Insert questions into MongoDB
        result = await hr_questions_collection.insert_many(questions)
       
        # Convert questions to include string IDs for JSON serialization
        questions_with_string_ids = []
        for i, question in enumerate(questions):
            question_with_id = {
                "_id": str(result.inserted_ids[i]),
                "question": question["question"],
                "level": question["level"]
            }
            questions_with_string_ids.append(question_with_id)
       
        return JSONResponse(
            status_code=200,
            content={
                "message": f"Successfully uploaded {len(questions)} questions",
                "uploaded_count": len(questions),
                "inserted_ids": [str(id) for id in result.inserted_ids],
                "questions": questions_with_string_ids
            }
        )
       
    except ValueError as e:
        raise HTTPException(status_code=400, detail=f"Invalid file format: {str(e)}")
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Failed to upload questions: {str(e)}")
 
 
 
 
@hr_interview.delete("/questions", tags=["HR Interview - Question Management"])
async def delete_all_hr_questions():
    """
    Delete all HR interview questions from the database.
    """
    try:
        result = await hr_questions_collection.delete_many({})
       
        return JSONResponse(
            status_code=200,
            content={
                "message": f"Successfully deleted {result.deleted_count} questions",
                "deleted_count": result.deleted_count
            }
        )
       
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Failed to delete questions: {str(e)}")
 
 
@hr_interview.get("/hr-interview/assign-questions/{user_id}", tags=["HR Interview - Question Assignment"])
async def get_assign_questions_redirect(
    user_id: str,
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    GET endpoint for assign-questions for backward compatibility - returns user's assigned questions
    """
    # Call the same logic as get_user_hr_questions
    return await assign_hr_questions_to_user(user_id, current_user)

@hr_interview.post("/hr-interview/assign-questions/{user_id}", tags=["HR Interview - Question Assignment"])
async def assign_hr_questions_to_user(
    user_id: str,
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Assign HR interview questions to a specific user
   
    **Example Request:**
    ```
    POST /hr-interview/assign-questions/507f1f77bcf86cd799439011
    Authorization: Bearer <access_token>
    ```
   
    **Example Response:**
    ```json
    {
        "message": "HR questions assigned successfully",
        "user_id": "507f1f77bcf86cd799439011",
        "questions": [
            {
                "question": "Tell me about yourself.",
                "level": "common",
                "question_id": "507f1f77bcf86cd799439012"
            },
            {
                "question": "What is your leadership style?",
                "level": "experienced",
                "question_id": "507f1f77bcf86cd799439013"
            }
        ],
        "total_questions": 2
    }
    ```
    """
    """
    Assign HR interview questions to a user based on their experience level.
   
    Question distribution:
    - All users get 1 common question (first question)
    - Fresh Graduate users: 4 neutral + 4 Fresher Graduate questions
    - Other users: 4 neutral + 4 experienced questions
    - Total: 9 questions per user
    """
    try:
        # Check if user_id is an email or ObjectId
        user = await users_collection.find_one({"_id": ObjectId(user_id)})
       
        if not user:
            raise HTTPException(status_code=404, detail="User not found")
       
        # Check if authenticated user is accessing their own data or is admin
        current_user_email = current_user.get("email")
        user_email = user.get("email")
        if current_user_email != user_email and not current_user.get("is_admin", False):
            raise HTTPException(status_code=403, detail="Not authorized to access this user's data")
       
        # Check if user is active
        if not user.get("is_active", True):
            raise HTTPException(status_code=403, detail="User account is inactive")
       
        # Check if user has completed Round 1 and passed overall, OR completed technical interview
        round_1 = user.get("round_1", {})
        round_1_status = round_1.get("status")
        round_1_overall_status = round_1.get("status_overall")
        
        # Check if user has completed technical interview
        round_2 = user.get("round_2", {})
        tech_interview_status = round_2.get("technical_interview")
        
        # Allow if user completed Round 1 and passed, OR completed technical interview
        round_1_completed = (round_1_status == "completed" and round_1_overall_status == "pass")
        tech_interview_completed = (tech_interview_status == "completed")
        
        if not round_1_completed and not tech_interview_completed:
            raise HTTPException(status_code=403, detail="You must complete Round 1 or Technical Interview first")
       
        # Get the actual user ID (ObjectId) for database operations
        actual_user_id = str(user["_id"])
       
        # Check if user already has questions assigned
        existing_assignment = await user_hr_questions_collection.find_one({"userId": actual_user_id})
        if existing_assignment:
            # Convert ObjectId to string for JSON serialization
            assignment_with_string_id = {
                "_id": str(existing_assignment["_id"]),
                "userId": existing_assignment["userId"],
                "questions": existing_assignment["questions"]
            }
            return JSONResponse(
                status_code=200,
                content={
                    "message": "User already has questions assigned",
                    "questions": assignment_with_string_id["questions"],
                    "userId": actual_user_id
                }
            )
       
        user_experience = user.get("experience", "").lower()
       
        # Get the common question (should be first for all users)
        common_question = await hr_questions_collection.find_one({"level": "common"})
        if not common_question:
            raise HTTPException(status_code=404, detail="No common questions found in database")
       
        # Determine which levels to use based on user experience
        if "fresh graduate" in user_experience or "fresher" in user_experience:
            # Fresh Graduate: common + neutral + fresher graduate
            level1 = "neutral"
            level2 = "Fresher Graduate"
        else:
            # Experienced users: common + neutral + experienced
            level1 = "neutral"
            level2 = "experienced"
       
        # Get questions for the determined levels
        level1_questions = await hr_questions_collection.find({"level": level1}).to_list(length=None)
        level2_questions = await hr_questions_collection.find({"level": level2}).to_list(length=None)
       
        if not level1_questions:
            raise HTTPException(status_code=404, detail=f"No questions found for level: {level1}")
        if not level2_questions:
            raise HTTPException(status_code=404, detail=f"No questions found for level: {level2}")
       
        # Randomly select 4 questions from each level
        selected_level1 = random.sample(level1_questions, min(4, len(level1_questions)))
        selected_level2 = random.sample(level2_questions, min(4, len(level2_questions)))
       
        # Prepare questions list starting with common question
        assigned_questions = [
            {
                "question_id": str(common_question["_id"]),
                "question": common_question["question"],
                "answerUrl": None
            }
        ]
       
        # Add level1 questions (4 questions)
        for question in selected_level1:
            assigned_questions.append({
                "question_id": str(question["_id"]),
                "question": question["question"],
                "answerUrl": None
            })
       
        # Add level2 questions (4 questions)
        for question in selected_level2:
            assigned_questions.append({
                "question_id": str(question["_id"]),
                "question": question["question"],
                "answerUrl": None
            })
       
        # Store in MongoDB
        assignment_doc = {
            "userId": actual_user_id,
            "questions": assigned_questions
        }
       
        result = await user_hr_questions_collection.insert_one(assignment_doc)
       
        return JSONResponse(
            status_code=200,
            content={
                "message": f"Successfully assigned {len(assigned_questions)} questions to user",
                "userId": actual_user_id,
                "userExperience": user_experience,
                "questionLevels": [level1, level2],
                "questions": assigned_questions,
                "assignment_id": str(result.inserted_id)
            }
        )
       
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Failed to assign questions: {str(e)}")
 
@hr_interview.get("/hr-interview/user-questions/{user_id}", tags=["HR Interview - Question Assignment"])
async def get_user_hr_questions(
    user_id: str,
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Get HR interview questions assigned to a specific user.
    """
    try:
        # Check if user_id is an email or ObjectId
        user = await users_collection.find_one({"_id": ObjectId(user_id)})
       
        if not user:
            raise HTTPException(status_code=404, detail="User not found")
       
        # Get the actual user ID (ObjectId) for database operations
        actual_user_id = str(user["_id"])
       
        # Check if authenticated user is accessing their own data or is admin
        current_user_id = str(current_user.get("_id"))
        if current_user_id != actual_user_id and not current_user.get("is_admin", False):
            raise HTTPException(status_code=403, detail="Not authorized to access this user's data")
           
        # Check if user is active
        if not user.get("is_active", True):
            raise HTTPException(status_code=403, detail="User account is inactive")
       
        # Check if user has completed Round 1 and passed overall, OR completed technical interview
        round_1 = user.get("round_1", {})
        round_1_status = round_1.get("status")
        round_1_overall_status = round_1.get("status_overall")
        
        # Check if user has completed technical interview
        round_2 = user.get("round_2", {})
        tech_interview_status = round_2.get("technical_interview")
        
        # Allow if user completed Round 1 and passed, OR completed technical interview
        round_1_completed = (round_1_status == "completed" and round_1_overall_status == "pass")
        tech_interview_completed = (tech_interview_status == "completed")
        
        if not round_1_completed and not tech_interview_completed:
            raise HTTPException(status_code=403, detail="You must complete Round 1 or Technical Interview first")
       
        # Get user's assigned questions
        assignment = await user_hr_questions_collection.find_one({"userId": actual_user_id})
        if not assignment:
            raise HTTPException(status_code=404, detail="No questions assigned to this user")
       
        # Convert ObjectId to string for JSON serialization
        assignment_with_string_id = {
            "_id": str(assignment["_id"]),
            "userId": assignment["userId"],
            "questions": assignment["questions"]
        }
       
        return JSONResponse(
            status_code=200,
            content={
                "userId": actual_user_id,
                "questions": assignment_with_string_id["questions"],
                "questionCount": len(assignment["questions"])
            }
        )
       
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Failed to retrieve user questions: {str(e)}")
 
# ============================================================================
# POST ROUTES - Audio Management
# ============================================================================
@hr_interview.post("/hr-interview/upload-audio", tags=["HR Interview - Audio Management"])
async def upload_audio_answer(
    audio_file: UploadFile = File(...),
    user_id: str = Form(...),
    question_id: str = Form(...),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Upload audio answer for HR interview question
   
    **Example Request:**
    ```
    POST /hr-interview/upload-audio
    Content-Type: multipart/form-data
    Authorization: Bearer <access_token>
   
    audio_file=@hr_answer.mp3
    user_id=507f1f77bcf86cd799439011
    question_id=507f1f77bcf86cd799439012
    ```
   
    **Example Response:**
    ```json
    {
        "message": "Audio uploaded successfully",
        "audio_url": "https://obulguvavqatpbrfgcnp.supabase.co/storage/v1/object/public/audio/...",
        "user_id": "507f1f77bcf86cd799439011",
        "question_id": "507f1f77bcf86cd799439012"
    }
    ```
    """
    """
    Upload audio answer for a specific HR interview question
    """
    try:
        # Validate file type
        if not audio_file.filename or not audio_file.filename.lower().endswith('.mp3'):
            raise HTTPException(status_code=400, detail="Only MP3 files are supported")
       
        # Check if user exists and is valid
        user = await users_collection.find_one({"_id": ObjectId(user_id)})
       
        if not user:
            raise HTTPException(status_code=404, detail="User not found")
       
        # Get the actual user ID (ObjectId) for database operations
        actual_user_id = str(user["_id"])
       
        # Check if authenticated user is accessing their own data or is admin
        current_user_id = str(current_user.get("_id"))
        if current_user_id != actual_user_id and not current_user.get("is_admin", False):
            raise HTTPException(status_code=403, detail="Not authorized to access this user's data")
       
        # Check if user is active
        if not user.get("is_active", True):
            raise HTTPException(status_code=403, detail="User account is inactive")
       
        # Check if user has completed Round 1 and passed overall, OR completed technical interview
        round_1 = user.get("round_1", {})
        round_1_status = round_1.get("status")
        round_1_overall_status = round_1.get("status_overall")
        
        # Check if user has completed technical interview
        technical_interview = user.get("technical_interview", {})
        tech_interview_status = technical_interview.get("status")
        
        # Allow if user completed Round 1 and passed, OR completed technical interview
        round_1_completed = (round_1_status == "completed" and round_1_overall_status == "pass")
        tech_interview_completed = (tech_interview_status == "completed")
        
        if not round_1_completed and not tech_interview_completed:
            raise HTTPException(status_code=403, detail="You must complete Round 1 or Technical Interview first")
       
        # Get user's questions
        user_questions = await user_hr_questions_collection.find_one({"userId": actual_user_id})
        if not user_questions:
            raise HTTPException(status_code=404, detail="No questions found for this user")
       
        # Check if the specific question exists
        question_exists = False
        for question in user_questions["questions"]:
            if question["question_id"] == question_id:
                question_exists = True
                break
       
        if not question_exists:
            raise HTTPException(status_code=404, detail="Question not found")
       
        # Upload audio to Supabase
        audio_url = await upload_audio_to_supabase(audio_file, actual_user_id, question_id)
       
        # Update the answerUrl in MongoDB
        print(f"Updating MongoDB with audio URL: {audio_url}")
        print(f"Searching for userId: {user_id}, questionId: {question_id}")
       
        # First, let's check if the document exists
        existing_doc = await user_hr_questions_collection.find_one({"userId": actual_user_id})
        if existing_doc:
            print(f"Found existing document with {len(existing_doc.get('questions', []))} questions")
            # Check if the specific question exists
            question_found = False
            for q in existing_doc.get('questions', []):
                if q.get('question_id') == question_id:
                    question_found = True
                    print(f"Found question with ID: {question_id}")
                    print(f"Current answerUrl: '{q.get('answerUrl', 'EMPTY')}'")
                    print(f"New answerUrl: '{audio_url}'")
                    break
            if not question_found:
                print(f"Question with ID {question_id} not found in document")
        else:
            print(f"No document found for userId: {actual_user_id}")
       
        result = await user_hr_questions_collection.update_one(
            {"userId": actual_user_id, "questions.question_id": question_id},
            {"$set": {"questions.$.answerUrl": audio_url}}
        )
       
        print(f"MongoDB update result: matched={result.matched_count}, modified={result.modified_count}")
       
        # If no modification, check if the URL is already set to the same value
        if result.modified_count == 0:
            print("Warning: No documents were modified in MongoDB update")
            print("Checking if URL is already set to the same value...")
           
            # Check if the current URL is the same as the new URL
            current_question = None
            for q in existing_doc.get('questions', []):
                if q.get('question_id') == question_id:
                    current_question = q
                    break
           
            if current_question and current_question.get('answerUrl') == audio_url:
                print("URL is already set to the same value - this is normal for duplicate recordings")
                # This is not an error - the URL is already set correctly
            else:
                print("URL is different, trying alternative update approach...")
               
                # Try updating the entire questions array
                result2 = await user_hr_questions_collection.update_one(
                    {"userId": actual_user_id},
                    {"$set": {"questions.$[elem].answerUrl": audio_url}},
                    array_filters=[{"elem.question_id": question_id}]
                )
               
                print(f"Alternative update result: matched={result2.matched_count}, modified={result2.modified_count}")
               
                if result2.modified_count == 0:
                    raise HTTPException(status_code=500, detail="Failed to update answer URL in database")
       
        return JSONResponse(
            status_code=200,
            content={
                "message": "Audio answer uploaded successfully",
                "audio_url": audio_url,
                "user_id": actual_user_id,
                "question_id": question_id
            }
        )
       
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Error uploading audio answer: {str(e)}")
 
# ============================================================================
# POST ROUTES - Answer Evaluation
# ============================================================================
@hr_interview.post("/hr-interview/evaluate-answers/{user_id}", tags=["HR Interview - Answer Evaluation"])
async def evaluate_user_answers(
    user_id: str = Path(..., description="The user ID to evaluate answers for"),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Evaluate all audio answers for a user and return average score
    """
    import datetime
    current_time = datetime.datetime.now().strftime("%Y-%m-%d %H:%M:%S")
    print(f"🔍 HR interview evaluation called for user_id: {user_id} at {current_time}")
    try:
        # Check if user_id is an email or ObjectId
        user = await users_collection.find_one({"_id": ObjectId(user_id)})
       
        if not user:
            print(f"❌ User not found for user_id: {user_id}")
            raise HTTPException(status_code=404, detail="User not found")
        else:
            print(f"✅ User found: {user.get('email', 'No email')} with ID: {user.get('_id', 'No ID')}")
       
        # Get the actual user ID (ObjectId) for database operations
        actual_user_id = str(user["_id"])
       
        # Check if HR interview has already been completed
        round_3 = user.get("round_3", {})
        hr_interview_status_existing = round_3.get("hr_interview")
        
        # If results exist, we'll skip evaluation but still send email
        results_exist = hr_interview_status_existing == "completed"
        
        if results_exist:
            print(f"⚠️ HR interview already completed for user {user_id}. Skipping evaluation but will send email.")
            # Get existing results for email
            average_score = round_3.get("hr_interview_score", 0.0)
            hr_interview_status = round_3.get("hr_interview_status", "unknown")
            
            # Determine performance level from existing score
            if average_score >= 8.0:
                performance_level = "Excellent"
            elif average_score >= 6.0:
                performance_level = "Good"
            elif average_score >= 4.0:
                performance_level = "Fair"
            else:
                performance_level = "Needs Improvement"
            
            # Send email with existing results
            user_email = user.get("email")
            user_name = user.get("name", user.get("email", user_id))
            
            if user_email:
                # Get Round 2 (Technical Interview) status
                round_2 = user.get("round_2", {})
                round2_status = round_2.get("technical_interview_status") if round_2.get("technical_interview") == "completed" else None
                
                # Prepare evaluation results for email (using existing results)
                email_results = {
                    "average_score": average_score,
                    "performance_level": performance_level,
                    "hr_interview_status": hr_interview_status,
                    "total_questions_evaluated": 0,  # We don't have this info for existing results
                    "detailed_scores": {
                        "excellent_answers": 0,
                        "good_answers": 0,
                        "fair_answers": 0,
                        "poor_answers": 0
                    }
                }
                
                # Send email using the email service with both Round 2 and Round 3 status
                email_sent = email_service.send_hr_interview_results_email(user_email, user_name, email_results, round2_status)
                
                if email_sent:
                    print(f"✅ Email sent successfully to {user_email} for existing HR interview evaluation results.")
                else:
                    print(f"⚠️ Failed to send email to {user_email} for existing HR interview evaluation results.")
            else:
                print(f"⚠️ User {user_id} does not have an email address. Cannot send HR interview evaluation results.")
            
            return JSONResponse(
                status_code=200,
                content={
                    "message": "HR interview evaluation already completed",
                    "user_id": actual_user_id,
                    "hr_interview_status": hr_interview_status,
                    "hr_interview_score": average_score,
                    "note": "Evaluation was already performed previously, email sent with existing results"
                }
            )
       
        # Check if authenticated user is accessing their own data or is admin
        current_user_id = str(current_user.get("_id"))
        if current_user_id != actual_user_id and not current_user.get("is_admin", False):
            raise HTTPException(status_code=403, detail="Not authorized to access this user's data")
       
        # Check if user is active
        if not user.get("is_active", True):
            raise HTTPException(status_code=403, detail="User account is inactive")
       
        # Check if user has completed Round 1 and passed overall, OR completed technical interview
        round_1 = user.get("round_1", {})
        round_1_status = round_1.get("status")
        round_1_overall_status = round_1.get("status_overall")
        
        # Check if user has completed technical interview
        round_2 = user.get("round_2", {})
        tech_interview_status = round_2.get("technical_interview")
        
        # Allow if user completed Round 1 and passed, OR completed technical interview
        round_1_completed = (round_1_status == "completed" and round_1_overall_status == "pass")
        tech_interview_completed = (tech_interview_status == "completed")
        
        if not round_1_completed and not tech_interview_completed:
            raise HTTPException(status_code=403, detail="You must complete Round 1 or Technical Interview first")
       
        # Get user's questions and answers
        user_questions = await user_hr_questions_collection.find_one({"userId": actual_user_id})
        if not user_questions:
            raise HTTPException(status_code=404, detail="No questions found for this user")
       
        questions = user_questions.get("questions", [])
        if not questions:
            raise HTTPException(status_code=404, detail="No questions found for this user")
       
        # Filter questions that have audio answers
        answered_questions = [q for q in questions if q.get("answerUrl")]
       
        if not answered_questions:
            raise HTTPException(status_code=400, detail="No audio answers found for evaluation")
       
        # Evaluate each answer
        evaluation_results = []
        total_score = 0.0
       
        for question_data in answered_questions:
            question_text = question_data.get("question", "")
            audio_url = question_data.get("answerUrl", "")
            question_id = question_data.get("question_id", "")
           
            if question_text and audio_url:
                # Evaluate the answer
                evaluation_result_dict = await evaluate_audio_answer(question_text, audio_url)
               
                evaluation_result = {
                    "questionId": question_id,
                    "question": question_text,
                    "audioUrl": audio_url,
                    "score": evaluation_result_dict["score"],
                    "summary": evaluation_result_dict["summary"]
                }
                evaluation_results.append(evaluation_result)
                total_score += evaluation_result_dict["score"]
       
        # Calculate average score
        average_score = total_score / len(evaluation_results) if evaluation_results else 0.0
       
        # Determine overall performance and pass/fail status
        if average_score >= 8.0:
            performance_level = "Excellent"
        elif average_score >= 6.0:
            performance_level = "Good"
        elif average_score >= 4.0:
            performance_level = "Fair"
        else:
            performance_level = "Needs Improvement"
       
        # Determine pass/fail status (pass if average_score >= 5.0)
        hr_interview_status = "pass" if average_score >= 5.0 else "fail"
       
        # Update user collection with HR interview results
        update_result = await users_collection.update_one(
            {"_id": ObjectId(actual_user_id)},
            {
                "$set": {
                    "round_3.hr_interview": "completed",
                    "round_3.hr_interview_status": hr_interview_status,
                    "round_3.hr_interview_score": round(average_score, 2)
                }
            }
        )
       
        if update_result.modified_count == 0:
            print(f"⚠️ Warning: No changes made to user {user_id} HR interview results. This might be because:")
            print(f"   - HR interview was already completed")
            print(f"   - Values are already set to the same values")
            print(f"   - Database update operation didn't find the document")
        else:
            print(f"✅ Successfully updated user {user_id} with HR interview results")
       
        # Send email to the user with detailed results
        user_email = user.get("email")
        user_name = user.get("name", user.get("email", user_id))
        
        if user_email:
            # Get Round 2 (Technical Interview) status
            round_2 = user.get("round_2", {})
            round2_status = round_2.get("technical_interview_status") if round_2.get("technical_interview") == "completed" else None
            
            # Prepare evaluation results for email
            email_results = {
                "average_score": round(average_score, 2),
                "performance_level": performance_level,
                "hr_interview_status": hr_interview_status,
                "total_questions_evaluated": len(evaluation_results),
                "detailed_scores": {
                    "excellent_answers": len([r for r in evaluation_results if r["score"] >= 8.0]),
                    "good_answers": len([r for r in evaluation_results if 6.0 <= r["score"] < 8.0]),
                    "fair_answers": len([r for r in evaluation_results if 4.0 <= r["score"] < 6.0]),
                    "poor_answers": len([r for r in evaluation_results if r["score"] < 4.0])
                }
            }
            
            # Send email using the email service with both Round 2 and Round 3 status
            email_sent = email_service.send_hr_interview_results_email(user_email, user_name, email_results, round2_status)
            
            if email_sent:
                print(f"✅ Email sent successfully to {user_email} for HR interview evaluation results.")
            else:
                print(f"⚠️ Failed to send email to {user_email} for HR interview evaluation results.")
        else:
            print(f"⚠️ User {user_id} does not have an email address. Cannot send HR interview evaluation results.")
       
        return JSONResponse(
            status_code=200,
            content={
                "message": "Evaluation completed successfully",
                "user_id": actual_user_id,
                "total_questions_evaluated": len(evaluation_results),
                "average_score": round(average_score, 2),
                "performance_level": performance_level,
                "hr_interview_status": hr_interview_status,
                "evaluation_results": evaluation_results,
                "detailed_scores": {
                    "excellent_answers": len([r for r in evaluation_results if r["score"] >= 8.0]),
                    "good_answers": len([r for r in evaluation_results if 6.0 <= r["score"] < 8.0]),
                    "fair_answers": len([r for r in evaluation_results if 4.0 <= r["score"] < 6.0]),
                    "poor_answers": len([r for r in evaluation_results if r["score"] < 4.0])
                }
            }
        )
       
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Error evaluating answers: {str(e)}")
 