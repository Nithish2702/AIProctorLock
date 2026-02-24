from fastapi import APIRouter, HTTPException, Path, UploadFile, File, Form, Depends
from bson.objectid import ObjectId
from technical_interview_helpers import (
    users_collection,
    user_tech_inter_que_collection,
    upload_audio_to_supabase,
    evaluate_audio_answer,
    generate_and_save_questions
)
from Auth.auth_service import AuthService
import motor.motor_asyncio
import os
from dotenv import load_dotenv

load_dotenv()

MONGO_URI = os.getenv("MONGO_URI")
client = motor.motor_asyncio.AsyncIOMotorClient(MONGO_URI)

# Initialize auth service
auth_service = AuthService(client)

# Initialize router
technical_interview = APIRouter()

# ============================================================================
# GET ROUTES - Question Retrieval
# ============================================================================
@technical_interview.get("/tech-interview/questions/{user_id}", tags=["Technical Interview - Question Retrieval"])
async def get_user_questions(
    user_id: str = Path(..., description="The user ID to get questions for"),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Get technical interview questions for a user. If questions don't exist, generate new ones.
    """
    try:
        # Authorization check - only allow if the authenticated user is requesting their own questions, or is admin
        if str(current_user.get("_id")) != user_id and not current_user.get("is_admin", False):
            raise HTTPException(status_code=403, detail="Not authorized to access these questions.")
        
        user = await users_collection.find_one({"_id": ObjectId(user_id)})
           
        
        if not user:
            raise HTTPException(status_code=404, detail="User not found")
        
        # Check if user is active
        if not user.get("is_active", True):
            raise HTTPException(status_code=403, detail="User account is inactive")
        
        # Check if user has passed previous rounds
        round_1 = user.get("round_1", {})
        round_1_status = round_1.get("status")
        round_1_overall_status = round_1.get("status_overall")
        
        if round_1_status != "completed":
            raise HTTPException(status_code=403, detail="You must complete Round 1 first")
        
        if round_1_overall_status != "pass":
            raise HTTPException(status_code=403, detail="You must pass Round 1 overall to proceed to technical interview")
        
        # Get the actual user ID (ObjectId) for database operations
        actual_user_id = str(user["_id"])
        
        # Check if user already has questions
        existing_questions = await user_tech_inter_que_collection.find_one({"userId": actual_user_id})
        
        if existing_questions:
            # Return existing questions
            return {
                "message": "Questions retrieved successfully",
                "questions": existing_questions["questions"],
                "total": len(existing_questions["questions"])
            }
        else:
            # Get user's experience from MongoDB
            user_experience = user.get("experience", "")
            
            # Generate new questions with user's experience
            questions = await generate_and_save_questions(actual_user_id, user_experience)
            return {
                "message": "New questions generated successfully",
                "questions": questions,
                "total": len(questions)
            }
            
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Error processing request: {str(e)}")

# POST ROUTES - Audio Management
# ============================================================================
@technical_interview.post("/tech-interview/upload-audio", tags=["Technical Interview - Audio Management"])
async def upload_audio_answer(
    audio_file: UploadFile = File(...),
    user_id: str = Form(...),
    question_id: str = Form(...),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Upload audio answer for a specific question
    """
    try:
        # Authorization check - only allow if the authenticated user is uploading for their own account, or is admin
        if str(current_user.get("_id")) != user_id and not current_user.get("is_admin", False):
            raise HTTPException(status_code=403, detail="Not authorized to upload audio for this user.")
        
        # Validate file type
        if not audio_file.filename or not audio_file.filename.lower().endswith('.mp3'):
            raise HTTPException(status_code=400, detail="Only MP3 files are supported")
        
        # Check if user_id is an email or ObjectId
        user = await users_collection.find_one({"_id": ObjectId(user_id)})
            
        
        if not user:
            raise HTTPException(status_code=404, detail="User not found")
        
        # Check if user is active
        if not user.get("is_active", True):
            raise HTTPException(status_code=403, detail="User account is inactive")
        
        # Get the actual user ID (ObjectId) for database operations
        actual_user_id = str(user["_id"])
        
        # Check if user has questions
        user_questions = await user_tech_inter_que_collection.find_one({"userId": actual_user_id})
        if not user_questions:
            raise HTTPException(status_code=404, detail="No questions found for this user")
        
        # Check if the specific question exists
        question_exists = False
        for question in user_questions["questions"]:
            if question["questionId"] == question_id:
                question_exists = True
                break
        
        if not question_exists:
            raise HTTPException(status_code=404, detail="Question not found")
        
        # Upload audio to Supabase
        audio_url = await upload_audio_to_supabase(audio_file, actual_user_id, question_id)
        
        # Update the answerUrl in MongoDB (only if it's not already set)
        result = await user_tech_inter_que_collection.update_one(
            {"userId": actual_user_id, "questions.questionId": question_id, "questions.$.answerUrl": {"$in": ["", None]}},
            {"$set": {"questions.$.answerUrl": audio_url}}
        )
        
        # If no document was modified, it might already have an answerUrl (duplicate case)
        # This is OK, so we don't raise an error - just return success
        if result.matched_count == 0:
            # Check if the question exists but already has an answerUrl
            existing_question = await user_tech_inter_que_collection.find_one(
                {"userId": actual_user_id, "questions.questionId": question_id}
            )
            if existing_question:
                # Question exists but already answered - this is fine for duplicates
                print(f"Question {question_id} already has an answer - duplicate upload handled gracefully")
            else:
                raise HTTPException(status_code=404, detail="Question not found")
        
        return {
            "message": "Audio answer uploaded successfully",
            "audio_url": audio_url,
            "user_id": actual_user_id,
            "question_id": question_id
        }
        
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Error uploading audio answer: {str(e)}")

# ============================================================================
# POST ROUTES - Answer Evaluation
# ============================================================================
@technical_interview.post("/tech-interview/evaluate-answers/{user_id}", tags=["Technical Interview - Answer Evaluation"])
async def evaluate_user_answers(
    user_id: str = Path(..., description="The user ID to evaluate answers for"),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Evaluate all audio answers for a user and return average score
    """
    try:
        # Authorization check - only allow if the authenticated user is requesting their own evaluation, or is admin
        if str(current_user.get("_id")) != user_id and not current_user.get("is_admin", False):
            raise HTTPException(status_code=403, detail="Not authorized to evaluate answers for this user.")
        
        # Check if user_id is an email or ObjectId
        user = await users_collection.find_one({"_id": ObjectId(user_id)})
            
        
        if not user:
            raise HTTPException(status_code=404, detail="User not found")
        
        # Check if user is active
        if not user.get("is_active", True):
            raise HTTPException(status_code=403, detail="User account is inactive")
        
        # Get the actual user ID (ObjectId) for database operations
        actual_user_id = str(user["_id"])
        
        # Check if technical interview has already been completed
        round_2 = user.get("round_2", {})
        technical_interview_status_existing = round_2.get("technical_interview")
        
        if technical_interview_status_existing == "completed":
            print(f"⚠️ Technical interview already completed for user {user_id}. Skipping evaluation.")
            return {
                "message": "Technical interview evaluation already completed",
                "user_id": actual_user_id,
                "technical_interview_status": round_2.get("technical_interview_status"),
                "technical_interview_score": round_2.get("technical_interview_score"),
                "note": "Evaluation was already performed previously"
            }
        
        # Get user's questions and answers
        user_questions = await user_tech_inter_que_collection.find_one({"userId": actual_user_id})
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
            question_id = question_data.get("questionId", "")
            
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
        technical_interview_status = "pass" if average_score >= 5.0 else "fail"
        
        # Update user collection with technical interview results
        update_result = await users_collection.update_one(
            {"_id": ObjectId(actual_user_id)},
            {
                "$set": {
                    "round_2.technical_interview": "completed",
                    "round_2.technical_interview_status": technical_interview_status,
                    "round_2.technical_interview_score": round(average_score, 2)
                }
            }
        )
        
        if update_result.modified_count == 0:
            print(f"Warning: Failed to update user {user_id} with technical interview results")
        
        return {
            "message": "Evaluation completed successfully",
            "user_id": actual_user_id,
            "total_questions_evaluated": len(evaluation_results),
            "average_score": round(average_score, 2),
            "performance_level": performance_level,
            "technical_interview_status": technical_interview_status,
            "evaluation_results": evaluation_results,
            "detailed_scores": {
                "excellent_answers": len([r for r in evaluation_results if r["score"] >= 8.0]),
                "good_answers": len([r for r in evaluation_results if 6.0 <= r["score"] < 8.0]),
                "fair_answers": len([r for r in evaluation_results if 4.0 <= r["score"] < 6.0]),
                "poor_answers": len([r for r in evaluation_results if r["score"] < 4.0])
            }
        }
        
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Error evaluating answers: {str(e)}") 