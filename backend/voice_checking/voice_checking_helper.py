import os
import base64
import json
import requests
from typing import Dict, Any, Optional
from pydantic import BaseModel
import logging

# Configure logging
logging.basicConfig(level=logging.INFO)
logger = logging.getLogger(__name__)

class VoiceCheckRequest(BaseModel):
    """Request model for voice checking"""
    user_id: str

class VoiceCheckResponse(BaseModel):
    """Response model for voice checking"""
    similarity_score: float  # 0.0 to 1.0
    transcribed_text: str
    reference_text: str
    accuracy_percentage: float
    is_acceptable: bool
    details: Dict[str, Any]

class VoiceCheckingService:
    def __init__(self):
        self.groq_api_key = os.getenv("GROQ_API_KEY")
        self.groq_base_url = "https://api.groq.com/openai/v1"
        
        # Static reference text for all users
        self.default_reference_text = "Good morning, I am excited to participate in this technical interview. I will demonstrate my skills and knowledge through clear communication."
        
        if not self.groq_api_key:
            logger.error("GROQ_API_KEY not found in environment variables")
            raise ValueError("GROQ_API_KEY is required")
    
    def transcribe_audio_file(self, audio_file) -> str:
        """Transcribe audio file using Groq's Whisper model"""
        try:
            # Prepare the request for Groq
            headers = {
                "Authorization": f"Bearer {self.groq_api_key}"
                # Don't set Content-Type - requests will set it automatically for multipart/form-data
            }
            
            # Use Groq's Whisper API
            url = f"{self.groq_base_url}/audio/transcriptions"
            
            # Create temporary file for the uploaded audio
            import tempfile
            with tempfile.NamedTemporaryFile(suffix=".mp3", delete=False) as temp_file:
                # Read the uploaded file content
                audio_content = audio_file.file.read()
                temp_file.write(audio_content)
                temp_file_path = temp_file.name
            
            try:
                # Reset file pointer for reading
                audio_file.file.seek(0)
                
                files = {
                    "file": (audio_file.filename or "audio.mp3", audio_file.file, audio_file.content_type or "audio/mpeg"),
                    "model": (None, "whisper-large-v3"),
                    "response_format": (None, "json")
                }
                
                response = requests.post(url, headers=headers, files=files)
                
                if response.status_code == 200:
                    result = response.json()
                    transcribed_text = result.get("text", "").strip()
                    logger.info(f"Transcription successful: {transcribed_text[:50]}...")
                    return transcribed_text
                else:
                    logger.error(f"Groq API error: {response.status_code} - {response.text}")
                    raise Exception(f"Transcription failed: {response.text}")
            
            finally:
                # Clean up temporary file
                if os.path.exists(temp_file_path):
                    os.unlink(temp_file_path)
                    
        except Exception as e:
            logger.error(f"Error in transcription: {str(e)}")
            raise
    
    def transcribe_audio(self, audio_base64: str) -> str:
        """Transcribe base64 audio using Groq's Whisper model (for backward compatibility)"""
        try:
            # Decode base64 audio
            audio_bytes = base64.b64decode(audio_base64)
            
            # Prepare the request for Groq
            headers = {
                "Authorization": f"Bearer {self.groq_api_key}"
                # Don't set Content-Type - requests will set it automatically for multipart/form-data
            }
            
            # Use Groq's Whisper API
            url = f"{self.groq_base_url}/audio/transcriptions"
            
            # Since we have base64 data, we need to send it as multipart/form-data
            import tempfile
            with tempfile.NamedTemporaryFile(suffix=".wav", delete=False) as temp_file:
                temp_file.write(audio_bytes)
                temp_file_path = temp_file.name
            
            try:
                with open(temp_file_path, "rb") as audio_file:
                    files = {
                        "file": ("audio.wav", audio_file, "audio/wav"),
                        "model": (None, "whisper-large-v3"),
                        "response_format": (None, "json")
                    }
                    
                    response = requests.post(url, headers=headers, files=files)
                    
                    if response.status_code == 200:
                        result = response.json()
                        transcribed_text = result.get("text", "").strip()
                        logger.info(f"Transcription successful: {transcribed_text[:50]}...")
                        return transcribed_text
                    else:
                        logger.error(f"Groq API error: {response.status_code} - {response.text}")
                        raise Exception(f"Transcription failed: {response.text}")
            
            finally:
                # Clean up temporary file
                if os.path.exists(temp_file_path):
                    os.unlink(temp_file_path)
                    
        except Exception as e:
            logger.error(f"Error in transcription: {str(e)}")
            raise
    
    def calculate_similarity(self, transcribed_text: str, reference_text: str) -> Dict[str, Any]:
        """Calculate similarity between transcribed and reference text using Groq"""
        try:
            headers = {
                "Authorization": f"Bearer {self.groq_api_key}",
                "Content-Type": "application/json"
            }
            
            # Create a prompt for text comparison
            prompt = f"""
            Compare the following two texts and provide a detailed analysis:
            
            Reference Text: "{reference_text}"
            Transcribed Text: "{transcribed_text}"
            
            Please provide a JSON response with the following structure:
            {{
                "similarity_score": <float between 0.0 and 1.0>,
                "accuracy_percentage": <float between 0.0 and 100.0>,
                "word_accuracy": <float between 0.0 and 100.0>,
                "missing_words": [<list of words from reference not in transcription>],
                "extra_words": [<list of words in transcription not in reference>],
                "analysis": "<detailed analysis of the comparison>",
                "is_acceptable": <boolean based on similarity_score > 0.7>
            }}
            
            Focus on:
            1. Word-for-word accuracy
            2. Semantic similarity
            3. Pronunciation accuracy (based on word matching)
            4. Overall comprehension
            """
            
            payload = {
                "model": "llama3-8b-8192",
                "messages": [
                    {
                        "role": "user",
                        "content": prompt
                    }
                ],
                "temperature": 0.1,
                "max_tokens": 1000
            }
            
            response = requests.post(
                f"{self.groq_base_url}/chat/completions",
                headers=headers,
                json=payload
            )
            
            if response.status_code == 200:
                result = response.json()
                content = result["choices"][0]["message"]["content"]
                
                # Try to parse JSON from the response
                try:
                    # Extract JSON from the response (in case there's extra text)
                    import re
                    json_match = re.search(r'\{.*\}', content, re.DOTALL)
                    if json_match:
                        analysis = json.loads(json_match.group())
                    else:
                        # Fallback: create basic analysis
                        analysis = self._create_basic_analysis(transcribed_text, reference_text)
                    
                    return analysis
                    
                except json.JSONDecodeError:
                    logger.warning("Failed to parse JSON from Groq response, using basic analysis")
                    return self._create_basic_analysis(transcribed_text, reference_text)
            else:
                logger.error(f"Groq API error: {response.status_code} - {response.text}")
                return self._create_basic_analysis(transcribed_text, reference_text)
                
        except Exception as e:
            logger.error(f"Error in similarity calculation: {str(e)}")
            return self._create_basic_analysis(transcribed_text, reference_text)
    
    def _create_basic_analysis(self, transcribed_text: str, reference_text: str) -> Dict[str, Any]:
        """Create a basic similarity analysis when Groq fails"""
        # Simple word-based comparison
        ref_words = set(reference_text.lower().split())
        trans_words = set(transcribed_text.lower().split())
        
        if not ref_words:
            return {
                "similarity_score": 0.0,
                "accuracy_percentage": 0.0,
                "word_accuracy": 0.0,
                "missing_words": [],
                "extra_words": [],
                "analysis": "Reference text is empty",
                "is_acceptable": False
            }
        
        common_words = ref_words.intersection(trans_words)
        missing_words = list(ref_words - trans_words)
        extra_words = list(trans_words - ref_words)
        
        word_accuracy = len(common_words) / len(ref_words) * 100
        similarity_score = len(common_words) / len(ref_words)
        
        return {
            "similarity_score": round(similarity_score, 3),
            "accuracy_percentage": round(word_accuracy, 2),
            "word_accuracy": round(word_accuracy, 2),
            "missing_words": missing_words,
            "extra_words": extra_words,
            "analysis": f"Basic word comparison: {len(common_words)}/{len(ref_words)} words matched",
            "is_acceptable": similarity_score > 0.7
        }
    
    def check_voice(self, request: VoiceCheckRequest) -> VoiceCheckResponse:
        """Main method to check voice against reference text (for backward compatibility)"""
        try:
            logger.info(f"Starting voice check for user {request.user_id}")
            
            # Use default reference text
            reference_text = self.default_reference_text
            logger.info(f"Using reference text: {reference_text[:50]}...")
            
            # Step 1: Transcribe the audio
            transcribed_text = self.transcribe_audio(request.audio_data)
            
            # Step 2: Calculate similarity
            similarity_analysis = self.calculate_similarity(transcribed_text, reference_text)
            
            # Step 3: Create response
            response = VoiceCheckResponse(
                similarity_score=similarity_analysis["similarity_score"],
                transcribed_text=transcribed_text,
                reference_text=reference_text,
                accuracy_percentage=similarity_analysis["accuracy_percentage"],
                is_acceptable=similarity_analysis["is_acceptable"],
                details=similarity_analysis
            )
            
            logger.info(f"Voice check completed for user {request.user_id}. "
                       f"Similarity: {response.similarity_score}, "
                       f"Acceptable: {response.is_acceptable}")
            
            return response
            
        except Exception as e:
            logger.error(f"Error in voice check: {str(e)}")
            raise
    
    def check_voice_file(self, audio_file, user_id: str) -> VoiceCheckResponse:
        """Main method to check voice from uploaded file against reference text"""
        try:
            logger.info(f"Starting voice check for user {user_id}")
            
            # Use default reference text
            reference_text = self.default_reference_text
            logger.info(f"Using reference text: {reference_text[:50]}...")
            
            # Step 1: Transcribe the audio file
            transcribed_text = self.transcribe_audio_file(audio_file)
            
            # Step 2: Calculate similarity
            similarity_analysis = self.calculate_similarity(transcribed_text, reference_text)
            
            # Step 3: Create response
            response = VoiceCheckResponse(
                similarity_score=similarity_analysis["similarity_score"],
                transcribed_text=transcribed_text,
                reference_text=reference_text,
                accuracy_percentage=similarity_analysis["accuracy_percentage"],
                is_acceptable=similarity_analysis["is_acceptable"],
                details=similarity_analysis
            )
            
            logger.info(f"Voice check completed for user {user_id}. "
                       f"Similarity: {response.similarity_score}, "
                       f"Acceptable: {response.is_acceptable}")
            
            return response
            
        except Exception as e:
            logger.error(f"Error in voice check: {str(e)}")
            raise

# Global instance
voice_checking_service = VoiceCheckingService() 