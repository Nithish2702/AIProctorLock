import os
import hashlib
from datetime import datetime, timedelta
from typing import Optional, Dict, Any
from jose import JWTError, jwt
from fastapi import HTTPException, status, Depends
from fastapi.security import OAuth2PasswordBearer
from motor.motor_asyncio import AsyncIOMotorClient
from .auth_models import UserRegister, UserResponse, Token, TokenData, UserTokenInfo, UserTokenUpdate
from dotenv import load_dotenv

load_dotenv()

# Configuration
SECRET_KEY = os.getenv("SECRET_KEY", "your-secret-key-change-this-in-production")
ALGORITHM = "HS256"
ACCESS_TOKEN_EXPIRE_MINUTES = 30
REFRESH_TOKEN_EXPIRE_DAYS = 7

# OAuth2 scheme
oauth2_scheme = OAuth2PasswordBearer(tokenUrl="auth/login")

class AuthService:
    def __init__(self, database: AsyncIOMotorClient):
        self.database = database
        self.users_collection = database.ProctorLockExamNext.users
        self.blacklisted_tokens_collection = database.ProctorLockExamNext.blacklisted_tokens
 
    def hash_password(self, password: str) -> str:
        return hashlib.sha256(password.encode()).hexdigest()
 
    def verify_password(self, plain_password: str, hashed_password: str) -> bool:
        return hashlib.sha256(plain_password.encode()).hexdigest() == hashed_password
 
    def _create_jwt_token(self, data: Dict[str, Any], expires_delta: timedelta, token_type: str) -> str:
        to_encode = data.copy()
        expire = datetime.utcnow() + expires_delta
        to_encode.update({"exp": expire, "type": token_type})
        return jwt.encode(to_encode, SECRET_KEY, algorithm=ALGORITHM)
 
    def create_access_token(self, data: Dict[str, Any], expires_delta: Optional[timedelta] = None) -> str:
        if expires_delta is None:
            expires_delta = timedelta(minutes=ACCESS_TOKEN_EXPIRE_MINUTES)
        return self._create_jwt_token(data, expires_delta, "access")
 
    def create_refresh_token(self, data: Dict[str, Any]) -> str:
        expires_delta = timedelta(days=REFRESH_TOKEN_EXPIRE_DAYS)
        return self._create_jwt_token(data, expires_delta, "refresh")
 
    def verify_token(self, token: str) -> TokenData:
        try:
            payload = jwt.decode(token, SECRET_KEY, algorithms=[ALGORITHM])
            email: Optional[str] = payload.get("sub")
            user_id: Optional[str] = payload.get("user_id")
           
            if email is None or user_id is None:
                raise HTTPException(
                    status_code=status.HTTP_401_UNAUTHORIZED,
                    detail="Could not validate credentials",
                    headers={"WWW-Authenticate": "Bearer"},
                )
           
            return TokenData(email=email, user_id=user_id)
        except JWTError:
            raise HTTPException(
                status_code=status.HTTP_401_UNAUTHORIZED,
                detail="Could not validate credentials",
                headers={"WWW-Authenticate": "Bearer"},
            )
 
    async def is_token_blacklisted(self, token: str) -> bool:
        blacklisted = await self.blacklisted_tokens_collection.find_one({"token": token})
        return blacklisted is not None
 
    async def blacklist_token(self, token: str, user_id: str) -> None:
        try:
            payload = jwt.decode(token, SECRET_KEY, algorithms=[ALGORITHM])
            exp_timestamp = payload.get("exp")
            if exp_timestamp:
                exp_date = datetime.fromtimestamp(exp_timestamp)
            else:
                exp_date = datetime.utcnow() + timedelta(minutes=ACCESS_TOKEN_EXPIRE_MINUTES)
        except JWTError:
            exp_date = datetime.utcnow() + timedelta(minutes=ACCESS_TOKEN_EXPIRE_MINUTES)
       
        await self.blacklisted_tokens_collection.insert_one({
            "token": token,
            "user_id": user_id,
            "blacklisted_at": datetime.utcnow(),
            "expires_at": exp_date
        })

    async def store_user_tokens(self, user_id: str, access_token: str, refresh_token: str, expires_in: int) -> bool:
        """
        Store token information in the user document
        """
        try:
            from bson import ObjectId
            expires_at = datetime.utcnow() + timedelta(seconds=expires_in)
            
            token_info = {
                "access_token": access_token,
                "refresh_token": refresh_token,
                "token_type": "bearer",
                "expires_at": expires_at,
                "created_at": datetime.utcnow(),
                "last_used": datetime.utcnow(),
                "is_active": True
            }
            
            # Update user document with token information
            result = await self.users_collection.update_one(
                {"_id": ObjectId(user_id)},
                {
                    "$set": {
                        "tokens": token_info,
                        "last_login": datetime.utcnow(),
                        "updated_at": datetime.utcnow()
                    }
                }
            )
            
            return result.modified_count > 0
        except Exception as e:
            print(f"Error storing user tokens: {e}")
            return False

    async def get_user_tokens(self, user_id: str) -> Optional[Dict[str, Any]]:
        """
        Get token information from user document
        """
        try:
            from bson import ObjectId
            user = await self.users_collection.find_one(
                {"_id": ObjectId(user_id)},
                {"tokens": 1}
            )
            return user.get("tokens") if user else None
        except Exception as e:
            print(f"Error getting user tokens: {e}")
            return None

    async def update_token_last_used(self, user_id: str) -> bool:
        """
        Update the last_used timestamp for user tokens
        """
        try:
            from bson import ObjectId
            result = await self.users_collection.update_one(
                {"_id": ObjectId(user_id)},
                {
                    "$set": {
                        "tokens.last_used": datetime.utcnow(),
                        "updated_at": datetime.utcnow()
                    }
                }
            )
            return result.modified_count > 0
        except Exception as e:
            print(f"Error updating token last used: {e}")
            return False

    async def deactivate_user_tokens(self, user_id: str) -> bool:
        """
        Deactivate user tokens (mark as inactive)
        """
        try:
            from bson import ObjectId
            result = await self.users_collection.update_one(
                {"_id": ObjectId(user_id)},
                {
                    "$set": {
                        "tokens.is_active": False,
                        "tokens.deactivated_at": datetime.utcnow(),
                        "updated_at": datetime.utcnow()
                    }
                }
            )
            return result.modified_count > 0
        except Exception as e:
            print(f"Error deactivating user tokens: {e}")
            return False

    async def clear_user_tokens(self, user_id: str) -> bool:
        """
        Remove token information from user document
        """
        try:
            from bson import ObjectId
            result = await self.users_collection.update_one(
                {"_id": ObjectId(user_id)},
                {
                    "$unset": {"tokens": ""},
                    "$set": {"updated_at": datetime.utcnow()}
                }
            )
            return result.modified_count > 0
        except Exception as e:
            print(f"Error clearing user tokens: {e}")
            return False

    async def validate_stored_token(self, user_id: str, access_token: str) -> bool:
        """
        Validate if the stored token matches the provided token
        """
        try:
            stored_tokens = await self.get_user_tokens(user_id)
            if not stored_tokens:
                return False
            
            return (stored_tokens.get("access_token") == access_token and 
                   stored_tokens.get("is_active", False) and
                   stored_tokens.get("expires_at", datetime.min) > datetime.utcnow())
        except Exception as e:
            print(f"Error validating stored token: {e}")
            return False
 
    async def authenticate_user(self, email: str, password: str) -> Optional[Dict[str, Any]]:
        user = await self.users_collection.find_one({"email": email})
        if not user:
            return None
       
        if not self.verify_password(password, user["password"]):
            return None
       
        if not user.get("is_active", True):
            return None
       
        return user
 
    async def get_current_user(self, token: str = Depends(oauth2_scheme)) -> Dict[str, Any]:
        if await self.is_token_blacklisted(token):
            raise HTTPException(
                status_code=status.HTTP_401_UNAUTHORIZED,
                detail="Token has been revoked",
                headers={"WWW-Authenticate": "Bearer"},
            )
        
        try:
            token_data = self.verify_token(token)
            from bson import ObjectId
            user_object_id = ObjectId(token_data.user_id)
            user = await self.users_collection.find_one({"_id": user_object_id})
            
            if user is None:
                raise HTTPException(
                    status_code=status.HTTP_401_UNAUTHORIZED,
                    detail="User not found",
                    headers={"WWW-Authenticate": "Bearer"},
                )
            
            if not user.get("is_active", True):
                raise HTTPException(
                    status_code=status.HTTP_401_UNAUTHORIZED,
                    detail="Inactive user",
                    headers={"WWW-Authenticate": "Bearer"},
                )
            
            # Update token last used timestamp
            await self.update_token_last_used(token_data.user_id)
            
            return user
            
        except Exception as e:
            raise

    async def logout_user(self, token: str) -> Dict[str, Any]:
        try:
            token_data = self.verify_token(token)
           
            if await self.is_token_blacklisted(token):
                return {
                    "message": "Token already revoked",
                    "user_id": token_data.user_id or "",
                    "email": token_data.email or ""
                }
           
            if token_data.user_id:
                await self.blacklist_token(token, token_data.user_id)
                # Deactivate tokens in user document
                await self.deactivate_user_tokens(token_data.user_id)
           
            return {
                "message": "Successfully logged out",
                "user_id": token_data.user_id or "",
                "email": token_data.email or "",
                "token_revoked": True
            }
           
        except HTTPException:
            raise
        except Exception as e:
            raise HTTPException(
                status_code=status.HTTP_500_INTERNAL_SERVER_ERROR,
                detail=f"Logout failed: {str(e)}"
            ) 

    async def get_user_exam_status(self, user_id: str) -> Dict[str, Any]:
        """
        Get user's exam status and determine which section they should be redirected to.
        Returns information about which section is ongoing or where they should start.
        """
        try:
            from bson import ObjectId
            user = await self.users_collection.find_one({"_id": ObjectId(user_id)})
            if not user:
                return {"error": "User not found"}
            
            round_1 = user.get("round_1", {})
            
            # Check if user has started any exam
            aptitude_status = round_1.get("aptitude")
            technical_status = round_1.get("technical") 
            coding_status = round_1.get("coding")
            
            # Check if user has passed any sections
            aptitude_passed = round_1.get("aptitude_status") == "pass"
            technical_passed = round_1.get("technical_status") == "pass"
            coding_passed = round_1.get("coding_status") == "pass"
            
            # Determine current section and status
            current_section = 1  # Default to aptitude
            exam_started = False
            
            if aptitude_status == "ongoing":
                current_section = 1
                exam_started = True
            elif technical_status == "ongoing":
                current_section = 2
                exam_started = True
            elif coding_status == "ongoing":
                current_section = 3
                exam_started = True
            elif aptitude_passed and not technical_passed:
                current_section = 2
                exam_started = True
            elif aptitude_passed and technical_passed and not coding_passed:
                current_section = 3
                exam_started = True
            
            return {
                "user_id": user_id,
                "exam_started": exam_started,
                "current_section": current_section,
                "round_1": {
                    "aptitude": {
                        "status": aptitude_status,
                        "passed": aptitude_passed
                    },
                    "technical": {
                        "status": technical_status,
                        "passed": technical_passed
                    },
                    "coding": {
                        "status": coding_status,
                        "passed": coding_passed
                    }
                }
            }
        except Exception as e:
            print(f"Error getting user exam status: {e}")
            return {"error": str(e)}

    async def get_user_comprehensive_status(self, user_id: str) -> Dict[str, Any]:
        """
        Get comprehensive user status including all rounds and provide guidance on next steps.
        Returns detailed information about user's progress and what they should do next.
        """
        try:
            from bson import ObjectId
            user = await self.users_collection.find_one({"_id": ObjectId(user_id)})
            if not user:
                return {"error": "User not found"}
            
            # Get round statuses
            round_1 = user.get("round_1", {})
            round_2 = user.get("round_2", {})
            round_3 = user.get("round_3", {})
            
            # Round 1 status tracking
            aptitude_status = round_1.get("aptitude", "not_started")
            aptitude_passed = round_1.get("aptitude_status") == "pass"
            technical_status = round_1.get("technical", "not_started")
            technical_passed = round_1.get("technical_status") == "pass"
            coding_status = round_1.get("coding", "not_started")
            coding_passed = round_1.get("coding_status") == "pass"
            round1_overall_status = round_1.get("status_overall")
            
            # Round 2 status tracking
            round2_assigned = round_2.get("assigned", False)
            round2_slot_id = round_2.get("slot_id")
            round2_slot_date = round_2.get("slot_date")
            round2_slot_time = round_2.get("slot_time")
            technical_interview_status = round_2.get("technical_interview", "not_started")
            technical_interview_passed = round_2.get("technical_interview_status") == "pass"
            
            # Round 3 status tracking
            hr_interview_status = round_3.get("hr_interview", "not_started")
            hr_interview_passed = round_3.get("hr_interview_status") == "pass"
            hr_interview_score = round_3.get("hr_interview_score", 0)
            
            # Determine current progress and next steps
            current_round = 1
            current_section = "aptitude"
            next_action = "start_aptitude"
            progress_percentage = 0
            overall_status = "in_progress"
            
            # Check for Round 1 failure scenarios first
            if round1_overall_status == "fail":
                current_section = "round1_failed"
                next_action = "round1_failed"
                overall_status = "failed"
                progress_percentage = 0
            # Check for individual section failures in Round 1
            elif aptitude_status == "completed" and not aptitude_passed:
                current_section = "aptitude"
                next_action = "retake_aptitude"
                progress_percentage = 5
                overall_status = "failed_section"
            elif technical_status == "completed" and not technical_passed:
                current_section = "technical"
                next_action = "retake_technical"
                progress_percentage = 25
                overall_status = "failed_section"
            elif coding_status == "completed" and not coding_passed:
                current_section = "coding"
                next_action = "retake_coding"
                progress_percentage = 45
                overall_status = "failed_section"
            # Normal progression scenarios
            elif aptitude_status == "ongoing":
                current_section = "aptitude"
                next_action = "complete_aptitude"
                progress_percentage = 5
            elif aptitude_passed and technical_status == "not_started":
                current_section = "technical"
                next_action = "start_technical"
                progress_percentage = 15
            elif technical_status == "ongoing":
                current_section = "technical"
                next_action = "complete_technical"
                progress_percentage = 25
            elif technical_passed and coding_status == "not_started":
                current_section = "coding"
                next_action = "start_coding"
                progress_percentage = 35
            elif coding_status == "ongoing":
                current_section = "coding"
                next_action = "complete_coding"
                progress_percentage = 45
            elif coding_passed and round1_overall_status == "pass":
                current_round = 2
                current_section = "round1_completed"
                next_action = "wait_for_round2_assignment"
                progress_percentage = 55
                
                # Check Round 2 status
                if round2_assigned:
                    if technical_interview_status == "not_started":
                        current_section = "technical_interview"
                        next_action = "start_technical_interview"
                        progress_percentage = 65
                    elif technical_interview_status == "ongoing":
                        current_section = "technical_interview"
                        next_action = "complete_technical_interview"
                        progress_percentage = 75
                    elif technical_interview_status == "completed" and not technical_interview_passed:
                        current_section = "technical_interview"
                        next_action = "retake_technical_interview"
                        progress_percentage = 75
                        overall_status = "failed_section"
                    elif technical_interview_passed:
                        current_round = 3
                        current_section = "round2_completed"
                        next_action = "start_hr_interview"
                        progress_percentage = 85
                        
                        # Check Round 3 status
                        if hr_interview_status == "not_started":
                            current_section = "hr_interview"
                            next_action = "start_hr_interview"
                            progress_percentage = 85
                        elif hr_interview_status == "ongoing":
                            current_section = "hr_interview"
                            next_action = "complete_hr_interview"
                            progress_percentage = 95
                        elif hr_interview_status == "completed":
                            if hr_interview_passed:
                                current_section = "all_completed"
                                next_action = "process_completed"
                                progress_percentage = 100
                                overall_status = "completed"
                            else:
                                current_section = "hr_interview"
                                next_action = "retake_hr_interview"
                                progress_percentage = 95
                                overall_status = "failed_section"
                else:
                    next_action = "wait_for_round2_assignment"
            
            # Prepare detailed status response
            status_response = {
                "user_id": user_id,
                "overall_status": overall_status,
                "current_round": current_round,
                "current_section": current_section,
                "next_action": next_action,
                "progress_percentage": progress_percentage,
                "next_round": self._get_next_round_info(current_round, next_action, overall_status),
                "next_section": self._get_next_section_info(current_section, next_action),
                "round_1": {
                    "status": round1_overall_status,
                    "aptitude": {
                        "status": aptitude_status,
                        "passed": aptitude_passed,
                        "completed": aptitude_status == "completed"
                    },
                    "technical": {
                        "status": technical_status,
                        "passed": technical_passed,
                        "completed": technical_status == "completed"
                    },
                    "coding": {
                        "status": coding_status,
                        "passed": coding_passed,
                        "completed": coding_status == "completed"
                    }
                },
                "round_2": {
                    "assigned": round2_assigned,
                    "slot_id": round2_slot_id,
                    "slot_date": round2_slot_date,
                    "slot_time": round2_slot_time,
                    "technical_interview": {
                        "status": technical_interview_status,
                        "passed": technical_interview_passed,
                        "completed": technical_interview_status == "completed"
                    }
                },
                "round_3": {
                    "hr_interview": {
                        "status": hr_interview_status,
                        "passed": hr_interview_passed,
                        "score": hr_interview_score,
                        "completed": hr_interview_status == "completed"
                    }
                },
                "guidance": {
                    "message": self._get_guidance_message(next_action, current_round, current_section),
                    "next_step": self._get_next_step_description(next_action),
                    "requirements": self._get_requirements(next_action)
                }
            }
            
            return status_response
            
        except Exception as e:
            print(f"Error getting comprehensive user status: {e}")
            return {"error": str(e)}
    
    def _get_guidance_message(self, next_action: str, current_round: int, current_section: str) -> str:
        """Get a user-friendly guidance message based on the next action."""
        guidance_messages = {
            "start_aptitude": "Welcome! Please start with the aptitude test to begin your assessment journey.",
            "complete_aptitude": "Please complete your aptitude test. You can review and submit your answers.",
            "retake_aptitude": "You need to retake the aptitude test. Please contact support for assistance.",
            "start_technical": "Great! You've passed aptitude. Now proceed to the technical test.",
            "complete_technical": "Please complete your technical test. Review your answers before submitting.",
            "retake_technical": "You need to retake the technical test. Please contact support for assistance.",
            "start_coding": "Excellent! You've passed technical. Now proceed to the coding test.",
            "complete_coding": "Please complete your coding test. Make sure to test your solutions.",
            "retake_coding": "You need to retake the coding test. Please contact support for assistance.",
            "wait_for_round2_assignment": "Congratulations! You've completed Round 1. We'll assign you a Round 2 slot soon.",
            "start_technical_interview": "Round 2 is ready! Please start your technical interview.",
            "complete_technical_interview": "Please complete your technical interview. Record your answers carefully.",
            "retake_technical_interview": "You need to retake the technical interview. Please contact support.",
            "start_hr_interview": "Excellent! You've passed Round 2. Now proceed to the HR interview.",
            "complete_hr_interview": "Please complete your HR interview. Answer all questions thoughtfully.",
            "retake_hr_interview": "You need to retake the HR interview. Please contact support.",
            "process_completed": "Congratulations! You've successfully completed all rounds of the assessment.",
            "round1_failed": "Unfortunately, you didn't pass Round 1. Please contact support for next steps."
        }
        return guidance_messages.get(next_action, "Please contact support for assistance.")
    
    def _get_next_step_description(self, next_action: str) -> str:
        """Get a description of what the user should do next."""
        next_steps = {
            "start_aptitude": "Begin the aptitude test",
            "complete_aptitude": "Submit your aptitude test answers",
            "retake_aptitude": "Contact support to retake aptitude test",
            "start_technical": "Begin the technical test",
            "complete_technical": "Submit your technical test answers",
            "retake_technical": "Contact support to retake technical test",
            "start_coding": "Begin the coding test",
            "complete_coding": "Submit your coding test solutions",
            "retake_coding": "Contact support to retake coding test",
            "wait_for_round2_assignment": "Wait for Round 2 slot assignment",
            "start_technical_interview": "Begin the technical interview",
            "complete_technical_interview": "Submit your technical interview answers",
            "retake_technical_interview": "Contact support to retake technical interview",
            "start_hr_interview": "Begin the HR interview",
            "complete_hr_interview": "Submit your HR interview answers",
            "retake_hr_interview": "Contact support to retake HR interview",
            "process_completed": "Assessment completed successfully",
            "round1_failed": "Contact support for guidance"
        }
        return next_steps.get(next_action, "Contact support for assistance")
    
    def _get_requirements(self, next_action: str) -> list:
        """Get requirements for the next action."""
        requirements = {
            "start_aptitude": ["Valid user account", "Stable internet connection"],
            "complete_aptitude": ["All questions answered", "Stable internet connection"],
            "start_technical": ["Aptitude test passed", "Valid user account"],
            "complete_technical": ["All questions answered", "Stable internet connection"],
            "start_coding": ["Technical test passed", "Valid user account"],
            "complete_coding": ["All coding problems solved", "Stable internet connection"],
            "start_technical_interview": ["Round 1 completed and passed", "Assigned Round 2 slot"],
            "complete_technical_interview": ["All interview questions answered", "Audio recording capability"],
            "start_hr_interview": ["Round 2 completed and passed", "Valid user account"],
            "complete_hr_interview": ["All HR questions answered", "Audio recording capability"],
            "wait_for_round2_assignment": ["Round 1 completed and passed", "Valid email address"],
            "process_completed": ["All rounds completed successfully"],
            "round1_failed": ["Contact support team"]
        }
        return requirements.get(next_action, ["Contact support for assistance"])
    
    def _get_next_round_info(self, current_round: int, next_action: str, overall_status: str) -> dict:
        """Get information about the next round the user should focus on."""
        if overall_status == "failed":
            return {
                "round": None,
                "action": "failed",
                "description": "Assessment failed - contact support for guidance"
            }
        elif overall_status == "failed_section":
            return {
                "round": current_round,
                "action": "retake_section",
                "description": f"Retake failed section in Round {current_round}"
            }
        elif next_action in ["retake_aptitude", "retake_technical", "retake_coding"]:
            return {
                "round": current_round,
                "action": "retake_section",
                "description": f"Retake failed section in Round {current_round}"
            }
        elif next_action == "wait_for_round2_assignment":
            return {
                "round": 2,
                "action": "wait_for_assignment",
                "description": "Wait for Round 2 slot assignment"
            }
        elif next_action in ["start_technical_interview", "complete_technical_interview", "retake_technical_interview"]:
            return {
                "round": 2,
                "action": "technical_interview",
                "description": "Complete Round 2 Technical Interview"
            }
        elif next_action in ["start_hr_interview", "complete_hr_interview", "retake_hr_interview"]:
            return {
                "round": 3,
                "action": "hr_interview",
                "description": "Complete Round 3 HR Interview"
            }
        elif next_action == "process_completed":
            return {
                "round": None,
                "action": "completed",
                "description": "All rounds completed successfully"
            }
        else:
            return {
                "round": current_round,
                "action": "continue_current_round",
                "description": f"Continue with Round {current_round}"
            }
    
    def _get_next_section_info(self, current_section: str, next_action: str) -> dict:
        """Get information about the next section the user should focus on."""
        section_mapping = {
            "start_aptitude": "aptitude",
            "complete_aptitude": "aptitude",
            "retake_aptitude": "aptitude",
            "start_technical": "technical",
            "complete_technical": "technical",
            "retake_technical": "technical",
            "start_coding": "coding",
            "complete_coding": "coding",
            "retake_coding": "coding",
            "start_technical_interview": "technical_interview",
            "complete_technical_interview": "technical_interview",
            "retake_technical_interview": "technical_interview",
            "start_hr_interview": "hr_interview",
            "complete_hr_interview": "hr_interview",
            "retake_hr_interview": "hr_interview"
        }
        
        next_section = section_mapping.get(next_action, current_section)
        
        return {
            "section": next_section,
            "action": next_action,
            "description": self._get_section_description(next_section)
        }
    
    def _get_section_description(self, section: str) -> str:
        """Get a description of what the section involves."""
        descriptions = {
            "aptitude": "Aptitude test with logical reasoning and problem-solving questions",
            "technical": "Technical test with domain-specific knowledge questions",
            "coding": "Coding test with programming problems and solutions",
            "technical_interview": "Technical interview with audio-recorded responses",
            "hr_interview": "HR interview with behavioral and situational questions"
        }
        return descriptions.get(section, "Unknown section") 