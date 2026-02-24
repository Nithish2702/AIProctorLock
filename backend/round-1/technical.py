from fastapi import FastAPI
from fastapi import APIRouter
from pymongo import MongoClient
import motor.motor_asyncio
from dotenv import load_dotenv
import os
from fastapi import HTTPException, Depends
from fastapi import Path
from base_models import TechnicalQuestionModel, UserTechnicalQuestionModel, UserQuestions, UserQuestion
from bson import ObjectId
from fastapi import Body
from fastapi import UploadFile, File
import tempfile
import random
import math
import aiohttp
from datetime import datetime
from technical_functions import parse_docx_and_upload_images, parse_docx_and_upload_images_relationship_based, upload_image_to_supabase
from Auth.auth_service import AuthService
 
load_dotenv()
 
MONGO_URI = os.getenv("MONGO_URI")
 
client = motor.motor_asyncio.AsyncIOMotorClient(MONGO_URI)
db = client["ProctorLockExamNext"]
collection = db["technical_questions"]
user_questions_collection = db["user_technical_questions"]
 
technical = APIRouter()
 
# Initialize auth service
auth_service = AuthService(client)
 
# Supabase setup
SUPABASE_URL = os.getenv("SUPABASE_URL")
SUPABASE_ANON_KEY = os.getenv("SUPABASE_ANON_KEY")
SUPABASE_BUCKET = "technical-questions"
# ============================================================================
# GET ROUTES - Question Retrieval
# ============================================================================
@technical.get("/technical/all_questions", response_model=list[TechnicalQuestionModel], tags=["Technical - Question Retrieval"])
async def get_all_technical_questions():
    questions = []
    async for q in collection.find():
        q.pop('_id', None)
        # Handle None values for validation
        q['main_topic'] = q.get('main_topic') or ""
        q['correct_answer'] = q.get('correct_answer') or ""
        questions.append(q)
    return questions
 
@technical.get("/technical/questionsbyid/{mongo_id}", response_model=TechnicalQuestionModel, tags=["Technical - Question Retrieval"])
async def get_single_question(mongo_id: str = Path(..., description="The MongoDB ObjectId of the question to retrieve")):
    q = await collection.find_one({"_id": ObjectId(mongo_id)})
    if not q:
        raise HTTPException(status_code=404, detail="Question not found")
    q.pop('_id', None)
    # Handle None values for validation
    q['main_topic'] = q.get('main_topic') or ""
    q['correct_answer'] = q.get('correct_answer') or ""
    return q
 
@technical.get("/technical/questions/{user_id}", response_model=list[UserTechnicalQuestionModel], tags=["Technical - Question Retrieval"])
async def get_technical_questions(
    user_id: str = Path(..., description="The user ID to get questions for"),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Get 25 questions for a specific user. If the user already has assigned questions,
    return those. Otherwise, assign new random questions and save them.
    For Programming Languages topic, filter by user's selected programming language.
    """
    # Only allow if the authenticated user is requesting their own questions, or is admin
    if str(current_user.get("_id")) != user_id and not current_user.get("is_admin", False):
        raise HTTPException(status_code=403, detail="Not authorized to access these questions.")
    try:
        # First, check if the user is registered
        user_collection = db["users"]
        user = await user_collection.find_one({"_id": ObjectId(user_id)})
        if not user:
            raise HTTPException(status_code=404, detail="User not found. Please register first.")
       
        # Check if user is active
        if not user.get("is_active", True):
            raise HTTPException(status_code=403, detail="User account is inactive.")
       
        # Check if user has passed the aptitude round
        round_1 = user.get("round_1", {})
        aptitude_status = round_1.get("aptitude_status")
        if not aptitude_status or aptitude_status != "pass":
            raise HTTPException(status_code=403, detail="You must pass the aptitude round before accessing technical questions.")
       
        # Get user's programming language preference
        user_programming_language = user.get("programmingLanguage", "")
        print(f"User programming language: {user_programming_language}")
       
        # If user doesn't have a programming language set, use a default or show warning
        if not user_programming_language:
            print("Warning: User does not have a programming language preference set")
            # You might want to set a default or handle this case differently
       
        # First, check if user already has assigned questions
        existing_user_questions = await user_questions_collection.find_one({"userId": user_id})
       
        if existing_user_questions:
            # User already has assigned questions, return them
            question_ids = [q["questionId"] for q in existing_user_questions["questions"]]
           
            # Fetch the actual questions from the technical_questions collection
            questions = []
            for question_id in question_ids:
                question = await collection.find_one({"_id": ObjectId(question_id)})
                if question:
                    # Add question_id field and remove sensitive fields
                    question['question_id'] = question_id
                    question.pop('_id', None)
                    question.pop('main_topic', None)
                    question.pop('sub_topic', None)
                    question.pop('correct_answer', None)
                    questions.append(question)
           
            return questions
       
        # User doesn't have assigned questions, create new ones
        # Get all distinct main topics
        main_topics = await collection.distinct("main_topic")
        main_topics = [topic for topic in main_topics if topic and topic.strip()]
       
        if not main_topics:
            raise HTTPException(status_code=404, detail="No main topics found")
       
        total_questions = 25
        all_selected_questions = []
       
        # First pass: Try to get equal distribution
        questions_per_main_topic = total_questions // len(main_topics)
        extra_questions = total_questions % len(main_topics)
       
        # Track how many questions we actually got from each topic
        topic_question_counts = {}
        print(f"Target questions per topic: {questions_per_main_topic} (with {extra_questions} extra)")
       
        # Process each main topic
        for i, main_topic in enumerate(main_topics):
            # Calculate questions for this main topic (distribute extra questions to first few topics)
            current_topic_questions = questions_per_main_topic + (1 if i < extra_questions else 0)
           
            # Special handling for Programming Languages topic
            if main_topic.lower() == "programming languages" and user_programming_language:
                # Filter by user's programming language subtopic
                print(f"Filtering Programming Languages for subtopic: {user_programming_language}")
                pipeline = [
                    {"$match": {
                        "main_topic": main_topic,
                        "sub_topic": {"$regex": f"^{user_programming_language}$", "$options": "i"}
                    }},
                    {"$sample": {"size": current_topic_questions}}
                ]
               
                # Check if we got enough questions for this language
                topic_questions_temp = []
                async for q in collection.aggregate(pipeline):
                    question_id = str(q['_id'])
                    topic_questions_temp.append(question_id)
               
                # If we don't have enough questions for the specific language, fall back to general programming questions
                if len(topic_questions_temp) < current_topic_questions:
                    print(f"Only {len(topic_questions_temp)} questions found for {user_programming_language}, falling back to general programming questions")
                    remaining_needed = current_topic_questions - len(topic_questions_temp)
                   
                    # Get general programming questions (without specific language filter)
                    fallback_pipeline = [
                        {"$match": {"main_topic": main_topic}},
                        {"$sample": {"size": remaining_needed}}
                    ]
                   
                    async for q in collection.aggregate(fallback_pipeline):
                        question_id = str(q['_id'])
                        if question_id not in topic_questions_temp:
                            topic_questions_temp.append(question_id)
               
                topic_questions = topic_questions_temp
            else:
                # Regular filtering for other topics
                pipeline = [
                    {"$match": {"main_topic": main_topic}},
                    {"$sample": {"size": current_topic_questions}}
                ]
               
                topic_questions = []
                async for q in collection.aggregate(pipeline):
                    question_id = str(q['_id'])  # Store the ID before removing it
                    topic_questions.append(question_id)
           
            all_selected_questions.extend(topic_questions)
            topic_question_counts[main_topic] = len(topic_questions)
            print(f"Selected {len(topic_questions)} questions from {main_topic}")
       
        # If we don't have enough questions, fill from topics with more questions
        if len(all_selected_questions) < total_questions:
            remaining_needed = total_questions - len(all_selected_questions)
           
            # Get all questions from all topics, with special handling for Programming Languages
            all_available_questions = []
            async for q in collection.find():
                question_id = str(q['_id'])
                main_topic = q.get('main_topic', '')
               
                # For Programming Languages, only include if it matches user's language
                if main_topic.lower() == "programming languages":
                    if user_programming_language and q.get('sub_topic', '').lower() == user_programming_language.lower():
                        all_available_questions.append(question_id)
                        print(f"Including Programming Languages question for {user_programming_language}: {q.get('sub_topic', '')}")
                    else:
                        print(f"Skipping Programming Languages question: {q.get('sub_topic', '')} (user selected: {user_programming_language})")
                else:
                    all_available_questions.append(question_id)
           
            # Remove questions we already selected
            selected_ids = set(all_selected_questions)
            available_for_fill = [qid for qid in all_available_questions if qid not in selected_ids]
           
            # Randomly select remaining questions
            if available_for_fill:
                additional_questions = random.sample(available_for_fill, min(remaining_needed, len(available_for_fill)))
                all_selected_questions.extend(additional_questions)
       
        # Shuffle the final list to randomize the order
        random.shuffle(all_selected_questions)
       
        # Ensure we have exactly 25 questions (trim if necessary)
        final_question_ids = all_selected_questions[:25]
        print(f"Final question distribution: {topic_question_counts}")
        print(f"Total questions selected: {len(final_question_ids)}")
       
        # Save the question assignments to MongoDB (store only questionId and selectedOption)
        user_question_data = {
            "userId": user_id,
            "questions": [
                {
                    "questionId": qid,
                    "selectedOption": None
                }
                for qid in final_question_ids
            ]
        }
       
        # Insert or update the user's question assignments
        await user_questions_collection.replace_one(
            {"userId": user_id},
            user_question_data,
            upsert=True
        )
        # Set technical round as ongoing in user profile
        await user_collection.update_one(
            {"_id": ObjectId(user_id)},
            {"$set": {"round_1.technical": "ongoing"}}
        )
       
        # Return the full question details for the assigned questions
        questions = []
        for question_id in final_question_ids:
            question = await collection.find_one({"_id": ObjectId(question_id)})
            if question:
                # Add question_id field and remove sensitive fields
                question['question_id'] = question_id
                question.pop('_id', None)
                question.pop('main_topic', None)
                question.pop('sub_topic', None)
                question.pop('correct_answer', None)
                questions.append(question)
       
        return questions
       
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Error fetching balanced questions: {str(e)}")
 
 
 
 
 
# ============================================================================
# POST ROUTES - Question Upload
# ============================================================================
@technical.post("/technical/upload_docx", tags=["Technical - Question Upload"])
async def upload_docx(file: UploadFile = File(...)):
    if not file.filename or not file.filename.endswith(".docx"):
        raise HTTPException(status_code=400, detail="Only .docx files are supported.")
   
    # Read file bytes directly
    file_bytes = await file.read()
    
    # Process the file using the superior relationship-based approach (most accurate)
    questions = await parse_docx_and_upload_images_relationship_based(file_bytes)
 
    # Save each question to MongoDB
    inserted_ids = []
    for q in questions:
        result = await collection.insert_one(q)
        inserted_ids.append(str(result.inserted_id))
   
    # Debug information
    debug_info = []
    for i, q in enumerate(questions, 1):
        debug_info.append({
            "question_number": i,
            "has_question_image": bool(q.get("question_img")),
            "question_img_url": q.get("question_img"),
            "options_with_images": {
                k: bool(v.get("img_url")) for k, v in q.get("options", {}).items()
            }
        })
   
    return {
        "message": "Questions uploaded successfully",
        "inserted": len(inserted_ids),
        "ids": inserted_ids,
        "debug_info": debug_info
    }

@technical.post("/technical/test_upload", tags=["Technical - Testing"])
async def test_upload_approach(file: UploadFile = File(...)):
    """
    Test endpoint to verify the new image upload approach works correctly.
    This doesn't save to database, just tests the parsing and upload logic.
    """
    if not file.filename or not file.filename.endswith(".docx"):
        raise HTTPException(status_code=400, detail="Only .docx files are supported.")
    
    try:
        # Test the relationship-based approach
        file_bytes = await file.read()
        questions = await parse_docx_and_upload_images_relationship_based(file_bytes)
        
        # Count images
        total_images = 0
        for q in questions:
            if q.get("question_img"):
                total_images += 1
            for option_data in q.get("options", {}).values():
                if option_data.get("img_url"):
                    total_images += 1
        
        result = {
            "success": True,
            "questions_count": len(questions),
            "actual_images": total_images,
            "questions": questions
        }
        
        return {
            "message": "Test completed",
            "result": result
        }
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Test failed: {str(e)}")
 
@technical.post("/technical/upload_single_question", response_model=TechnicalQuestionModel, tags=["Technical - Question Upload"])
async def upload_single_question(question: dict = Body(...)):
    question.pop('_id', None)
    await collection.insert_one(question)
    return question
 
# ============================================================================
# PUT ROUTES - Question Update
# ============================================================================
@technical.put("/technical/questionsbyid/{mongo_id}", response_model=TechnicalQuestionModel, tags=["Technical - Question Update"])
async def update_single_question(mongo_id: str, update: dict):
    update = {k: v for k, v in update.items() if k != "_id"}
    result = await collection.find_one_and_update(
        {"_id": ObjectId(mongo_id)},
        {"$set": update},
        return_document=True
    )
    if not result:
        raise HTTPException(status_code=404, detail="Question not found")
    result.pop('_id', None)
    # Handle None values for validation
    result['main_topic'] = result.get('main_topic') or ""
    result['correct_answer'] = result.get('correct_answer') or ""
    return result
 
# ============================================================================
# DELETE ROUTES - Question Management
# ============================================================================
@technical.delete("/technical/delete_all_questions", tags=["Technical - Question Management"])
async def delete_all_questions():
    # First, get all questions to extract image URLs
    questions = []
    async for q in collection.find():
        questions.append(q)
   
    # Extract all image URLs from questions
    image_urls = []
    for q in questions:
        # Question image
        if q.get('question_img'):
            image_urls.append(q['question_img'])
       
        # Option images
        options = q.get('options', {})
        for option_key, option_data in options.items():
            if isinstance(option_data, dict) and option_data.get('img_url'):
                image_urls.append(option_data['img_url'])
   
    # Delete images from Supabase
    deleted_images = 0
    for image_url in image_urls:
        try:
            # Extract filename from URL
            filename = image_url.split('/')[-1]
            delete_url = f"{SUPABASE_URL}/storage/v1/object/{SUPABASE_BUCKET}/{filename}"
            headers = {
                "Authorization": f"Bearer {SUPABASE_ANON_KEY}",
                "apikey": SUPABASE_ANON_KEY
            }
           
            async with aiohttp.ClientSession() as session:
                async with session.delete(delete_url, headers=headers) as resp:
                    if resp.status in [200, 204]:
                        deleted_images += 1
        except Exception as e:
            # Log error but continue with deletion
            print(f"Failed to delete image {image_url}: {e}")
   
    # Delete all questions from MongoDB
    result = await collection.delete_many({})
   
    return {
        "deleted_count": result.deleted_count,
        "deleted_images": deleted_images,
        "total_images_found": len(image_urls)
    }
 
@technical.delete("/technical/delete_single_question/{mongo_id}", tags=["Technical - Question Management"])
async def delete_single_question(mongo_id: str = Path(..., description="The MongoDB ObjectId of the question to delete")):
    # First, get the question to extract image URLs
    q = await collection.find_one({"_id": ObjectId(mongo_id)})
    if not q:
        raise HTTPException(status_code=404, detail="Question not found")
   
    # Extract image URLs from the question
    image_urls = []
   
    # Question image
    if q.get('question_img'):
        image_urls.append(q['question_img'])
   
    # Option images
    options = q.get('options', {})
    for option_key, option_data in options.items():
        if isinstance(option_data, dict) and option_data.get('img_url'):
            image_urls.append(option_data['img_url'])
   
    # Delete images from Supabase
    deleted_images = 0
    for image_url in image_urls:
        try:
            # Extract filename from URL
            filename = image_url.split('/')[-1]
            delete_url = f"{SUPABASE_URL}/storage/v1/object/{SUPABASE_BUCKET}/{filename}"
            headers = {
                "Authorization": f"Bearer {SUPABASE_ANON_KEY}",
                "apikey": SUPABASE_ANON_KEY
            }
           
            async with aiohttp.ClientSession() as session:
                async with session.delete(delete_url, headers=headers) as resp:
                    if resp.status in [200, 204]:
                        deleted_images += 1
        except Exception as e:
            # Log error but continue with deletion
            print(f"Failed to delete image {image_url}: {e}")
   
    # Delete the question from MongoDB
    result = await collection.delete_one({"_id": ObjectId(mongo_id)})
   
    return {
        "deleted": result.deleted_count > 0,
        "deleted_images": deleted_images,
        "total_images_found": len(image_urls)
    }
 
 
# ============================================================================
# USER ANSWER ROUTES
# ============================================================================
@technical.post("/technical/save_answer/{user_id}", tags=["Technical - User Answers"])
async def save_user_answer(
    user_id: str = Path(..., description="The user ID"),
    question_id: str = Body(...),
    selected_option: str = Body(...),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Save a user's answer for a specific question.
    """
    try:
        # Only allow if the authenticated user is requesting their own answers, or is admin
        if str(current_user.get("_id")) != user_id and not current_user.get("is_admin", False):
            raise HTTPException(status_code=403, detail="Not authorized to save answers for this user.")
       
        # First, check if the user is registered and has passed aptitude
        user_collection = db["users"]
        user = await user_collection.find_one({"_id": ObjectId(user_id)})
        if not user:
            raise HTTPException(status_code=404, detail="User not found. Please register first.")
       
        # Check if user is active
        if not user.get("is_active", True):
            raise HTTPException(status_code=403, detail="User account is inactive.")
       
        # Check if user has passed the aptitude round
        round_1 = user.get("round_1", {})
        aptitude_status = round_1.get("aptitude_status")
        if not aptitude_status or aptitude_status != "pass":
            raise HTTPException(status_code=403, detail="You must pass the aptitude round before accessing technical questions.")
       
        # Find the user's questions document
        user_questions = await user_questions_collection.find_one({"userId": user_id})
       
        if not user_questions:
            raise HTTPException(status_code=404, detail="User questions not found. Please get questions first.")
       
        # Find the specific question in the user's questions array
        question_found = False
        for question in user_questions["questions"]:
            if question["questionId"] == question_id:
                question["selectedOption"] = selected_option
                question_found = True
                break
       
        if not question_found:
            raise HTTPException(status_code=404, detail="Question not found in user's assigned questions")
       
        # Update the user's questions document (store only questionId and selectedOption)
        # Remove any extra fields if present
        cleaned_questions = [
            {"questionId": q["questionId"], "selectedOption": q.get("selectedOption")}
            for q in user_questions["questions"]
        ]
        await user_questions_collection.update_one(
            {"userId": user_id},
            {"$set": {"questions": cleaned_questions}}
        )
       
        return {"message": "Answer saved successfully"}
       
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Error saving answer: {str(e)}")
 
 
@technical.get("/technical/question_answers/{question_id}", tags=["Technical - User Answers"])
async def get_question_answers(question_id: str = Path(..., description="The question ID to get answers for")):
    """
    Get all user answers for a specific question.
    """
    try:
        # Find all users who have answered this specific question
        pipeline = [
            {"$unwind": "$questions"},
            {"$match": {"questions.questionId": question_id}},
            {"$project": {
                "userId": 1,
                "questionId": "$questions.questionId",
                "selectedOption": "$questions.selectedOption"
            }}
        ]
       
        answers = []
        async for result in user_questions_collection.aggregate(pipeline):
            answers.append({
                "userId": result["userId"],
                "questionId": result["questionId"],
                "selectedOption": result["selectedOption"]
            })
       
        return {
            "questionId": question_id,
            "totalAnswers": len(answers),
            "answers": answers
        }
       
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Error fetching question answers: {str(e)}")
 
 
@technical.get("/technical/user_answers/{user_id}", tags=["Technical - User Answers"])
async def get_user_answers(
    user_id: str = Path(..., description="The user ID to get answers for"),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Get all answers for a specific user.
    """
    try:
        # Only allow if the authenticated user is requesting their own answers, or is admin
        if str(current_user.get("_id")) != user_id and not current_user.get("is_admin", False):
            raise HTTPException(status_code=403, detail="Not authorized to access answers for this user.")
       
        # First, check if the user is registered and has passed aptitude
        user_collection = db["users"]
        user = await user_collection.find_one({"_id": ObjectId(user_id)})
        if not user:
            raise HTTPException(status_code=404, detail="User not found. Please register first.")
       
        # Check if user is active
        if not user.get("is_active", True):
            raise HTTPException(status_code=403, detail="User account is inactive.")
       
        # Check if user has passed the aptitude round
        round_1 = user.get("round_1", {})
        aptitude_status = round_1.get("aptitude_status")
        if not aptitude_status or aptitude_status != "pass":
            raise HTTPException(status_code=403, detail="You must pass the aptitude round before accessing technical questions.")
       
        user_questions = await user_questions_collection.find_one({"userId": user_id})
       
        if not user_questions:
            raise HTTPException(status_code=404, detail="User questions not found")
       
        return {
            "userId": user_id,
            "questions": user_questions["questions"]
        }
       
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Error fetching user answers: {str(e)}")
 
 
@technical.delete("/technical/reset_user_questions/{user_id}", tags=["Technical - User Answers"])
async def reset_user_questions(
    user_id: str = Path(..., description="The user ID to reset questions for"),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Reset/delete a user's assigned questions and answers.
    """
    try:
        # Only allow if the authenticated user is requesting their own reset, or is admin
        if str(current_user.get("_id")) != user_id and not current_user.get("is_admin", False):
            raise HTTPException(status_code=403, detail="Not authorized to reset questions for this user.")
       
        result = await user_questions_collection.delete_one({"userId": user_id})
       
        if result.deleted_count == 0:
            raise HTTPException(status_code=404, detail="User questions not found")
       
        return {"message": "User questions reset successfully"}
       
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Error resetting user questions: {str(e)}")
 
 
@technical.post("/technical/verify_answers/{user_id}", tags=["Technical - Answer Verification"])
async def verify_technical_answers(
    user_id: str = Path(..., description="The user ID to verify answers for"),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Verify user's technical answers against correct answers and calculate marks.
    Returns the total marks and saves them to the user's profile.
    """
    try:
        # Only allow if the authenticated user is requesting their own verification, or is admin
        if str(current_user.get("_id")) != user_id and not current_user.get("is_admin", False):
            raise HTTPException(status_code=403, detail="Not authorized to verify answers for this user.")
       
        # First, check if the user is registered
        user_collection = db["users"]
        user = await user_collection.find_one({"_id": ObjectId(user_id)})
        if not user:
            raise HTTPException(status_code=404, detail="User not found. Please register first.")
       
        # Check if user is active
        if not user.get("is_active", True):
            raise HTTPException(status_code=403, detail="User account is inactive.")
        
        # Check if technical evaluation has already been completed
        round_1 = user.get("round_1", {})
        technical_status_existing = round_1.get("technical")
        
        if technical_status_existing == "completed":
            print(f"⚠️ Technical evaluation already completed for user {user_id}. Skipping evaluation but will send email.")
            
            # Get existing results for email
            technical_status = round_1.get("technical_status", "unknown")
            user_email = user.get("email")
            user_name = user.get("name", user.get("email", user_id))
            
            # Send email with existing results
            if user_email and user_name:
                # Import email service for technical results
                from r1_email_service import email_service
                
                # Send technical evaluation results email
                email_sent = email_service.send_technical_results_email(
                    user_email=user_email,
                    user_name=user_name,
                    technical_status=technical_status,
                    user_id=user_id
                )
                
                if email_sent:
                    print(f"✅ Email sent successfully to {user_email} for existing technical evaluation results.")
                else:
                    print(f"⚠️ Failed to send email to {user_email} for existing technical evaluation results.")
            else:
                print(f"⚠️ User {user_id} does not have an email address. Cannot send technical evaluation results.")
            
            return {
                "message": "Technical evaluation already completed",
                "user_id": user_id,
                "technical_status": technical_status,
                "note": "Evaluation was already performed previously, email sent with existing results"
            }
       
        # Check if user has passed the aptitude round
        # aptitude_status = user.get("aptitude_status")
        # if not aptitude_status or aptitude_status != "pass":
        #     raise HTTPException(status_code=403, detail="You must pass the aptitude round before accessing technical questions.")
       
        # Get user's assigned questions and answers
        user_questions = await user_questions_collection.find_one({"userId": user_id})
        if not user_questions:
            raise HTTPException(status_code=404, detail="User questions not found. Please get questions first.")
       
        total_questions = len(user_questions["questions"])
        if total_questions == 0:
            raise HTTPException(status_code=400, detail="No questions found for user")
       
        correct_answers = 0
        incorrect_answers = 0
        unanswered_questions = 0
       
        # Check each question
        for user_question in user_questions["questions"]:
            question_id = user_question["questionId"]
            selected_option = user_question.get("selectedOption")
           
            # Get the original question with correct answer
            original_question = await collection.find_one({"_id": ObjectId(question_id)})
            if not original_question:
                continue
           
            correct_answer = original_question.get("correct_answer", "")
           
            # Check if user answered the question
            if selected_option is None or selected_option == "":
                unanswered_questions += 1
            else:
                # Check if answer is correct
                is_correct = selected_option.strip().lower() == correct_answer.strip().lower()
               
                if is_correct:
                    correct_answers += 1
                else:
                    incorrect_answers += 1
       
        # Calculate total marks
        total_marks = correct_answers
        total_possible_marks = total_questions
       
        # Calculate percentage
        percentage = (total_marks / total_possible_marks) * 100 if total_possible_marks > 0 else 0
       
        # Determine pass/fail status (65% or higher to pass)
        status = "pass" if percentage >= 65 else "fail"
       
        # Save status to user's profile
        # Check all round_1 section statuses for overall round_1 status
        user_profile = await user_collection.find_one({"_id": ObjectId(user_id)})
        round_1 = user_profile.get("round_1", {})
        # Update this section
        await user_collection.update_one(
            {"_id": ObjectId(user_id)},
            {"$set": {"round_1.technical_status": status, "round_1.technical": "completed"}}
        )
        # Re-fetch after update
        user_profile = await user_collection.find_one({"_id": ObjectId(user_id)})
        round_1 = user_profile.get("round_1", {})
        # Check all three statuses
        aptitude_status = round_1.get("aptitude_status")
        technical_status = round_1.get("technical_status")
        coding_status = round_1.get("coding_status")
        if aptitude_status == "pass" and technical_status == "pass" and coding_status == "pass":
            round1_status = "pass"
        else:
            round1_status = "fail"
        # If all three are completed, round_1 is completed, else ongoing
        completed_sections = [round_1.get("aptitude"), round_1.get("technical"), round_1.get("coding")]
        if all(s == "completed" for s in completed_sections):
            round1_progress = "completed"
        else:
            round1_progress = "ongoing"
        await user_collection.update_one(
            {"_id": ObjectId(user_id)},
            {"$set": {"round_1.status": round1_progress, "round_1.status_overall": round1_status}}
        )
        return {"status": status, "round_1_status": round1_status, "round_1_progress": round1_progress}
       
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Error verifying technical answers: {str(e)}")