import os
import time
import random
from groq import Groq
from dotenv import load_dotenv
from fastapi import HTTPException
from motor.motor_asyncio import AsyncIOMotorClient
from bson.objectid import ObjectId
from typing import List, Dict, Any
import aiohttp
import uuid
import json
import tempfile
import re
import numpy as np
import speech_recognition as sr
import noisereduce as nr
from functools import lru_cache
from pydub import AudioSegment
import aiofiles
 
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
user_hr_questions_collection = db["user_hr_inter_que"]
 
# Supabase setup for audio storage
SUPABASE_URL = os.getenv("SUPABASE_URL")
SUPABASE_ANON_KEY = os.getenv("SUPABASE_ANON_KEY")
AUDIO_BUCKET = "hr-interview-audio-answers"
 
# Constants for AI Interview Evaluator
MODEL_NAME = "llama3-70b-8192"
 
# Groq Client for AI Interview Evaluator
class GroqClient:
    def __init__(self):
        self.client = Groq(api_key=GROQ_API_KEY)
 
    def query(self, prompt, max_tokens=150):
        response = self.client.chat.completions.create(
            messages=[{"role": "user", "content": prompt}],
            model=MODEL_NAME,
            temperature=0.3,
            max_tokens=max_tokens
        )
        content = response.choices[0].message.content
        return content.strip() if content else ""
 
# Evaluator for HR Interview
class HREvaluator:
    def __init__(self):
        self.groq = GroqClient()
 
    @lru_cache(maxsize=100)
    def evaluate(self, question, answer):
        prompt = f"""
Evaluate the HR interview response on the following dimensions (0.0-10.0):
1. Communication Skills
2. Professional Maturity
3. Cultural Fit
4. Problem-Solving Approach
 
Format response as:
Communication: X.X/10
Professional: X.X/10
Cultural: X.X/10
Problem-Solving: X.X/10
Summary: 2-3 sentence evaluation
 
Question: {question}
Response: {answer}
"""
        try:
            response = self.groq.query(prompt)
            return self.parse_response(response)
        except Exception:
            return {
                "Communication": 0.0,
                "Professional": 0.0,
                "Cultural": 0.0,
                "Problem-Solving": 0.0,
                "Summary": "Evaluation failed."
            }
 
    def parse_response(self, text):
        scores = {
            "Communication": 0.0,
            "Professional": 0.0,
            "Cultural": 0.0,
            "Problem-Solving": 0.0,
            "Summary": "No summary available"
        }
       
        for line in text.split('\n'):
            if ':' in line:
                key, value = line.split(':', 1)
                key = key.strip().lower()
                if 'communication' in key:
                    scores["Communication"] = self.extract_score(value)
                elif 'professional' in key:
                    scores["Professional"] = self.extract_score(value)
                elif 'cultural' in key:
                    scores["Cultural"] = self.extract_score(value)
                elif 'problem-solving' in key or 'problem solving' in key:
                    scores["Problem-Solving"] = self.extract_score(value)
                elif 'summary' in key:
                    scores["Summary"] = value.strip()
        return scores
 
    @staticmethod
    def extract_score(text):
        match = re.search(r"(\d+\.?\d*)/10", text)
        return float(match.group(1)) if match else 0.0
 
# Audio Processor for HR Interview
class AudioProcessor:
    def __init__(self):
        self.recognizer = sr.Recognizer()
 
    def convert_to_wav(self, input_path, output_path="converted.wav"):
        try:
            audio = AudioSegment.from_file(input_path)
            audio.export(output_path, format="wav")
            return output_path
        except Exception:
            return None
 
    def convert_audio_bytes_to_wav(self, audio_bytes, output_path="converted.wav"):
        """Convert audio bytes directly to WAV without saving intermediate file"""
        try:
            # Create a temporary file in memory with proper permissions
            with tempfile.NamedTemporaryFile(suffix=".mp3", delete=False) as temp_file:
                temp_file.write(audio_bytes)
                temp_file.flush()
                temp_file_path = temp_file.name
           
            try:
                # Convert to WAV - specify format explicitly
                audio = AudioSegment.from_file(temp_file_path, format="mp3")
                audio.export(output_path, format="wav")
                return output_path
            finally:
                # Clean up the temporary file
                try:
                    os.unlink(temp_file_path)
                except:
                    pass  # Ignore cleanup errors
        except Exception as e:
            print(f"Error converting audio bytes to WAV: {e}")
            return None
 
    def load_and_denoise_audio(self, wav_path):
        try:
            with sr.AudioFile(wav_path) as source:
                audio = self.recognizer.record(source)
                return audio
        except Exception:
            return None
 
    def transcribe_audio(self, audio):
        if audio is None:
            return "[No audio]"
        try:
            # Use getattr to handle potential method availability issues
            recognize_method = getattr(self.recognizer, 'recognize_google', None)
            if recognize_method:
                return recognize_method(audio)
            else:
                return "[Speech recognition not available]"
        except sr.UnknownValueError:
            return "[Could not understand audio]"
        except sr.RequestError:
            return "[Speech service unavailable]"
        except Exception:
            return "[Speech recognition failed]"
 
def evaluate_single_response(question: str, audio_path: str):
    """Evaluate a single HR interview response"""
    try:
        processor = AudioProcessor()
        evaluator = HREvaluator()
       
        # Convert audio to WAV if needed
        wav_path = processor.convert_to_wav(audio_path)
        if not wav_path:
            return {"error": "Failed to process audio file"}
       
        # Load and transcribe audio
        audio = processor.load_and_denoise_audio(wav_path)
        if not audio:
            return {"error": "Failed to load audio"}
       
        transcribed_text = processor.transcribe_audio(audio)
        if not transcribed_text or transcribed_text == "Audio could not be transcribed":
            return {"error": "Failed to transcribe audio"}
       
        # Evaluate the response
        evaluation = evaluator.evaluate(question, transcribed_text)
       
        # Calculate average score
        scores = [
            evaluation["Communication"],
            evaluation["Professional"],
            evaluation["Cultural"],
            evaluation["Problem-Solving"]
        ]
        average_score = sum(scores) / len(scores)
       
        return {
            "score": round(average_score, 2),
            "summary": evaluation["Summary"],
            "detailed_scores": evaluation,
            "transcribed_text": transcribed_text
        }
       
    except Exception as e:
        return {"error": f"Evaluation failed: {str(e)}"}
 
async def upload_audio_to_supabase(audio_file, user_id: str, question_id: str) -> str:
    """Upload audio file to Supabase storage"""
    try:
        # Read the audio file
        audio_content = await audio_file.read()
       
        # Create folder path: user_id/question_id.mp3
        file_path = f"{user_id}/{question_id}.mp3"
       
        # Upload to Supabase
        storage_url = f"{SUPABASE_URL}/storage/v1/object/{AUDIO_BUCKET}/{file_path}"
        headers = {
            "Authorization": f"Bearer {SUPABASE_ANON_KEY}",
            "apikey": SUPABASE_ANON_KEY,
            "Content-Type": "audio/mpeg"
        }
       
        async with aiohttp.ClientSession() as session:
            async with session.put(storage_url, data=audio_content, headers=headers) as resp:
                if resp.status not in [200, 201]:
                    raise Exception(f"Failed to upload audio: {await resp.text()}")
       
        # Return the public URL
        return f"{SUPABASE_URL}/storage/v1/object/public/{AUDIO_BUCKET}/{file_path}"
       
    except Exception as e:
        print(f"Error uploading audio: {e}")
        raise HTTPException(status_code=500, detail=f"Failed to upload audio: {str(e)}")
 
async def evaluate_audio_answer(question: str, audio_url: str) -> dict:
    """Evaluate an audio answer for HR interview"""
    try:
        print(f"Starting HR evaluation for question: {question[:50]}...")
        print(f"Audio URL: {audio_url}")
       
        # Download audio from Supabase
        async with aiohttp.ClientSession() as session:
            async with session.get(audio_url) as resp:
                if resp.status != 200:
                    print(f"Failed to download audio: HTTP {resp.status}")
                    return {
                        "score": 0.0,
                        "summary": f"Failed to download audio: HTTP {resp.status}"
                    }
                audio_content = await resp.read()
                print(f"Downloaded audio content: {len(audio_content)} bytes")
       
        # Process audio in memory without saving to disk
        processor = AudioProcessor()
        evaluator = HREvaluator()
       
        # Convert audio bytes directly to WAV
        wav_path = processor.convert_audio_bytes_to_wav(audio_content)
        if not wav_path:
            return {
                "score": 0.0,
                "summary": "Failed to process audio file"
            }
       
        try:
            # Load and transcribe audio
            audio = processor.load_and_denoise_audio(wav_path)
            if not audio:
                return {
                    "score": 0.0,
                    "summary": "Failed to load audio"
                }
           
            transcribed_text = processor.transcribe_audio(audio)
            if not transcribed_text or transcribed_text in ["[No audio]", "[Could not understand audio]", "[Speech service unavailable]", "[Speech recognition failed]"]:
                return {
                    "score": 0.0,
                    "summary": "Failed to transcribe audio"
                }
           
            # Evaluate the response
            evaluation = evaluator.evaluate(question, transcribed_text)
            print(f"HR evaluation result: {evaluation}")
           
            # Calculate average score
            scores = [
                evaluation["Communication"],
                evaluation["Professional"],
                evaluation["Cultural"],
                evaluation["Problem-Solving"]
            ]
            average_score = sum(scores) / len(scores)
           
            result = {
                "score": round(average_score, 2),
                "summary": evaluation["Summary"]
            }
            print(f"HR evaluation successful: score={result['score']}")
            return result
           
        finally:
            # Clean up WAV file
            if os.path.exists(wav_path):
                os.unlink(wav_path)
               
    except Exception as e:
        print(f"Error evaluating audio answer: {e}")
        return {
            "score": 0.0,
            "summary": f"Evaluation failed: {str(e)}"
        }
 
 