from fastapi import FastAPI
from fastapi import APIRouter
from pymongo import MongoClient
import motor.motor_asyncio
from dotenv import load_dotenv
import os
from fastapi import HTTPException, Depends
from fastapi import Path
from base_models import AptitudeQuestionModel, UserAptitudeQuestionModel, UserQuestions, UserQuestion
from bson import ObjectId
from fastapi import Body
from fastapi import UploadFile, File
import tempfile
import random
import math
import aiohttp
from datetime import datetime
from aptitude_functions import parse_docx_and_upload_images, parse_docx_and_upload_images_structured, parse_docx_and_upload_images_safe, parse_docx_and_upload_images_memory, parse_docx_and_upload_images_simple, parse_docx_and_upload_images_relationship_based, upload_image_to_supabase, validate_image_upload
from Auth.auth_service import AuthService



load_dotenv()

MONGO_URI = os.getenv("MONGO_URI")

client = motor.motor_asyncio.AsyncIOMotorClient(MONGO_URI)
db = client["ProctorLockExamNext"]
collection = db["aptitude_questions"]
user_questions_collection = db["user_aptitude_questions"]

# Initialize auth service
auth_service = AuthService(client)

aptitude = APIRouter()

# Supabase setup
SUPABASE_URL = os.getenv("SUPABASE_URL")
SUPABASE_ANON_KEY = os.getenv("SUPABASE_ANON_KEY")
SUPABASE_BUCKET = "aptitude-questions"

# Instantiate AuthService for authentication dependency
# Use the same client as the rest of this file
# (client is already defined as motor.motor_asyncio.AsyncIOMotorClient(MONGO_URI))
auth_service = AuthService(client)


# ============================================================================
# GET ROUTES - Question Retrieval
# ============================================================================
@aptitude.get("/aptitude/all_questions", response_model=list[AptitudeQuestionModel], tags=["Aptitude - Question Retrieval"])
async def get_all_aptitude_questions():
    questions = []
    async for q in collection.find():
        q.pop('_id', None)
        # Handle None values for validation
        q['main_topic'] = q.get('main_topic') or ""
        q['sub_topic'] = q.get('sub_topic') or ""
        q['correct_answer'] = q.get('correct_answer') or ""
        questions.append(q)
    return questions

@aptitude.get("/aptitude/questionsbyid/{mongo_id}", response_model=AptitudeQuestionModel, tags=["Aptitude - Question Retrieval"])
async def get_single_question(mongo_id: str = Path(..., description="The MongoDB ObjectId of the question to retrieve")):
    q = await collection.find_one({"_id": ObjectId(mongo_id)})
    if not q:
        raise HTTPException(status_code=404, detail="Question not found")
    q.pop('_id', None)
    # Handle None values for validation
    q['main_topic'] = q.get('main_topic') or ""
    q['sub_topic'] = q.get('sub_topic') or ""
    q['correct_answer'] = q.get('correct_answer') or ""
    return q

@aptitude.get("/aptitude/questions/{user_id}", response_model=list[UserAptitudeQuestionModel], tags=["Aptitude - Question Retrieval"])
async def get_aptitude_questions(
    user_id: str = Path(..., description="The user ID to get questions for"),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Get 25 questions for a specific user. If the user already has assigned questions,
    return those. Otherwise, assign new random questions and save them.
    """
    # Only allow if the authenticated user is requesting their own questions, or is admin
    if str(current_user.get("_id")) != user_id and not current_user.get("is_admin", False):
        raise HTTPException(status_code=403, detail="Not authorized to access these questions.")
    try:
        print(f"Debug: Authenticated user ID: {current_user.get('_id')}")
        print(f"Debug: Requested user ID: {user_id}")
        
        # Validate that user_id is a valid ObjectId
        from bson import ObjectId
        try:
            ObjectId(user_id)
        except Exception:
            raise HTTPException(status_code=400, detail="Invalid user ID format. Must be a valid ObjectId.")
        
        # Check if user_id matches the authenticated user's ObjectId
        if str(current_user["_id"]) != user_id:
            raise HTTPException(status_code=403, detail="You can only access your own questions.")
        
        user_object_id = user_id
        
        # First, check if the user is registered
        user_collection = db["users"]
        user = await user_collection.find_one({"_id": ObjectId(user_object_id)})
        if not user:
            raise HTTPException(status_code=404, detail="User not found. Please register first.")
        
        # Check if user is active
        if not user.get("is_active", True):
            raise HTTPException(status_code=403, detail="User account is inactive.")
        
        # First, check if user already has assigned questions
        existing_user_questions = await user_questions_collection.find_one({"userId": user_object_id})
        
        if existing_user_questions:
            # User already has assigned questions, return them in order
            question_ids = [q["questionId"] for q in existing_user_questions["questions"]]
            
            # Fetch the actual questions from the aptitude_questions collection in order
            questions = []
            for question_id in question_ids:
                question = await collection.find_one({"_id": ObjectId(question_id)})
                if question:
                    # Add question_id for frontend to use when saving answers
                    question["question_id"] = str(question["_id"])
                    # Remove sensitive fields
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
        
        # Randomize the order of main topics for each user
        random.shuffle(main_topics)
        
        total_questions = 25
        questions_per_main_topic = total_questions // len(main_topics)
        extra_questions = total_questions % len(main_topics)
        
        all_selected_questions = []
        selected_question_ids = []
        
        print(f"Debug: Found {len(main_topics)} main topics (randomized order): {main_topics}")
        
        # Process each main topic in randomized order
        for i, main_topic in enumerate(main_topics):
            # Calculate questions for this main topic (distribute extra questions to first few topics)
            current_topic_questions = questions_per_main_topic + (1 if i < extra_questions else 0)
            
            print(f"Debug: Main topic '{main_topic}' should get {current_topic_questions} questions")
            
            # Get all distinct subtopics for this main topic
            subtopics = await collection.distinct("sub_topic", {"main_topic": main_topic})
            subtopics = [subtopic for subtopic in subtopics if subtopic and subtopic.strip()]
            
            # Randomize the order of subtopics for each user
            random.shuffle(subtopics)
            
            print(f"Debug: Found {len(subtopics)} subtopics for '{main_topic}' (randomized order): {subtopics}")
            
            if not subtopics:
                # If no subtopics, get random questions from this main topic
                pipeline = [
                    {"$match": {"main_topic": main_topic}},
                    {"$sample": {"size": current_topic_questions}}
                ]
                topic_questions_found = 0
                async for q in collection.aggregate(pipeline):
                    question_id = str(q["_id"])
                    selected_question_ids.append(question_id)
                    
                    # Add question_id for frontend to use when saving answers
                    q["question_id"] = question_id
                    # Remove sensitive fields for response
                    q.pop('_id', None)
                    q.pop('main_topic', None)
                    q.pop('sub_topic', None)
                    q.pop('correct_answer', None)
                    all_selected_questions.append(q)
                    topic_questions_found += 1
                
                print(f"Debug: Found {topic_questions_found} questions for main topic '{main_topic}' (no subtopics)")
                continue
            
            # Calculate questions per subtopic
            questions_per_subtopic = current_topic_questions // len(subtopics)
            extra_subtopic_questions = current_topic_questions % len(subtopics)
            
            # If we have more subtopics than questions needed, randomly select subtopics
            if len(subtopics) > current_topic_questions:
                selected_subtopics = random.sample(subtopics, current_topic_questions)
                questions_per_subtopic = 1
                extra_subtopic_questions = 0
                print(f"Debug: Randomly selected {len(selected_subtopics)} subtopics from {len(subtopics)} available")
            else:
                selected_subtopics = subtopics
            
            # Get questions from each selected subtopic
            for j, subtopic in enumerate(selected_subtopics):
                # Calculate questions for this subtopic
                current_subtopic_questions = questions_per_subtopic + (1 if j < extra_subtopic_questions else 0)
                
                print(f"Debug: Subtopic '{subtopic}' should get {current_subtopic_questions} questions")
                
                if current_subtopic_questions > 0:
                    # Get random questions from this subtopic
                    pipeline = [
                        {"$match": {"main_topic": main_topic, "sub_topic": subtopic}},
                        {"$sample": {"size": current_subtopic_questions}}
                    ]
                    subtopic_questions_found = 0
                    async for q in collection.aggregate(pipeline):
                        question_id = str(q["_id"])
                        selected_question_ids.append(question_id)
                        
                        # Add question_id for frontend to use when saving answers
                        q["question_id"] = question_id
                        # Remove sensitive fields for response
                        q.pop('_id', None)
                        q.pop('main_topic', None)
                        q.pop('sub_topic', None)
                        q.pop('correct_answer', None)
                        all_selected_questions.append(q)
                        subtopic_questions_found += 1
                    
                    print(f"Debug: Found {subtopic_questions_found} questions for subtopic '{subtopic}'")
        
        print(f"Debug: Total questions collected before fallback: {len(all_selected_questions)}")
        
        # If we don't have enough questions, get more random questions to reach 25
        if len(all_selected_questions) < total_questions:
            needed_questions = total_questions - len(all_selected_questions)
            print(f"Debug: Need {needed_questions} more questions to reach {total_questions}")
            
            # Get all question IDs we already have to avoid duplicates
            existing_question_ids = set(selected_question_ids)
            
            # Get additional random questions
            pipeline = [
                {"$match": {"_id": {"$nin": [ObjectId(qid) for qid in existing_question_ids]}}},
                {"$sample": {"size": needed_questions}}
            ]
            
            additional_questions_found = 0
            async for q in collection.aggregate(pipeline):
                question_id = str(q["_id"])
                selected_question_ids.append(question_id)
                
                # Add question_id for frontend to use when saving answers
                q["question_id"] = question_id
                # Remove sensitive fields for response
                q.pop('_id', None)
                q.pop('main_topic', None)
                q.pop('sub_topic', None)
                q.pop('correct_answer', None)
                all_selected_questions.append(q)
                additional_questions_found += 1
            
            print(f"Debug: Added {additional_questions_found} additional questions")
        
        # Final fallback: If still don't have 25 questions, get completely random questions
        if len(all_selected_questions) < total_questions:
            remaining_needed = total_questions - len(all_selected_questions)
            print(f"Debug: Still need {remaining_needed} more questions, getting completely random questions")
            
            # Get completely random questions without any constraints
            pipeline = [
                {"$sample": {"size": remaining_needed}}
            ]
            
            fallback_questions_found = 0
            async for q in collection.aggregate(pipeline):
                question_id = str(q["_id"])
                # Check if this question ID is already in our list
                if question_id not in selected_question_ids:
                    selected_question_ids.append(question_id)
                    
                    # Add question_id for frontend to use when saving answers
                    q["question_id"] = question_id
                    # Remove sensitive fields for response
                    q.pop('_id', None)
                    q.pop('main_topic', None)
                    q.pop('sub_topic', None)
                    q.pop('correct_answer', None)
                    all_selected_questions.append(q)
                    fallback_questions_found += 1
                    
                    if len(all_selected_questions) >= total_questions:
                        break
            
            print(f"Debug: Added {fallback_questions_found} fallback questions")
        
        # Ensure we have exactly 25 questions (trim if necessary)
        final_questions = all_selected_questions[:25]
        final_question_ids = selected_question_ids[:25]
        
        print(f"Debug: Final questions count: {len(final_questions)}")
        print(f"Debug: Final question IDs count: {len(final_question_ids)}")
        
        # Validate that we have exactly 25 questions
        if len(final_questions) != total_questions:
            print(f"WARNING: Expected {total_questions} questions but got {len(final_questions)}")
            # If we still don't have 25 questions, this is an error
            if len(final_questions) < total_questions:
                raise HTTPException(status_code=500, detail=f"Unable to assign {total_questions} questions. Only {len(final_questions)} questions available in database.")
        
        # Save the assigned questions to the user_aptitude_questions collection
        user_questions_data = {
            "userId": user_object_id,
            "questions": [
                {"questionId": qid, "selectedOption": None}
                for qid in selected_question_ids
            ]
        }
        await user_questions_collection.insert_one(user_questions_data)
        # Set aptitude round as ongoing in user profile
        await user_collection.update_one(
            {"_id": ObjectId(user_object_id)},
            {"$set": {"round_1.aptitude": "ongoing"}}
        )
        
        return final_questions
        
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Error fetching questions for user: {str(e)}")

# ============================================================================
# POST ROUTES - Question Upload
# ============================================================================
@aptitude.post("/aptitude/upload_docx", tags=["Aptitude - Question Upload"])
async def upload_docx(file: UploadFile = File(...)):
    if not file.filename or not file.filename.endswith(".docx"):
        raise HTTPException(status_code=400, detail="Only .docx files are supported.")
    
    try:
        # Read file bytes directly
        file_bytes = await file.read()
        
        # Process the file using the superior relationship-based approach (most accurate)
        questions = await parse_docx_and_upload_images_relationship_based(file_bytes)
        
        # Get expected image count from the processed questions
        total_images = 0
        for q in questions:
            if q.get("question_img"):
                total_images += 1
            for option_data in q.get("options", {}).values():
                if option_data.get("img_url"):
                    total_images += 1
        
        # Save each question to MongoDB
        inserted_ids = []
        for q in questions:
            result = await collection.insert_one(q)
            inserted_ids.append(str(result.inserted_id))
        
        # Validate the upload
        validation_report = await validate_image_upload(questions, total_images)
        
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
            "debug_info": debug_info,
            "validation_report": validation_report
        }
        
    except Exception as e:
        print(f"Error in upload_docx: {str(e)}")
        raise HTTPException(status_code=500, detail=f"Error processing file: {str(e)}")

@aptitude.post("/aptitude/upload_single_question", response_model=AptitudeQuestionModel, tags=["Aptitude - Question Upload"])
async def upload_single_question(question: dict = Body(...)):
    question.pop('_id', None)
    await collection.insert_one(question)
    return question

# ============================================================================
# PUT ROUTES - Question Update
# ============================================================================
@aptitude.put("/aptitude/questionsbyid/{mongo_id}", response_model=AptitudeQuestionModel, tags=["Aptitude - Question Update"])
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
    result['sub_topic'] = result.get('sub_topic') or ""
    result['correct_answer'] = result.get('correct_answer') or ""
    return result

# ============================================================================
# DELETE ROUTES - Question Management
# ============================================================================
@aptitude.delete("/aptitude/delete_all_questions", tags=["Aptitude - Question Management"])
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

@aptitude.delete("/aptitude/delete_single_question/{mongo_id}", tags=["Aptitude - Question Management"])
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
@aptitude.post("/aptitude/save_answer/{user_id}", tags=["Aptitude - User Answers"])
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
        # Authorization check - only allow if the authenticated user is saving their own answer, or is admin
        if str(current_user.get("_id")) != user_id and not current_user.get("is_admin", False):
            raise HTTPException(status_code=403, detail="Not authorized to save answers for this user.")
        
        print(f"[save_answer] user_id: {user_id}, question_id: {question_id}, selected_option: {selected_option}")
        # Validate that user_id is a valid ObjectId
        from bson import ObjectId
        try:
            ObjectId(user_id)
        except Exception:
            raise HTTPException(status_code=400, detail="Invalid user ID format. Must be a valid ObjectId.")
        
        user_collection = db["users"]
        user = await user_collection.find_one({"_id": ObjectId(user_id)})
        print(f"[save_answer] user found by ObjectId: {user is not None}")
        if not user:
            print(f"[save_answer] User not found for _id: {user_id}")
            raise HTTPException(status_code=404, detail="User not found. Please register first.")
        
        user_object_id = user_id
        # Find the user's questions document
        user_questions = await user_questions_collection.find_one({"userId": user_object_id})
        print(f"[save_answer] user_questions found: {user_questions is not None}")
        if not user_questions:
            print(f"[save_answer] User questions not found for userId: {user_object_id}")
            raise HTTPException(status_code=404, detail="User questions not found. Please get questions first.")
        # Find the specific question in the user's questions array
        question_found = False
        for question in user_questions["questions"]:
            if question["questionId"] == question_id:
                print(f"[save_answer] Found questionId in user questions. Updating selectedOption to {selected_option}")
                question["selectedOption"] = selected_option
                question_found = True
                break
        if not question_found:
            print(f"[save_answer] QuestionId {question_id} not found in user's assigned questions.")
            raise HTTPException(status_code=404, detail="Question not found in user's assigned questions")
        # Update the user's questions document
        print(f"[save_answer] Attempting to update document with userId: {user_object_id}")
        print(f"[save_answer] Document to update: {user_questions}")
        
        update_result = await user_questions_collection.update_one(
            {"userId": user_object_id},
            {"$set": {"questions": user_questions["questions"]}}
        )
        print(f"[save_answer] Update result: {update_result.modified_count} document(s) modified.")
        print(f"[save_answer] Matched count: {update_result.matched_count}")
        
        if update_result.matched_count == 0:
            print(f"[save_answer] WARNING: No document found with userId: {user_object_id}")
            # Let's check what documents exist for this user
            all_user_docs = await user_questions_collection.find({"userId": user_object_id}).to_list(length=10)
            print(f"[save_answer] Found {len(all_user_docs)} documents for userId: {user_object_id}")
            for i, doc in enumerate(all_user_docs):
                print(f"[save_answer] Document {i}: {doc}")
        return {"message": "Answer saved successfully"}
    except HTTPException:
        raise
    except Exception as e:
        print(f"[save_answer] Exception: {str(e)}")
        raise HTTPException(status_code=500, detail=f"Error saving answer: {str(e)}")


@aptitude.get("/aptitude/question_answers/{question_id}", tags=["Aptitude - User Answers"])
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


@aptitude.get("/aptitude/user_answers/{user_id}", tags=["Aptitude - User Answers"])
async def get_user_answers(user_id: str = Path(..., description="The user ID to get answers for")):
    """
    Get all answers for a specific user.
    """
    try:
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


@aptitude.delete("/aptitude/reset_user_questions/{user_id}", tags=["Aptitude - User Answers"])
async def reset_user_questions(user_id: str = Path(..., description="The user ID to reset questions for")):
    """
    Reset/delete a user's assigned questions and answers.
    """
    try:
        result = await user_questions_collection.delete_one({"userId": user_id})
        
        if result.deleted_count == 0:
            raise HTTPException(status_code=404, detail="User questions not found")
        
        return {"message": "User questions reset successfully"}
        
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Error resetting user questions: {str(e)}")


@aptitude.post("/aptitude/verify_answers/{user_id}", tags=["Aptitude - Answer Verification"])
async def verify_aptitude_answers(
    user_id: str = Path(..., description="The user ID to verify answers for"),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Verify user's aptitude answers against correct answers and calculate marks.
    Returns the total marks and saves them to the user's profile.
    """
    try:
        # Authorization check - only allow if the authenticated user is verifying their own answers, or is admin
        if str(current_user.get("_id")) != user_id and not current_user.get("is_admin", False):
            raise HTTPException(status_code=403, detail="Not authorized to verify answers for this user.")
        
        print(f"[verify_answers] user_id: {user_id}")
        user_collection = db["users"]
        # Validate that user_id is a valid ObjectId
        from bson import ObjectId
        try:
            ObjectId(user_id)
        except Exception:
            raise HTTPException(status_code=400, detail="Invalid user ID format. Must be a valid ObjectId.")
        
        user = await user_collection.find_one({"_id": ObjectId(user_id)})
        print(f"[verify_answers] user found by ObjectId: {user is not None}")
        if not user:
            print(f"[verify_answers] User not found for _id: {user_id}")
            raise HTTPException(status_code=404, detail="User not found. Please register first.")
        
        user_object_id = str(user["_id"])
        
        # Check if aptitude evaluation has already been completed
        round_1 = user.get("round_1", {})
        aptitude_status_existing = round_1.get("aptitude")
        
        if aptitude_status_existing == "completed":
            print(f"⚠️ Aptitude evaluation already completed for user {user_id}. Skipping evaluation but will send email.")
            
            # Get existing results for email
            aptitude_status = round_1.get("aptitude_status", "unknown")
            user_email = user.get("email")
            user_name = user.get("name", user.get("email", user_id))
            
            # Send email with existing results
            if user_email and user_name:
                # Import email service for aptitude results
                from r1_email_service import email_service
                
                # Send aptitude evaluation results email
                email_sent = email_service.send_aptitude_results_email(
                    user_email=user_email,
                    user_name=user_name,
                    aptitude_status=aptitude_status,
                    user_id=user_id
                )
                
                if email_sent:
                    print(f"✅ Email sent successfully to {user_email} for existing aptitude evaluation results.")
                else:
                    print(f"⚠️ Failed to send email to {user_email} for existing aptitude evaluation results.")
            else:
                print(f"⚠️ User {user_id} does not have an email address. Cannot send aptitude evaluation results.")
            
            return {
                "message": "Aptitude evaluation already completed",
                "user_id": user_object_id,
                "aptitude_status": aptitude_status,
                "note": "Evaluation was already performed previously, email sent with existing results"
            }
        
        # Check if user is active
        if not user.get("is_active", True):
            print(f"[verify_answers] User account is inactive.")
            raise HTTPException(status_code=403, detail="User account is inactive.")
        # Get user's assigned questions and answers
        user_questions = await user_questions_collection.find_one({"userId": user_object_id})
        print(f"[verify_answers] user_questions found: {user_questions is not None}")
        if not user_questions:
            print(f"[verify_answers] User questions not found for userId: {user_object_id}")
            raise HTTPException(status_code=404, detail="User questions not found. Please get questions first.")
        total_questions = len(user_questions["questions"])
        print(f"[verify_answers] total_questions: {total_questions}")
        if total_questions == 0:
            print(f"[verify_answers] No questions found for user.")
            raise HTTPException(status_code=400, detail="No questions found for user")
        correct_answers = 0
        incorrect_answers = 0
        unanswered_questions = 0
        question_results = []
        # Check each question
        for user_question in user_questions["questions"]:
            question_id = user_question["questionId"]
            selected_option = user_question.get("selectedOption")
            print(f"[verify_answers] Checking questionId: {question_id}, selectedOption: {selected_option}")
            try:
                original_question = await collection.find_one({"_id": ObjectId(question_id)})
            except Exception as e:
                print(f"[verify_answers] Exception converting questionId to ObjectId: {question_id}, error: {str(e)}")
                original_question = None
            if not original_question:
                print(f"[verify_answers] Original question not found for _id: {question_id}")
                question_results.append({
                    "questionId": question_id,
                    "status": "question_not_found",
                    "selectedOption": selected_option,
                    "correctAnswer": None,
                    "isCorrect": False,
                    "marks": 0
                })
                continue
            correct_answer = original_question.get("correct_answer", "")
            print(f"[verify_answers] correct_answer: {correct_answer}")
            if selected_option is None or selected_option == "":
                unanswered_questions += 1
                print(f"[verify_answers] Question unanswered.")
                question_results.append({
                    "questionId": question_id,
                    "status": "unanswered",
                    "selectedOption": selected_option,
                    "correctAnswer": correct_answer,
                    "isCorrect": False,
                    "marks": 0
                })
            else:
                is_correct = selected_option.strip().lower() == correct_answer.strip().lower()
                print(f"[verify_answers] is_correct: {is_correct}")
                if is_correct:
                    correct_answers += 1
                    marks = 1
                else:
                    incorrect_answers += 1
                    marks = 0
                question_results.append({
                    "questionId": question_id,
                    "status": "answered",
                    "selectedOption": selected_option,
                    "correctAnswer": correct_answer,
                    "isCorrect": is_correct,
                    "marks": marks
                })
        total_marks = correct_answers
        total_possible_marks = total_questions
        percentage = (total_marks / total_possible_marks) * 100 if total_possible_marks > 0 else 0
        print(f"[verify_answers] correct: {correct_answers}, incorrect: {incorrect_answers}, unanswered: {unanswered_questions}, percentage: {percentage}")
        status = "pass" if percentage >= 65 else "fail"
        user_profile = await user_collection.find_one({"_id": ObjectId(user["_id"])})
        round_1 = user_profile.get("round_1", {})
        await user_collection.update_one(
            {"_id": ObjectId(user["_id"])},
            {"$set": {"round_1.aptitude_status": status, "round_1.aptitude": "completed"}}
        )
        user_profile = await user_collection.find_one({"_id": ObjectId(user["_id"])})
        round_1 = user_profile.get("round_1", {})
        aptitude_status = round_1.get("aptitude_status")
        technical_status = round_1.get("technical_status")
        coding_status = round_1.get("coding_status")
        if aptitude_status == "pass" and technical_status == "pass" and coding_status == "pass":
            round1_status = "pass"
        else:
            round1_status = "fail"
        completed_sections = [round_1.get("aptitude"), round_1.get("technical"), round_1.get("coding")]
        if all(s == "completed" for s in completed_sections):
            round1_progress = "completed"
        else:
            round1_progress = "ongoing"
        await user_collection.update_one(
            {"_id": ObjectId(user["_id"])},
            {"$set": {"round_1.status": round1_progress, "round_1.status_overall": round1_status}}
        )
        print(f"[verify_answers] status: {status}, round_1_status: {round1_status}, round_1_progress: {round1_progress}")
        return {"status": status, "round_1_status": round1_status, "round_1_progress": round1_progress}
    except HTTPException:
        raise
    except Exception as e:
        print(f"[verify_answers] Exception: {str(e)}")
        raise HTTPException(status_code=500, detail=f"Error verifying aptitude answers: {str(e)}")
