
from fastapi import APIRouter, Depends, HTTPException, status, Form
from fastapi.security import OAuth2PasswordRequestForm
from motor.motor_asyncio import AsyncIOMotorClient
from .auth_models import (
    UserLogin, UserRegister, UserResponse, Token, 
    RefreshToken, PasswordChange
)
from .auth_service import AuthService, oauth2_scheme
from datetime import timedelta, datetime, timezone
from zoneinfo import ZoneInfo  # Python 3.9+
import os
from dotenv import load_dotenv
from fastapi import Path
from bson import ObjectId

load_dotenv()

# Database connection - use same as reg.py
MONGODB_URL = os.getenv("MONGO_URI")  # Use MONGO_URI like reg.py
database = AsyncIOMotorClient(MONGODB_URL)

# Auth service instance
auth_service = AuthService(database)

# Router
login = APIRouter(prefix="/auth", tags=["Authentication"])


# ============================================================================
# MULTIPLE LOGIN PREVENTION
# ============================================================================
async def prevent_multiple_logins(user_id: str, new_token: str) -> dict:
    """
    Prevent multiple logins by checking for existing active sessions
    and optionally invalidating them.
    
    Returns:
        dict: {"success": bool, "message": str, "sessions_terminated": int}
    """
    try:
        # Get current user's active sessions
        user = await auth_service.users_collection.find_one({"_id": ObjectId(user_id)})
        if not user:
            return {"success": False, "message": "User not found", "sessions_terminated": 0}
        
        # Check for existing active tokens
        existing_tokens = user.get("tokens", {})
        
        # Check if user has active tokens
        if existing_tokens and existing_tokens.get("access_token"):
            # Check if tokens are active and not expired
            is_active = existing_tokens.get("is_active", False)
            expires_at = existing_tokens.get("expires_at")
            
            # If tokens are active and not expired, block new login
            # Convert expires_at to timezone-aware if it's naive
            if expires_at and expires_at.tzinfo is None:
                expires_at = expires_at.replace(tzinfo=timezone.utc)
            
            if is_active and expires_at and expires_at > datetime.now(timezone.utc):
                print(f"Multiple login prevention: User {user_id} has active session")
                return {
                    "success": False,
                    "message": "You are already logged in on another device. Please logout first.",
                    "sessions_terminated": 0,
                    "active_sessions": 1
                }
            else:
                # Tokens are expired or inactive, clear them
                print(f"Multiple login prevention: Clearing expired/inactive tokens for user {user_id}")
                await auth_service.clear_user_tokens(user_id)
        
        return {"success": True, "message": "Login allowed", "sessions_terminated": 0}
        
    except Exception as e:
        print(f"Error preventing multiple logins: {str(e)}")
        import traceback
        traceback.print_exc()
        return {"success": False, "message": "Error checking login status", "sessions_terminated": 0}


async def force_logout_all_sessions(user_id: str) -> dict:
    """
    Force logout all active sessions for a user (admin function)
    """
    try:
        result = await auth_service.clear_user_tokens(user_id)
        return {
            "success": result,
            "message": "All sessions terminated" if result else "No sessions found",
            "user_id": user_id
        }
    except Exception as e:
        return {"success": False, "message": f"Error: {str(e)}"}


# ============================================================================
# LOGIN TIME VALIDATION HELPER
# ============================================================================
async def validate_login_time(user: dict) -> dict:
    """
    Validate if user can login based on their round status and exam slot times.
    
    Returns:
        dict: {"can_login": bool, "message": str, "login_time": str}
    """
    try:
        # Get user's round 1 status
        round_1 = user.get("round_1", {})
        round_1_progress = round_1.get("status")  # Round 1 progress (ongoing/completed)
        round_1_overall_status = round_1.get("status_overall")  # Overall round 1 status (pass/fail)
        round_1_aptitude = round_1.get("aptitude")
        round_1_technical = round_1.get("technical") 
        round_1_coding = round_1.get("coding")
        
        # Get current time for debugging (in IST to match stored times)
        current_time = datetime.now(ZoneInfo("Asia/Kolkata"))
        
        print(f"Login validation for user {user.get('email', 'unknown')}:")
        print(f"  Current time: {current_time}")
        print(f"  Round 1 progress: {round_1_progress}")
        print(f"  Round 1 overall status: {round_1_overall_status}")
        print(f"  Aptitude: {round_1_aptitude}")
        print(f"  Technical: {round_1_technical}")
        print(f"  Coding: {round_1_coding}")
        print(f"  Round1 slot: {user.get('round1', {})}")
        print(f"  Round2 slot: {user.get('round2', {})}")
        print(f"  Exam slot: {user.get('exam_slot', '')}")
        
        # Check if round 1 is completed and passed
        if round_1_progress == "completed" and round_1_overall_status == "pass":
            # User passed round 1, check round 2 slot
            round_2 = user.get("round2", {})
            if not round_2:
                return {
                    "can_login": False,
                    "message": "Round 1 completed and passed, but no Round 2 slot assigned yet. Please wait for assignment.",
                    "login_time": None
                }
            
            # Check round 2 slot time
            slot_date = round_2.get("date")
            slot_time = round_2.get("time")
            if not slot_date or not slot_time:
                return {
                    "can_login": False,
                    "message": "Round 2 slot details incomplete.",
                    "login_time": None
                }
            
            # Parse slot datetime
            try:
                print(f"  Parsing Round 2 slot: {slot_date} {slot_time}")
                # Parse slot time as local time (IST) - no conversion needed
                local_zone = ZoneInfo("Asia/Kolkata")
                slot_datetime = datetime.strptime(f"{slot_date} {slot_time}", "%Y-%m-%d %H:%M:%S")
                slot_datetime = slot_datetime.replace(tzinfo=local_zone)
                print(f"  Parsed slot datetime: {slot_datetime}")
            except ValueError as e:
                print(f"  Error parsing Round 2 slot datetime: {e}")
                return {
                    "can_login": False,
                    "message": "Invalid Round 2 slot time format.",
                    "login_time": None
                }
            
            # Calculate login window (5 minutes before and after)
            login_start = slot_datetime
            login_end = slot_datetime + timedelta(minutes=5)
            
            print(f"  Slot datetime: {slot_datetime}")
            print(f"  Login window: {login_start} to {login_end}")
            print(f"  Current time: {current_time}")
            print(f"  Time difference: {current_time - slot_datetime}")
            
            if current_time < login_start:
                print(f"  ❌ Too early to login")
                return {
                    "can_login": False,
                    "message": f"Login is not available yet. Please try again at {login_start.strftime('%Y-%m-%d %H:%M:%S')} UTC.",
                    "login_time": login_start.strftime('%Y-%m-%d %H:%M:%S'),
                }
            elif current_time > login_end:
                print(f"  ❌ Login time expired")
                return {
                    "can_login": False,
                    "message": "Login time has expired for Round 2.",
                    "login_time": None,
                    "current_time": current_time.strftime('%Y-%m-%d %H:%M:%S')
                }
            else:
                print(f"  ✅ Login allowed")
                return {
                    "can_login": True,
                    "message": "Login allowed for Round 2",
                    "login_time": None
                }
        
        # Check if round 1 is ongoing or user hasn't started
        elif (round_1_aptitude == "ongoing" or 
              round_1_technical == "ongoing" or 
              round_1_coding == "ongoing" or
              round_1_progress == "ongoing" or
              (not round_1_aptitude and not round_1_technical and not round_1_coding)):
            
            # Check round 1 slot time
            round_1_slot = user.get("round1", {})
            slot_date = round_1_slot.get("date")
            slot_time = round_1_slot.get("time")
            
            if not slot_date or not slot_time:
                return {
                    "can_login": False,
                    "message": "Round 1 slot details incomplete.",
                    "login_time": None
                }
            
            # Parse slot datetime
            try:
                print(f"  Parsing Round 1 slot: {slot_date} {slot_time}")
                # Parse slot time as local time (IST) - no conversion needed
                local_zone = ZoneInfo("Asia/Kolkata")
                slot_datetime = datetime.strptime(f"{slot_date} {slot_time}", "%Y-%m-%d %H:%M:%S")
                slot_datetime = slot_datetime.replace(tzinfo=local_zone)
                print(f"  Parsed slot datetime: {slot_datetime}")
            except ValueError as e:
                print(f"  Error parsing Round 1 slot datetime: {e}")
                return {
                    "can_login": False,
                    "message": "Invalid Round 1 slot time format.",
                    "login_time": None
                }
            
            # Calculate login window (5 minutes before and after)
            login_start = slot_datetime
            login_end = slot_datetime + timedelta(minutes=5)
            
            print(f"  Slot datetime: {slot_datetime}")
            print(f"  Login window: {login_start} to {login_end}")
            print(f"  Current time: {current_time}")
            print(f"  Time difference: {current_time - slot_datetime}")
            
            if current_time < login_start:
                print(f"  ❌ Too early to login")
                return {
                    "can_login": False,
                    "message": f"Login is not available yet. Please try again at {login_start.strftime('%Y-%m-%d %H:%M:%S')} UTC.",
                    "login_time": login_start.strftime('%Y-%m-%d %H:%M:%S')
                }
            elif current_time > login_end:
                print(f"  ❌ Login time expired")
                return {
                    "can_login": False,
                    "message": "Login time has expired for Round 1.",
                    "login_time": None
                }
            else:
                print(f"  ✅ Login allowed")
                return {
                    "can_login": True,
                    "message": "Login allowed for Round 1",
                    "login_time": None
                }
        
        # Round 1 completed but failed
        elif round_1_progress == "completed" and round_1_overall_status == "fail":
            return {
                "can_login": False,
                "message": "Round 1 completed but failed. You are not eligible for further rounds.",
                "login_time": None
            }
        
        # Default case - allow login during registration period
        else:
            return {
                "can_login": True,
                "message": "Login allowed during registration period",
                "login_time": None
            }
            
    except Exception as e:
        print(f"Error validating login time: {str(e)}")
        import traceback
        traceback.print_exc()
        return {
            "can_login": False,
            "message": "Error validating login time.",
            "login_time": None
        }


# ============================================================================
# AUTHENTICATION ROUTES
# ============================================================================
@login.post("/login", response_model=Token, tags=["Authentication - Login"])
async def login_user(user_data: UserLogin):
    """
    Alternative login endpoint using JSON body with login time restrictions
    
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
        
        # Validate login time based on user's round status
        login_validation = await validate_login_time(user)
        if not login_validation["can_login"]:
            raise HTTPException(
                status_code=status.HTTP_403_FORBIDDEN,
                detail=login_validation["message"]
            )
        
        # Check for multiple login prevention
        print(f"Checking multiple login prevention for user {user['email']} (ID: {user['_id']})")
        multiple_login_check = await prevent_multiple_logins(str(user["_id"]), "")
        print(f"Multiple login check result: {multiple_login_check}")
        
        if not multiple_login_check["success"]:
            print(f"❌ Multiple login blocked: {multiple_login_check['message']}")
            raise HTTPException(
                status_code=status.HTTP_409_CONFLICT,
                detail=multiple_login_check["message"]
            )
        
        print(f"✅ Multiple login check passed")
        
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
    Logout endpoint with token validation, blacklisting, and multiple login prevention
    
    **Example Request:**
    ```
    POST /logout
    Authorization: Bearer <access_token>
    ```
    
    **Example Response:**
    ```json
    {
        "message": "Successfully logged out",
        "user_id": "507f1f77bcf86cd799439011",
        "email": "user@example.com",
        "token_revoked": true,
        "sessions_cleared": true
    }
    ```
    """
    try:
        user_id = str(current_user["_id"])
        user_email = current_user["email"]
        
        print(f"Logout request for user {user_email} (ID: {user_id})")
        
        # 1. Blacklist the current token
        logout_result = await auth_service.logout_user(token)
        
        # 2. Clear all user tokens to allow new login
        tokens_cleared = await auth_service.clear_user_tokens(user_id)
        
        # 3. Update user's last logout timestamp
        await auth_service.users_collection.update_one(
            {"_id": current_user["_id"]},
            {
                "$set": {
                    "last_logout": datetime.now(timezone.utc),
                    "updated_at": datetime.now(timezone.utc)
                }
            }
        )
        
        print(f"✅ Logout successful for user {user_email}")
        
        return {
            "message": "Successfully logged out",
            "user_id": user_id,
            "email": user_email,
            "token_revoked": logout_result.get("token_revoked", True),
            "sessions_cleared": tokens_cleared,
            "logout_time": datetime.now(timezone.utc).isoformat()
        }
        
    except HTTPException:
        raise
    except Exception as e:
        print(f"❌ Logout failed for user {current_user.get('email', 'unknown')}: {str(e)}")
        import traceback
        traceback.print_exc()
        raise HTTPException(
            status_code=status.HTTP_500_INTERNAL_SERVER_ERROR,
            detail=f"Logout failed: {str(e)}"
        )


@login.post("/logout/force", tags=["Authentication - Login"])
async def force_logout(token: str = Depends(oauth2_scheme)):
    """
    Force logout endpoint that doesn't require valid authentication
    Useful when token is expired or invalid but user wants to logout
    
    **Example Request:**
    ```
    POST /logout/force
    Authorization: Bearer <access_token>
    ```
    
    **Example Response:**
    ```json
    {
        "message": "Logout completed",
        "token_processed": true
    }
    ```
    """
    try:
        # Try to verify token to get user info
        try:
            token_data = auth_service.verify_token(token)
            user_id = token_data.user_id
            user_email = token_data.email
            
            # Clear user tokens if we can identify the user
            if user_id:
                await auth_service.clear_user_tokens(user_id)
                print(f"Force logout: Cleared tokens for user {user_email} (ID: {user_id})")
        except:
            # If token verification fails, just blacklist the token
            user_id = None
            user_email = None
        
        # Always blacklist the token regardless of validity
        try:
            await auth_service.blacklist_token(token, user_id or "unknown")
        except:
            pass  # Ignore blacklist errors
        
        return {
            "message": "Logout completed",
            "token_processed": True,
            "user_id": user_id,
            "email": user_email
        }
        
    except Exception as e:
        print(f"Force logout error: {str(e)}")
        return {
            "message": "Logout completed",
            "token_processed": True,
            "error": str(e)
        }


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
            "validated_at": datetime.now(timezone.utc)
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
                "cleared_at": datetime.now(timezone.utc)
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
                    "updated_at": datetime.now(timezone.utc)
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


@login.post("/admin/force-logout/{user_id}", tags=["Authentication - Admin"])
async def admin_force_logout_all_sessions(
    user_id: str = Path(..., description="The user ID to force logout all sessions for"),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Admin endpoint to force logout all active sessions for a user
    """
    try:
        # Check if current user is admin
        if not current_user.get("is_admin", False):
            raise HTTPException(
                status_code=status.HTTP_403_FORBIDDEN,
                detail="Admin access required"
            )
        
        result = await force_logout_all_sessions(user_id)
        
        if result["success"]:
            return result
        else:
            raise HTTPException(
                status_code=status.HTTP_400_BAD_REQUEST,
                detail=result["message"]
            )
            
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(
            status_code=status.HTTP_500_INTERNAL_SERVER_ERROR,
            detail=f"Error forcing logout: {str(e)}"
        )


@login.get("/debug/token-status/{user_id}", tags=["Authentication - Debug"])
async def debug_token_status(
    user_id: str = Path(..., description="The user ID to check token status for"),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Debug endpoint to check token status for a user
    """
    try:
        # Only allow if the authenticated user is requesting their own status, or is admin
        if str(current_user.get("_id")) != user_id and not current_user.get("is_admin", False):
            raise HTTPException(
                status_code=status.HTTP_403_FORBIDDEN,
                detail="Not authorized to access this user's token status"
            )
        
        # Get user's token information
        user = await auth_service.users_collection.find_one({"_id": ObjectId(user_id)})
        if not user:
            raise HTTPException(
                status_code=status.HTTP_404_NOT_FOUND,
                detail="User not found"
            )
        
        tokens = user.get("tokens", {})
        current_time = datetime.now(timezone.utc)
        
        token_status = {
            "user_id": user_id,
            "has_tokens": bool(tokens),
            "is_active": tokens.get("is_active", False) if tokens else False,
            "expires_at": tokens.get("expires_at") if tokens else None,
            "is_expired": False,
            "time_until_expiry": None,
            "current_time": current_time,
            "token_exists": bool(tokens.get("access_token")) if tokens else False
        }
        
        if tokens and tokens.get("expires_at"):
            expires_at = tokens.get("expires_at")
            # Convert expires_at to timezone-aware if it's naive
            if expires_at and expires_at.tzinfo is None:
                expires_at = expires_at.replace(tzinfo=timezone.utc)
            
            token_status["is_expired"] = expires_at <= current_time
            if not token_status["is_expired"]:
                time_diff = expires_at - current_time
                token_status["time_until_expiry"] = str(time_diff)
        
        return token_status
        
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(
            status_code=status.HTTP_500_INTERNAL_SERVER_ERROR,
            detail=f"Error getting token status: {str(e)}"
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
