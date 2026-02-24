from fastapi import APIRouter, FastAPI, UploadFile, File, Form, HTTPException, Query
from fastapi.responses import JSONResponse, HTMLResponse
import hashlib
import pymongo
from pymongo import MongoClient
from supabase import create_client, Client
import os
from datetime import datetime, timedelta
from typing import Optional
import uuid
import secrets
import random
from dotenv import load_dotenv
import motor.motor_asyncio
import smtplib
from email.mime.text import MIMEText
from email.mime.multipart import MIMEMultipart
import ssl
import base64
from bson import ObjectId


register = APIRouter()

load_dotenv()

MONGO_URI = os.getenv("MONGO_URI")

client = motor.motor_asyncio.AsyncIOMotorClient(MONGO_URI)
db = client["ProctorLockExamNext"]
collection = db["users"]
pending_collection = db["pending_verifications"]  # For temporary email verifications
exam_slots_collection = db["exam_slots"]  # For managing exam slots (Round 1)
exam_rounds_collection = db["exam_rounds"]  # For managing exam slots (Round 2)

# Supabase connection
SUPABASE_URL = os.getenv("SUPABASE_URL")
SUPABASE_KEY = os.getenv("SUPABASE_ANON_KEY")
RESUME_BUCKET_NAME = "resumes"
PHOTO_BUCKET_NAME = "photos"

# Email configuration
EMAIL_USER = os.getenv("EMAIL_USER")
EMAIL_PASS = os.getenv("EMAIL_PASS")
EMAIL_HOST = os.getenv("EMAIL_HOST", "smtp.gmail.com")
EMAIL_PORT = int(os.getenv("EMAIL_PORT", "587"))

# Validate environment variables
if not SUPABASE_URL or not SUPABASE_KEY:
    raise ValueError("SUPABASE_URL and SUPABASE_KEY environment variables are required")

if not EMAIL_USER or not EMAIL_PASS:
    print("Warning: EMAIL_USER and EMAIL_PASS not configured. Email verification will be disabled.")

supabase: Client = create_client(SUPABASE_URL, SUPABASE_KEY)

def ensure_bucket_exists(bucket_name: str):
    """Ensure bucket exists and is public"""
    try:
        # Try to list files in the bucket to check if it exists
        supabase.storage.from_(bucket_name).list()
        print(f"Bucket {bucket_name} exists")
    except Exception as e:
        print(f"Bucket {bucket_name} does not exist or is not accessible: {e}")
        # Note: Creating buckets via the client might require admin privileges
        # You may need to create buckets manually in the Supabase dashboard
        raise Exception(f"Bucket {bucket_name} does not exist. Please create it in the Supabase dashboard with public access.")

def hash_password(password: str) -> str:
    """Hash password using SHA-256"""
    return hashlib.sha256(password.encode()).hexdigest()

def generate_verification_code() -> str:
    """Generate a 6-digit verification code"""
    return str(random.randint(100000, 999999))

async def send_verification_email(email: str, verification_code: str):
    """Send verification email with code"""
    if not EMAIL_USER or not EMAIL_PASS:
        print("Email configuration not found. Skipping email send.")
        return False
    
    try:
        # Create message
        msg = MIMEMultipart()
        msg['From'] = EMAIL_USER
        msg['To'] = email
        msg['Subject'] = "Email Verification Code - Exam Registration"
        
        # HTML body with verification code
        html_body = f"""
        <div style="font-family: 'Poppins', Arial, sans-serif; 
        background: #f4f6fb; 
        padding: 32px;"> 
          <div style="max-width: 480px;
           margin: auto; background: #fff;
            border-radius: 12px; 
            box-shadow: 0 2px 12px rgba(0,0,0,0.07);
             padding: 32px;">

            <h2 style="color: #222;
             font-weight: 600;
              margin-bottom: 12px;">Email Verification Required</h2>
            <p style="color: #444; 
            font-size: 16px;">Hello,</p>
            <p style="color: #444;
             font-size: 16px;">
              To continue with your exam registration, please use the verification code below:
            </p>
            <div style="background: #f8f9fa; 
             border: 2px dashed #4BB543; 
             border-radius: 8px; 
             padding: 20px; 
             margin: 24px 0; 
             text-align: center;">
              <h1 style="color: #4BB543; 
               font-size: 32px; 
               margin: 0; 
               font-weight: 600;
               letter-spacing: 4px;">{verification_code}</h1>
              <p style="color: #666; 
               font-size: 14px; 
               margin: 8px 0 0 0;">This code expires in 10 minutes</p>
            </div>
            <p style="color: #888; font-size: 14px;">
              If you did not request this verification, you can safely ignore this email.
            </p>
            <p style="color: #888; font-size: 14px; margin-top: 32px;">
              Regards,<br>
              Exam Registration Team
            </p>
          </div>
        </div>
        """
        
        msg.attach(MIMEText(html_body, 'html'))
        
        # Send email
        context = ssl.create_default_context()
        with smtplib.SMTP(EMAIL_HOST, EMAIL_PORT) as server:
            server.starttls(context=context)
            server.login(EMAIL_USER, EMAIL_PASS)
            server.send_message(msg)
            
        print(f"Verification email sent to {email}")
        return True
        
    except Exception as e:
        print(f"Error sending verification email: {str(e)}")
        return False

# ============================================================================
# EMAIL VERIFICATION ROUTES
# ============================================================================
@register.post("/send-verification", tags=["Registration - Email Verification"])
async def send_email_verification(email: str = Form(...)):
    """
    Step 1: Send email verification code
    
    **Example Request:**
    ```
    POST /send-verification
    Content-Type: application/x-www-form-urlencoded
    
    email=user@example.com
    ```
    
    **Example Response:**
    ```json
    {
        "message": "Verification code sent to your email",
        "success": true,
        "email": "user@example.com"
    }
    ```
    """
    try:
        # Check if email already exists in registered users
        existing_user = await collection.find_one({"email": email})
        if existing_user:
            raise HTTPException(status_code=400, detail="Email already registered")
        
        # Generate verification code
        verification_code = generate_verification_code()
        
        # Store verification code temporarily (expires in 10 minutes)
        expiry_time = datetime.utcnow() + timedelta(minutes=10)
        
        # Remove any existing pending verification for this email
        await pending_collection.delete_many({"email": email})
        
        # Store new verification
        await pending_collection.insert_one({
            "email": email,
            "verification_code": verification_code,
            "expires_at": expiry_time,
            "created_at": datetime.utcnow()
        })
        
        # Send verification email
        email_sent = await send_verification_email(email, verification_code)
        
        if email_sent:
            return JSONResponse(
                status_code=200,
                content={
                    "message": "Verification code sent to your email",
                    "success": True,
                    "email": email
                }
            )
        else:
            raise HTTPException(status_code=500, detail="Failed to send verification email")
            
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Failed to send verification: {str(e)}")

@register.post("/verify-email-code", tags=["Registration - Email Verification"])
async def verify_email_code(
    email: str = Form(...),
    verification_code: str = Form(...)
):
    """
    Step 2: Verify email with code
    
    **Example Request:**
    ```
    POST /verify-email-code
    Content-Type: application/x-www-form-urlencoded
    
    email=user@example.com&verification_code=123456
    ```
    
    **Example Response:**
    ```json
    {
        "message": "Email verified successfully",
        "success": true,
        "email": "user@example.com"
    }
    ```
    """
    try:
        # Find pending verification
        pending_verification = await pending_collection.find_one({
            "email": email,
            "verification_code": verification_code
        })
        
        if not pending_verification:
            raise HTTPException(status_code=400, detail="Invalid verification code")
        
        # Check if code has expired
        if datetime.utcnow() > pending_verification["expires_at"]:
            # Remove expired verification
            await pending_collection.delete_one({"_id": pending_verification["_id"]})
            raise HTTPException(status_code=400, detail="Verification code expired. Please request a new one.")
        
        # Mark as verified by updating the document
        await pending_collection.update_one(
            {"_id": pending_verification["_id"]},
            {"$set": {"is_verified": True}}
        )
        
        return JSONResponse(
            status_code=200,
            content={
                "message": "Email verified successfully",
                "success": True,
                "email": email
            }
        )
        
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Verification failed: {str(e)}")

# ============================================================================
# USER REGISTRATION ROUTES
# ============================================================================
@register.post("/register", tags=["Registration - User Registration"])
async def register_user(
    name: str = Form(...),
    email: str = Form(...),
    password: str = Form(...),
    phone: str = Form(...),
    experience: str = Form(...),
    programmingLanguage: str = Form(...),
    education: str = Form(...),
    dob: str = Form(...),
    exam_date: str = Form(...),
    exam_time: str = Form(...),
    resume: UploadFile = File(None),
    capturedPhoto: str = Form(...)
):
    """
    Step 3: Complete registration (only after email verification)
    
    **Example Request:**
    ```
    POST /register
    Content-Type: multipart/form-data
    
    name=John Doe
    email=john@example.com
    password=password123
    phone=1234567890
    experience=Fresh Graduate
    programmingLanguage=Java
    education=Bachelor's Degree
    dob=2000-01-01
    exam_date=2025-07-20
    exam_time=09:00:00
    resume=@file.pdf
    capturedPhoto=data:image/jpeg;base64,/9j/4AAQSkZJRgABAQAAAQ...
    ```
    
    **Example Response:**
    ```json
    {
        "message": "User registered successfully",
        "user_id": "507f1f77bcf86cd799439011",
        "email": "john@example.com",
        "exam_slot": "2025-07-20 09:00:00"
    }
    ```
    """
    try:
        # Check if email is verified
        pending_verification = await pending_collection.find_one({
            "email": email,
            "is_verified": True
        })
        
        if not pending_verification:
            raise HTTPException(
                status_code=400, 
                detail="Email not verified. Please verify your email first before completing registration."
            )
        
        # Check if verification is still valid (within 30 minutes of verification)
        verification_time = pending_verification.get("updated_at", pending_verification["created_at"])
        if datetime.utcnow() > verification_time + timedelta(minutes=30):
            raise HTTPException(
                status_code=400, 
                detail="Email verification expired. Please verify your email again."
            )
        
        # Check if user already exists (double-check)
        existing_user = await collection.find_one({"email": email})
        if existing_user:
            raise HTTPException(status_code=400, detail="User with this email already exists")
        
        # Debug: Log received data
        print(f"Registration attempt for verified email: {email}")
        print(f"Received data: name={name}, phone={phone}, experience={experience}, programmingLanguage={programmingLanguage}, education={education}, dob={dob}, exam_date={exam_date}, exam_time={exam_time}")
        
        # Ensure buckets exist
        ensure_bucket_exists(PHOTO_BUCKET_NAME)
        
        # Handle resume upload (optional)
        resume_url = None
        resume_filename = None
        
        if resume:
            ensure_bucket_exists(RESUME_BUCKET_NAME)
            
            # Generate unique filename for resume
            file_extension = ''
            if resume.filename and '.' in resume.filename:
                file_extension = resume.filename.split('.')[-1]
            unique_filename = f"{uuid.uuid4()}.{file_extension}" if file_extension else str(uuid.uuid4())
            
            # Upload resume to Supabase
            resume_content = await resume.read()
            
            try:
                print(f"Uploading resume to bucket: {RESUME_BUCKET_NAME}")
                print(f"Filename: {unique_filename}")
                print(f"File size: {len(resume_content)} bytes")
                
                # Upload with proper content type
                upload_response = supabase.storage.from_(RESUME_BUCKET_NAME).upload(
                    unique_filename, 
                    resume_content,
                    {
                        "content-type": "application/pdf",
                        "cache-control": "3600"
                    }
                )
                print(f"Upload response: {upload_response}")
            except Exception as upload_error:
                print(f"Upload error: {str(upload_error)}")
                raise HTTPException(status_code=500, detail=f"Failed to upload resume: {str(upload_error)}")
            
            # Get public URL for the uploaded file (store the path, not the full URL)
            resume_url = supabase.storage.from_(RESUME_BUCKET_NAME).get_public_url(unique_filename)
            print(f"Generated resume URL: {resume_url}")
            
            # Store the filename for later use (like in the Node.js version)
            resume_filename = unique_filename
        
        # Process captured photo (base64)
        if not capturedPhoto:
            raise HTTPException(status_code=400, detail="Photo capture is required")
        
        try:
            # Remove the data URL prefix if present
            base64_data = capturedPhoto
            if capturedPhoto.startswith('data:image'):
                base64_data = capturedPhoto.split(',')[1]
            
            # Convert base64 to bytes
            photo_content = base64.b64decode(base64_data)
            
            # Generate unique filename for photo
            unique_photo_filename = f"{uuid.uuid4()}.jpg"
            
            print(f"Uploading photo to bucket: {PHOTO_BUCKET_NAME}")
            print(f"Photo filename: {unique_photo_filename}")
            print(f"Photo size: {len(photo_content)} bytes")
            
            photo_upload_response = supabase.storage.from_(PHOTO_BUCKET_NAME).upload(
                unique_photo_filename, 
                photo_content,
                {
                    "content-type": "image/jpeg",
                    "cache-control": "3600"
                }
            )
            print(f"Photo upload response: {photo_upload_response}")
        except Exception as photo_upload_error:
            print(f"Photo upload error: {str(photo_upload_error)}")
            raise HTTPException(status_code=500, detail=f"Failed to upload photo: {str(photo_upload_error)}")
        
        # Get public URL for the uploaded photo (store the path, not the full URL)
        photo_url = supabase.storage.from_(PHOTO_BUCKET_NAME).get_public_url(unique_photo_filename)
        print(f"Generated photo URL: {photo_url}")
        
        # Store the filename for later use (like in the Node.js version)
        photo_filename = unique_photo_filename
        
        # Hash the password
        hashed_password = hash_password(password)
        
        # Find the selected slot details from exam-slots collection
        slot_datetime = f"{exam_date} {exam_time}"
        slot_details = None
        
        # Search for the slot in all rounds (check both Round 1 and Round 2 collections)
        slot_details = None
        
        # Search in Round 1 collection (exam_slots)
        rounds = await exam_slots_collection.find().to_list(length=None)
        for round_data in rounds:
            for slot in round_data.get("exam_slots", []):
                if slot["date"] == exam_date and slot["time"] == exam_time:
                    slot_details = {
                        "slotId": slot["slot_id"],
                        "date": slot["date"],
                        "time": slot["time"]
                    }
                    break
            if slot_details:
                break
        
        # If not found in Round 1, search in Round 2 collection (exam_rounds)
        if not slot_details:
            rounds = await exam_rounds_collection.find().to_list(length=None)
            for round_data in rounds:
                for slot in round_data.get("exam_slots", []):
                    if slot["date"] == exam_date and slot["time"] == exam_time:
                        slot_details = {
                            "slotId": slot["slot_id"],
                            "date": slot["date"],
                            "time": slot["time"]
                        }
                        break
                if slot_details:
                    break
        
        # Prepare user data for MongoDB
        user_data = {
            "name": name,
            "email": email,
            "password": hashed_password,
            "phone": phone,
            "experience": experience,
            "programmingLanguage": programmingLanguage,
            "education": education,
            "date_of_birth": dob,
            "exam_slot": slot_datetime,
            "round1": slot_details if slot_details else {
                "slotId": "unknown",
                "date": exam_date,
                "time": exam_time
            },
            "photo_url": photo_url,
            "photo_filename": photo_filename,  # Store the actual filename
            "is_email_verified": True,  # Already verified
            "created_at": datetime.utcnow(),
            "updated_at": datetime.utcnow()
        }
        
        # Add resume data only if resume was uploaded
        if resume_url and resume_filename:
            user_data["resume_url"] = resume_url
            user_data["resume_filename"] = resume_filename
        
        # Insert user into MongoDB
        result = await collection.insert_one(user_data)
        
        if result.inserted_id:
            # Clean up pending verification
            await pending_collection.delete_one({"_id": pending_verification["_id"]})
            
            return JSONResponse(
                status_code=201,
                content={
                    "message": "Registration completed successfully!",
                    "user_id": str(result.inserted_id),
                    "resume_url": resume_url if resume_url else None,
                    "photo_url": photo_url,
                    "success": True,
                    "html": f"""
                        <div class="success-dialog">
                          <div class="success-icon">✓</div>
                          <h2>Registration Successful!</h2>
                          <p>Thank you for registering for the exam.</p>
                          <p class="email-note">Your account has been created with email: <strong>{email}</strong></p>
                          <p class="verification-note">You can now log in and access your account.</p>
                        </div>
                    """,
                    "user_data": {
                        "name": name,
                        "email": email,
                        "phone": phone,
                        "experience": experience,
                        "programmingLanguage": programmingLanguage,
                        "education": education,
                        "date_of_birth": dob,
                        "round1": slot_details if slot_details else {
                            "slotId": "unknown",
                            "date": exam_date,
                            "time": exam_time
                        },
                        "is_email_verified": True
                    }
                }
            )
        else:
            raise HTTPException(status_code=500, detail="Failed to register user")
            
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Registration failed: {str(e)}")

# ============================================================================
# USER MANAGEMENT ROUTES
# ============================================================================
@register.get("/check-email-verification", tags=["Registration - User Management"])
async def check_email_verification(email: str = Query(...)):
    """
    Check if email is verified and ready for registration
    
    **Example Request:**
    ```
    GET /check-email-verification?email=user@example.com
    ```
    
    **Example Response:**
    ```json
    {
        "verified": true,
        "message": "Email verified and ready for registration"
    }
    ```
    """
    try:
        pending_verification = await pending_collection.find_one({
            "email": email,
            "is_verified": True
        })
        
        if not pending_verification:
            return JSONResponse(
                status_code=200,
                content={
                    "verified": False,
                    "message": "Email not verified"
                }
            )
        
        # Check if verification is still valid
        verification_time = pending_verification.get("updated_at", pending_verification["created_at"])
        if datetime.utcnow() > verification_time + timedelta(minutes=30):
            return JSONResponse(
                status_code=200,
                content={
                    "verified": False,
                    "message": "Email verification expired"
                }
            )
        
        return JSONResponse(
            status_code=200,
            content={
                "verified": True,
                "message": "Email verified and ready for registration"
            }
        )
        
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Check failed: {str(e)}")

@register.get("/users", tags=["Registration - User Management"])
async def get_all_users():
    """
    Get all registered users (similar to Node.js version)
    
    **Example Request:**
    ```
    GET /users
    ```
    
    **Example Response:**
    ```json
    {
        "users": [
            {
                "_id": "507f1f77bcf86cd799439011",
                "name": "John Doe",
                "email": "john@example.com",
                "phone": "1234567890",
                "experience": "Fresh Graduate",
                "programmingLanguage": "Java",
                "education": "Bachelor's Degree",
                "exam_slot": "2025-07-20 09:00:00"
            }
        ],
        "count": 1
    }
    ```
    """
    try:
        # Find all users, excluding password field
        users = await collection.find({}, {"password": 0}).to_list(length=None)
        
        # Convert ObjectId to string for JSON serialization
        for user in users:
            user["_id"] = str(user["_id"])
        
        return {
            "users": users,
            "count": len(users)
        }
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Failed to fetch users: {str(e)}")

# ============================================================================
# FILE ACCESS ROUTES
# ============================================================================
@register.get("/user/{user_id}/resume", tags=["Registration - File Access"])
async def get_resume_url(user_id: str):
    """
    Get signed URL for resume download (similar to Node.js version)
    
    **Example Request:**
    ```
    GET /user/507f1f77bcf86cd799439011/resume
    ```
    
    **Example Response:**
    ```json
    {
        "downloadUrl": "https://obulguvavqatpbrfgcnp.supabase.co/storage/v1/object/sign/resumes/...",
        "expiresIn": 3600
    }
    ```
    """
    try:
        # Find user in MongoDB
        user = await collection.find_one({"_id": ObjectId(user_id)})
        if not user or not user.get("resume_filename"):
            raise HTTPException(status_code=404, detail="User or resume not found")
        
        # Generate signed URL that expires in 1 hour
        signed_url = supabase.storage.from_(RESUME_BUCKET_NAME).create_signed_url(
            user["resume_filename"], 
            3600  # 1 hour
        )
        
        return {
            "downloadUrl": signed_url,
            "expiresIn": 3600
        }
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Failed to generate resume URL: {str(e)}")

@register.get("/user/{user_id}/photo", tags=["Registration - File Access"])
async def get_photo_url(user_id: str):
    """
    Get signed URL for photo access (similar to Node.js version)
    
    **Example Request:**
    ```
    GET /user/507f1f77bcf86cd799439011/photo
    ```
    
    **Example Response:**
    ```json
    {
        "photoUrl": "https://obulguvavqatpbrfgcnp.supabase.co/storage/v1/object/sign/photos/...",
        "expiresAt": "2025-02-16T10:30:00Z"
    }
    ```
    """
    try:
        # Find user in MongoDB
        user = await collection.find_one({"_id": ObjectId(user_id)})
        if not user or not user.get("photo_filename"):
            raise HTTPException(status_code=404, detail="User or photo not found")
        
        # Generate signed URL that expires in 30 days for backend operations
        signed_url = supabase.storage.from_(PHOTO_BUCKET_NAME).create_signed_url(
            user["photo_filename"], 
            30 * 24 * 3600  # 30 days
        )
        
        return {
            "photoUrl": signed_url,
            "expiresAt": datetime.utcnow() + timedelta(days=30)
        }
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Failed to generate photo URL: {str(e)}")

@register.get("/user/{user_id}/photo/display", tags=["Registration - File Access"])
async def get_photo_display_url(user_id: str):
    """
    Get signed URL for photo display (short expiry for frontend)
    
    **Example Request:**
    ```
    GET /user/507f1f77bcf86cd799439011/photo/display
    ```
    
    **Example Response:**
    ```json
    {
        "photoUrl": "https://obulguvavqatpbrfgcnp.supabase.co/storage/v1/object/sign/photos/...",
        "expiresIn": 3600
    }
    ```
    """
    try:
        # Find user in MongoDB
        user = await collection.find_one({"_id": ObjectId(user_id)})
        if not user or not user.get("photo_filename"):
            raise HTTPException(status_code=404, detail="User or photo not found")
        
        # Generate signed URL that expires in 1 hour for frontend display
        signed_url = supabase.storage.from_(PHOTO_BUCKET_NAME).create_signed_url(
            user["photo_filename"], 
            3600  # 1 hour
        )
        
        return {
            "photoUrl": signed_url,
            "expiresIn": 3600
        }
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Failed to generate photo display URL: {str(e)}")