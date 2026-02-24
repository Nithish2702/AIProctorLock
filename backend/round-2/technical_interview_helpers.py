import os
import time
import random
from groq import Groq
from dotenv import load_dotenv
from fastapi import HTTPException
from motor.motor_asyncio import AsyncIOMotorClient
from bson import ObjectId
from typing import List, Dict, Any
import aiohttp
import uuid
import json
import tempfile

load_dotenv()

# Load Groq API key from environment variables
GROQ_API_KEY = os.getenv("GROQ_API_KEY")
if not GROQ_API_KEY:
    raise EnvironmentError("Missing GROQ_API_KEY in environment.")

# Initialize Groq client
client = Groq(api_key=GROQ_API_KEY)

# Database connection
MONGO_URI = os.getenv("MONGO_URI")
client_db = AsyncIOMotorClient(MONGO_URI)
db = client_db["ProctorLockExamNext"]
users_collection = db["users"]
user_tech_inter_que_collection = db["user_tech_inter_que"]

# Supabase setup for audio storage
SUPABASE_URL = os.getenv("SUPABASE_URL")
SUPABASE_ANON_KEY = os.getenv("SUPABASE_ANON_KEY")
AUDIO_BUCKET = "tech-interview-audio-answers"

# List of topics for question generation
TOPICS = [
    "Artificial Intelligence",
    "Generative AI",
    "Machine Learning",
    "Deep Learning",
    "Computer Vision",
    "Natural Language Processing"
]

# Function to generate a technical question using Groq API
def generate_question(topic, experience=""):
    prompt = f"""
    Generate one clear and concise technical interview question that can be answered verbally, focused on {topic}.
    The candidate has experience in: {experience}
    The question should match their experience level and background.
    It should be innovative, moderately challenging, not too long, and designed for spoken response.
    Avoid any markdown formatting, introductory text, or lists. Only output the question.
    """
    try:
        response = client.chat.completions.create(
            messages=[{"role": "user", "content": prompt}],
            model="llama3-70b-8192",
            temperature=0.4,
            max_tokens=150
        )
        content = response.choices[0].message.content
        return content.strip() if content else f"[Fallback] Explain how {topic} is used in real-world applications."
    except Exception as e:
        print(f"⚠️ Error generating question: {e}")
        return f"[Fallback] Explain how {topic} is used in real-world applications."

async def generate_and_save_questions(user_id: str, experience: str = "") -> List[Dict[str, Any]]:
    """Generate questions and save them to the database"""
    questions = []
    
    for i in range(1, 10):  # Generate 9 questions
        topic = random.choice(TOPICS)
        question_text = generate_question(topic, experience)
        print("question_text", question_text)
        question_data = {
            "questionId": str(ObjectId()),  # Generate new ObjectId
            "question": question_text,
            "answerUrl": ""  # Empty initially
        }
        questions.append(question_data)
    
    # Save to database
    await user_tech_inter_que_collection.insert_one({
        "userId": user_id,
        "questions": questions
    })
    
    return questions

async def upload_audio_to_supabase(audio_file, user_id: str, question_id: str) -> str:
    """Upload audio file to Supabase storage"""
    try:
        print(f"Starting audio upload for user_id: {user_id}, question_id: {question_id}")
        
        # Read the audio file
        audio_content = await audio_file.read()
        print(f"Audio file size: {len(audio_content)} bytes")
        
        # Create folder path: user_id/question_id.mp3
        file_path = f"{user_id}/{question_id}.mp3"
        print(f"File path: {file_path}")
        
        # Upload to Supabase using POST method
        storage_url = f"{SUPABASE_URL}/storage/v1/object/{AUDIO_BUCKET}/{file_path}"
        headers = {
            "Authorization": f"Bearer {SUPABASE_ANON_KEY}",
            "apikey": SUPABASE_ANON_KEY,
            "Content-Type": "audio/mpeg"
        }
        
        print(f"Uploading to Supabase URL: {storage_url}")
        
        async with aiohttp.ClientSession() as session:
            async with session.post(storage_url, data=audio_content, headers=headers) as resp:
                print(f"Supabase response status: {resp.status}")
                if resp.status not in [200, 201]:
                    error_text = await resp.text()
                    print(f"Supabase error response: {error_text}")
                    
                    # Check if this is a duplicate error (409 or 400 with duplicate message)
                    if resp.status == 409 or ("409" in error_text and "Duplicate" in error_text):
                        print(f"File already exists (user already answered this question). Status: {resp.status}")
                        # Return the existing file URL
                        public_url = f"{SUPABASE_URL}/storage/v1/object/public/{AUDIO_BUCKET}/{file_path}"
                        print(f"Using existing file URL: {public_url}")
                        return public_url
                    else:
                        raise Exception(f"Failed to upload audio: {error_text}")
                
                response_data = await resp.json()
                print(f"Supabase response: {response_data}")
        
        # Return the public URL
        public_url = f"{SUPABASE_URL}/storage/v1/object/public/{AUDIO_BUCKET}/{file_path}"
        print(f"Generated public URL: {public_url}")
        return public_url
        
    except Exception as e:
        print(f"Error uploading audio: {e}")
        print(f"Error type: {type(e)}")
        import traceback
        print(f"Traceback: {traceback.format_exc()}")
        raise HTTPException(status_code=500, detail=f"Failed to upload audio: {str(e)}")

async def evaluate_audio_answer(question: str, audio_url: str) -> dict:
    """Evaluate a single audio answer using ai_interview_evaluator"""
    try:
        # Import the evaluator functions
        from ai_interview_evaluator import evaluate_single_response
        
        # Download audio file from Supabase URL
        async with aiohttp.ClientSession() as session:
            async with session.get(audio_url) as response:
                if response.status != 200:
                    raise Exception(f"Failed to download audio: {response.status}")
                
                audio_content = await response.read()
        
        # Save audio to temporary file
        with tempfile.NamedTemporaryFile(delete=False, suffix=".mp3") as tmp_file:
            tmp_file.write(audio_content)
            temp_audio_path = tmp_file.name
        
        try:
            # Use the ai_interview_evaluator to evaluate the response
            rating = evaluate_single_response(question, temp_audio_path)
            
            # Extract technical score and summary from the rating
            if rating and "Technical" in rating:
                score = rating["Technical"]
                summary = rating.get("Summary", "No feedback available")
                # Ensure score is within 0-10 range
                return {
                    "score": max(0.0, min(10.0, score)),
                    "summary": summary
                }
            else:
                return {
                    "score": 0.0,
                    "summary": "Evaluation failed"
                }
                
        finally:
            # Clean up temporary file
            if os.path.exists(temp_audio_path):
                os.unlink(temp_audio_path)
            
    except Exception as e:
        print(f"Error evaluating audio answer: {e}")
        return {
            "score": 0.0,
            "summary": "Evaluation failed due to error"
        } 