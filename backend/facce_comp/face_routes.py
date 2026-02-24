from fastapi import FastAPI, File, UploadFile, HTTPException, Form
from motor.motor_asyncio import AsyncIOMotorClient
from bson import ObjectId
from deepface import DeepFace
import cv2
import numpy as np
from PIL import Image
import io
import requests
import tempfile
import os
from typing import Optional
import logging
from dotenv import load_dotenv

from fastapi import APIRouter
# Configure logging
logging.basicConfig(level=logging.INFO)
logger = logging.getLogger(__name__)

# Load environment variables from .env
load_dotenv()

face_router = APIRouter(prefix="/face", tags=["Face Comparison"])

# MongoDB configuration (from .env)
MONGODB_URL = os.getenv("MONGO_URI")
DATABASE_NAME = "ProctorLockExamNext"
COLLECTION_NAME = "users"

# Global variables for database
mongo_client = None
database = None
collection = None

@face_router.on_event("startup")
async def startup_db_client():
    """Initialize MongoDB connection on startup"""
    global mongo_client, database, collection
    try:
        mongo_client = AsyncIOMotorClient(MONGODB_URL)
        database = mongo_client[DATABASE_NAME]
        collection = database[COLLECTION_NAME]
        logger.info("Connected to MongoDB successfully")
    except Exception as e:
        logger.error(f"Failed to connect to MongoDB: {e}")
        raise

@face_router.on_event("shutdown")
async def shutdown_db_client():
    """Close MongoDB connection on shutdown"""
    global mongo_client
    if mongo_client:
        mongo_client.close()
        logger.info("Disconnected from MongoDB")

def download_image_from_url(image_url: str) -> np.ndarray:
    """Download and process image from URL"""
    try:
        # Download image from URL
        response = requests.get(image_url, timeout=30)
        response.raise_for_status()
        
        # Convert to PIL Image
        pil_image = Image.open(io.BytesIO(response.content))
        
        # Convert to RGB if not already
        if pil_image.mode != 'RGB':
            pil_image = pil_image.convert('RGB')
        
        # Convert to numpy array
        image_array = np.array(pil_image)
        
        return image_array
    except requests.exceptions.RequestException as e:
        logger.error(f"Error downloading image from URL: {e}")
        raise HTTPException(status_code=400, detail="Failed to download image from URL")
    except Exception as e:
        logger.error(f"Error processing downloaded image: {e}")
        raise HTTPException(status_code=400, detail="Invalid image format from URL")

def process_uploaded_image(image_file: UploadFile) -> np.ndarray:
    """Process uploaded image file"""
    try:
        # Read image file
        image_bytes = image_file.file.read()
        
        # Convert to PIL Image
        pil_image = Image.open(io.BytesIO(image_bytes))
        
        # Convert to RGB if not already
        if pil_image.mode != 'RGB':
            pil_image = pil_image.convert('RGB')
        
        # Convert to numpy array
        image_array = np.array(pil_image)
        
        return image_array
    except Exception as e:
        logger.error(f"Error processing uploaded image: {e}")
        raise HTTPException(status_code=400, detail="Invalid image file format")

def save_temp_image(image_array: np.ndarray) -> str:
    """Save numpy array as temporary image file"""
    try:
        temp_file = tempfile.NamedTemporaryFile(delete=False, suffix='.jpg')
        pil_image = Image.fromarray(image_array.astype(np.uint8))
        pil_image.save(temp_file.name, 'JPEG')
        temp_file.close()
        return temp_file.name
    except Exception as e:
        logger.error(f"Error saving temporary image: {e}")
        raise HTTPException(status_code=500, detail="Error processing image")

def compare_faces_deepface(img1_path: str, img2_path: str, model_name: str = 'VGG-Face', similarity_threshold: float = 70.0) -> dict:
    """Compare faces using DeepFace with custom similarity threshold"""
    try:
        # Verify faces exist and compare
        result = DeepFace.verify(
            img1_path=img1_path,
            img2_path=img2_path,
            model_name=model_name,
            detector_backend='opencv',
            enforce_detection=True
        )
        
        # Calculate similarity percentage (DeepFace returns distance, lower = more similar)
        distance = result["distance"]
        threshold = result["threshold"]
        
        # Convert distance to similarity percentage (0-100%)
        # The calculation varies by model, but generally: similarity = (1 - distance) * 100
        if model_name in ['VGG-Face', 'Facenet', 'ArcFace']:
            # For these models, distance is typically 0-1, where 0 = identical
            similarity_percentage = max(0, (1 - distance) * 100)
        else:
            # For other models, use threshold-based calculation
            if distance <= threshold:
                similarity_percentage = ((threshold - distance) / threshold) * 100
            else:
                similarity_percentage = max(0, (1 - (distance / threshold)) * 50)
        
        # Apply custom threshold - only match if similarity > 80%
        is_match = similarity_percentage >= similarity_threshold
        
        return {
            "is_match": bool(is_match),
            "similarity_percentage": round(float(similarity_percentage), 2),
            "distance": round(float(distance), 4),
            "threshold": round(float(threshold), 4),
            "custom_threshold": similarity_threshold,
            "model_used": model_name,
            "deepface_verified": bool(result["verified"])  # Original DeepFace result
        }
    except ValueError as e:
        if "Face could not be detected" in str(e):
            raise HTTPException(status_code=400, detail="No face detected in one or both images")
        else:
            logger.error(f"DeepFace verification error: {e}")
            raise HTTPException(status_code=400, detail=f"Face verification failed: {str(e)}")
    except Exception as e:
        logger.error(f"DeepFace comparison error: {e}")
        raise HTTPException(status_code=500, detail="Face comparison failed")

@face_router.post("/compare-faces")
async def compare_faces_route(
    user_id: str = Form(...),
    uploaded_image: UploadFile = File(...),
    model: str = Form("VGG-Face"),
    detector: str = Form("opencv"),
    similarity_threshold: float = Form(70.0)
):
    """
    Compare uploaded image with user's photo from MongoDB using DeepFace
    
    Args:
        user_id: ObjectId of the user in MongoDB (as string)
        uploaded_image: Image file to compare
        model: Face recognition model (VGG-Face, Facenet, OpenFace, DeepFace, DeepID, ArcFace, Dlib)
        detector: Face detector backend (opencv, ssd, dlib, mtcnn, retinaface)
        similarity_threshold: Minimum similarity percentage for match (default: 80.0)
    
    Returns:
        Comparison result with match status and similarity percentage
    """
    temp_files = []
    
    try:
        # Validate similarity threshold
        if not 0.0 <= similarity_threshold <= 100.0:
            similarity_threshold = 70.0
        
        # Validate model and detector choices
        valid_models = ['VGG-Face', 'Facenet', 'OpenFace', 'DeepFace', 'DeepID', 'ArcFace', 'Dlib']
        valid_detectors = ['opencv', 'ssd', 'dlib', 'mtcnn', 'retinaface']
        
        if model not in valid_models:
            model = 'VGG-Face'
        if detector not in valid_detectors:
            detector = 'opencv'
        
        # Validate uploaded file
        if not uploaded_image.content_type.startswith('image/'):
            raise HTTPException(status_code=400, detail="Uploaded file must be an image")
        
        # Convert string ID to ObjectId
        try:
            object_id = ObjectId(user_id)
        except Exception:
            raise HTTPException(status_code=400, detail="Invalid user ID format")
        
        # Get user from MongoDB
        user_doc = await collection.find_one({"_id": object_id})
        if not user_doc:
            raise HTTPException(status_code=404, detail="User not found")
        
        # Get user's photo URL from database
        if "photo_url" not in user_doc or not user_doc["photo_url"]:
            raise HTTPException(status_code=404, detail="User photo URL not found in database")
        
        user_photo_url = user_doc["photo_url"]
        user_name = user_doc.get("name", "Unknown")
        
        # Process both images
        logger.info(f"Processing images for user: {user_name} (ID: {user_id})")
        
        # Download and save database image as temporary file
        db_image = download_image_from_url(user_photo_url)
        db_temp_path = save_temp_image(db_image)
        temp_files.append(db_temp_path)
        
        # Process and save uploaded image as temporary file
        uploaded_image_array = process_uploaded_image(uploaded_image)
        uploaded_temp_path = save_temp_image(uploaded_image_array)
        temp_files.append(uploaded_temp_path)
        
        # Compare faces using DeepFace with custom threshold
        logger.info(f"Comparing faces using DeepFace with {similarity_threshold}% threshold...")
        comparison_result = compare_faces_deepface(
            db_temp_path, 
            uploaded_temp_path, 
            model_name=model,
            similarity_threshold=similarity_threshold
        )
        
        # Enhanced message based on similarity percentage
        if comparison_result["is_match"]:
            message = f"Same person detected - {comparison_result['similarity_percentage']}% similarity"
        else:
            message = f"Different person detected - {comparison_result['similarity_percentage']}% similarity (below {similarity_threshold}% threshold)"
        
        # Prepare response
        response = {
            "user_id": user_id,
            "user_name": user_name,
            "user_email": user_doc.get("email", ""),
            "comparison_result": comparison_result,
            "settings": {
                "model": model,
                "detector": detector,
                "similarity_threshold": similarity_threshold
            },
            "message": message
        }
        
        logger.info(f"Comparison completed for user {user_name}: {comparison_result['is_match']} ({comparison_result['similarity_percentage']}%)")
        return response
        
    except HTTPException:
        raise
    except Exception as e:
        logger.error(f"Unexpected error in face comparison: {e}")
        raise HTTPException(status_code=500, detail="Internal server error during face comparison")
    finally:
        # Clean up temporary files
        for temp_file in temp_files:
            try:
                if os.path.exists(temp_file):
                    os.unlink(temp_file)
            except Exception as e:
                logger.warning(f"Failed to delete temporary file {temp_file}: {e}")