
from fastapi import APIRouter, Depends, HTTPException, status, Form
from fastapi.security import OAuth2PasswordRequestForm
from motor.motor_asyncio import AsyncIOMotorClient
from .auth_models import (
    UserLogin, UserRegister, UserResponse, Token, 
    RefreshToken, PasswordChange
)
from .auth_service import AuthService, oauth2_scheme
from datetime import timedelta
import os
from dotenv import load_dotenv
from datetime import datetime
from fastapi import Path

load_dotenv()

# Database connection - use same as reg.py
MONGODB_URL = os.getenv("MONGO_URI")  # Use MONGO_URI like reg.py
database = AsyncIOMotorClient(MONGODB_URL)

# Auth service instance
auth_service = AuthService(database)

# Router
login = APIRouter(prefix="/auth", tags=["Authentication"])




# ============================================================================
# AUTHENTICATION ROUTES
# ============================================================================
@login.post("/login", response_model=Token, tags=["Authentication - Login"])
async def login_user(user_data: UserLogin):
    """
    Alternative login endpoint using JSON body
    
    **Example Request Body:**
    ```json
    {
        "email": "user@example.com",
        "password": "password123"
    }
    ```
    
    **Example Response:**
    ```json
    {
        "access_token": "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9...",
        "token_type": "bearer",
        "expires_in": 1800,
        "refresh_token": "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9..."
    }
    ```
    """
    try:
        user = await auth_service.authenticate_user(user_data.email, user_data.password)
        if not user:
            raise HTTPException(
                status_code=status.HTTP_401_UNAUTHORIZED,
                detail="Incorrect email or password",
                headers={"WWW-Authenticate": "Bearer"},
            )
        
        # Create access token
        access_token_expires = timedelta(minutes=30)
        access_token = auth_service.create_access_token(
            data={"sub": user["email"], "user_id": str(user["_id"])},
            expires_delta=access_token_expires
        )
        
        # Create refresh token
        refresh_token = auth_service.create_refresh_token(
            data={"sub": user["email"], "user_id": str(user["_id"])}
        )
        
        # Store token information in user document
        expires_in_seconds = 30 * 60  # 30 minutes in seconds
        token_stored = await auth_service.store_user_tokens(
            str(user["_id"]), 
            access_token, 
            refresh_token, 
            expires_in_seconds
        )
        
        if not token_stored:
            print(f"Warning: Failed to store tokens for user {user['email']}")
        
        return Token(
            access_token=access_token,
            token_type="bearer",
            expires_in=expires_in_seconds,
            refresh_token=refresh_token,
            user_id=str(user["_id"])
        )
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(
            status_code=status.HTTP_500_INTERNAL_SERVER_ERROR,
            detail=f"Login failed: {str(e)}"
        )

@login.post("/logout", tags=["Authentication - Login"])
async def logout(current_user: dict = Depends(auth_service.get_current_user), token: str = Depends(oauth2_scheme)):
    """
    Logout endpoint with token validation and blacklisting
    
    **Example Request:**
    ```
    POST /logout
    Authorization: Bearer <access_token>
    ```
    
    **Example Response:**
    ```json
    {
        "message": "Successfully logged out",
        "token_blacklisted": true
    }
    ```
    """
    try:
        result = await auth_service.logout_user(token)
        return result
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(
            status_code=status.HTTP_500_INTERNAL_SERVER_ERROR,
            detail=f"Logout failed: {str(e)}"
        )





# ============================================================================
# TOKEN MANAGEMENT ROUTES
# ============================================================================
@login.get("/tokens/{user_id}", tags=["Authentication - Token Management"])
async def get_user_tokens(
    user_id: str,
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Get token information for a user (only accessible by the user themselves or admin)
    """
    try:
        # Check if user is requesting their own tokens or is admin
        if str(current_user["_id"]) != user_id and not current_user.get("is_admin", False):
            raise HTTPException(
                status_code=status.HTTP_403_FORBIDDEN,
                detail="Not authorized to access these tokens"
            )
        
        tokens = await auth_service.get_user_tokens(user_id)
        if not tokens:
            raise HTTPException(
                status_code=status.HTTP_404_NOT_FOUND,
                detail="No tokens found for this user"
            )
        
        # Remove sensitive information before returning
        safe_tokens = {
            "token_type": tokens.get("token_type"),
            "expires_at": tokens.get("expires_at"),
            "created_at": tokens.get("created_at"),
            "last_used": tokens.get("last_used"),
            "is_active": tokens.get("is_active"),
            "has_access_token": bool(tokens.get("access_token")),
            "has_refresh_token": bool(tokens.get("refresh_token"))
        }
        
        return safe_tokens
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(
            status_code=status.HTTP_500_INTERNAL_SERVER_ERROR,
            detail=f"Failed to retrieve token information: {str(e)}"
        )


@login.post("/tokens/validate", tags=["Authentication - Token Management"])
async def validate_user_token(
    current_user: dict = Depends(auth_service.get_current_user),
    token: str = Depends(oauth2_scheme)
):
    """
    Validate if the current token matches the stored token for the user
    """
    try:
        is_valid = await auth_service.validate_stored_token(str(current_user["_id"]), token)
        
        return {
            "user_id": str(current_user["_id"]),
            "email": current_user["email"],
            "token_valid": is_valid,
            "validated_at": datetime.utcnow()
        }
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(
            status_code=status.HTTP_500_INTERNAL_SERVER_ERROR,
            detail=f"Token validation failed: {str(e)}"
        )


@login.delete("/tokens/{user_id}", tags=["Authentication - Token Management"])
async def clear_user_tokens(
    user_id: str,
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Clear token information for a user (only accessible by the user themselves or admin)
    """
    try:
        # Check if user is requesting their own tokens or is admin
        if str(current_user["_id"]) != user_id and not current_user.get("is_admin", False):
            raise HTTPException(
                status_code=status.HTTP_403_FORBIDDEN,
                detail="Not authorized to clear these tokens"
            )
        
        cleared = await auth_service.clear_user_tokens(user_id)
        
        if cleared:
            return {
                "message": "User tokens cleared successfully",
                "user_id": user_id,
                "cleared_at": datetime.utcnow()
            }
        else:
            raise HTTPException(
                status_code=status.HTTP_404_NOT_FOUND,
                detail="No tokens found to clear for this user"
            )
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(
            status_code=status.HTTP_500_INTERNAL_SERVER_ERROR,
            detail=f"Failed to clear user tokens: {str(e)}"
        )


# ============================================================================
# USER MANAGEMENT ROUTES
# ============================================================================
@login.post("/change-password", tags=["Authentication - User Management"])
async def change_password(
    password_data: PasswordChange,
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Change user password
    
    **Example Request:**
    ```
    POST /change-password
    Authorization: Bearer <access_token>
    ```
    
    **Example Request Body:**
    ```json
    {
        "current_password": "oldpassword123",
        "new_password": "newpassword123"
    }
    ```
    
    **Example Response:**
    ```json
    {
        "message": "Password changed successfully"
    }
    ```
    """
    try:
        # Verify current password
        if not auth_service.verify_password(password_data.current_password, current_user["password"]):
            raise HTTPException(
                status_code=status.HTTP_400_BAD_REQUEST,
                detail="Current password is incorrect"
            )
        
        # Hash new password
        new_hashed_password = auth_service.hash_password(password_data.new_password)
        
        # Update password in database
        await auth_service.users_collection.update_one(
            {"_id": current_user["_id"]},
            {
                "$set": {
                    "password": new_hashed_password,
                    "updated_at": datetime.utcnow()
                }
            }
        )
        
        return {"message": "Password changed successfully"}
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(
            status_code=status.HTTP_500_INTERNAL_SERVER_ERROR,
            detail=f"Password change failed: {str(e)}"
        )


# ============================================================================
# SYSTEM ROUTES
# ============================================================================
@login.get("/health", tags=["Authentication - System"])
async def auth_health_check():
    """
    Health check endpoint for authentication service
    
    **Example Request:**
    ```
    GET /health
    ```
    
    **Example Response:**
    ```json
    {
        "status": "healthy",
        "service": "authentication",
        "timestamp": "2025-01-17T10:30:00Z"
    }
    ```
    """
    return {
        "status": "healthy",
        "service": "authentication",
        "database": "connected" if database else "disconnected"
    }


@login.get("/user/exam-status/{user_id}", tags=["Authentication - Exam Status"])
async def get_user_exam_status(
    user_id: str = Path(..., description="The user ID to check exam status for"),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Get user's exam status and determine which section they should be redirected to.
    
    **Example Request:**
    ```
    GET /auth/user/exam-status/507f1f77bcf86cd799439011
    Authorization: Bearer <access_token>
    ```
    
    **Example Response:**
    ```json
    {
        "user_id": "507f1f77bcf86cd799439011",
        "exam_started": true,
        "current_section": 2,
        "round_1": {
            "aptitude": {
                "status": "completed",
                "passed": true
            },
            "technical": {
                "status": "ongoing",
                "passed": false
            },
            "coding": {
                "status": null,
                "passed": false
            }
        }
    }
    ```
    """
    try:
        # Only allow if the authenticated user is requesting their own status, or is admin
        if str(current_user.get("_id")) != user_id and not current_user.get("is_admin", False):
            raise HTTPException(
                status_code=status.HTTP_403_FORBIDDEN,
                detail="Not authorized to access this user's exam status"
            )
        
        exam_status = await auth_service.get_user_exam_status(user_id)
        
        if "error" in exam_status:
            raise HTTPException(
                status_code=status.HTTP_404_NOT_FOUND,
                detail=exam_status["error"]
            )
        
        return exam_status
        
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(
            status_code=status.HTTP_500_INTERNAL_SERVER_ERROR,
            detail=f"Error getting exam status: {str(e)}"
        )


@login.get("/user/comprehensive-status/{user_id}", tags=["Authentication - Comprehensive Status"])
async def get_user_comprehensive_status(
    user_id: str = Path(..., description="The user ID to check comprehensive status for"),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Get comprehensive user status including all rounds and provide guidance on next steps.
    
    **Example Request:**
    ```
    GET /auth/user/comprehensive-status/507f1f77bcf86cd799439011
    Authorization: Bearer <access_token>
    ```
    
    **Example Response:**
    ```json
    {
        "user_id": "507f1f77bcf86cd799439011",
        "overall_status": "in_progress",
        "current_round": 2,
        "current_section": "technical_interview",
        "next_action": "start_technical_interview",
        "progress_percentage": 65,
        "round_1": {
            "status": "pass",
            "aptitude": {
                "status": "completed",
                "passed": true,
                "completed": true
            },
            "technical": {
                "status": "completed",
                "passed": true,
                "completed": true
            },
            "coding": {
                "status": "completed",
                "passed": true,
                "completed": true
            }
        },
        "round_2": {
            "assigned": true,
            "slot_id": "slot123",
            "slot_date": "2025-01-20",
            "slot_time": "14:00",
            "technical_interview": {
                "status": "not_started",
                "passed": false,
                "completed": false
            }
        },
        "round_3": {
            "hr_interview": {
                "status": "not_started",
                "passed": false,
                "score": 0,
                "completed": false
            }
        }
    }
    ```
    """
    try:
        # Only allow if the authenticated user is requesting their own status, or is admin
        if str(current_user.get("_id")) != user_id and not current_user.get("is_admin", False):
            raise HTTPException(
                status_code=status.HTTP_403_FORBIDDEN,
                detail="Not authorized to access this user's comprehensive status"
            )
        
        comprehensive_status = await auth_service.get_user_comprehensive_status(user_id)
        
        if "error" in comprehensive_status:
            raise HTTPException(
                status_code=status.HTTP_404_NOT_FOUND,
                detail=comprehensive_status["error"]
            )
        
        return comprehensive_status
        
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(
            status_code=status.HTTP_500_INTERNAL_SERVER_ERROR,
            detail=f"Error getting comprehensive status: {str(e)}"
        )
