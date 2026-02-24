from fastapi import APIRouter, HTTPException, Path, Depends
from Auth.auth_service import AuthService
import motor.motor_asyncio
import os
from dotenv import load_dotenv

load_dotenv()

MONGO_URI = os.getenv("MONGO_URI")
client = motor.motor_asyncio.AsyncIOMotorClient(MONGO_URI)

# Initialize auth service
auth_service = AuthService(client)

# Initialize router
user_status = APIRouter()

@user_status.get("/user/status/{user_id}", tags=["User Status"])
async def get_user_status(
    user_id: str = Path(..., description="The user ID to get status for"),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Get comprehensive user status including all rounds and provide guidance on next steps.
    Returns detailed information about user's progress and what they should do next.
    """
    try:
        # Authorization check - only allow if the authenticated user is requesting their own status, or is admin
        if str(current_user.get("_id")) != user_id and not current_user.get("is_admin", False):
            raise HTTPException(status_code=403, detail="Not authorized to access this user's status.")
        
        # Get comprehensive user status
        status_data = await auth_service.get_user_comprehensive_status(user_id)
        
        if "error" in status_data:
            raise HTTPException(status_code=404, detail=status_data["error"])
        
        return status_data
        
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Error getting user status: {str(e)}")

@user_status.get("/user/exam-status/{user_id}", tags=["User Status"])
async def get_user_exam_status(
    user_id: str = Path(..., description="The user ID to get exam status for"),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Get user's exam status and determine which section they should be redirected to.
    Returns information about which section is ongoing or where they should start.
    """
    try:
        # Authorization check - only allow if the authenticated user is requesting their own status, or is admin
        if str(current_user.get("_id")) != user_id and not current_user.get("is_admin", False):
            raise HTTPException(status_code=403, detail="Not authorized to access this user's exam status.")
        
        # Get user exam status
        status_data = await auth_service.get_user_exam_status(user_id)
        
        if "error" in status_data:
            raise HTTPException(status_code=404, detail=status_data["error"])
        
        return status_data
        
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Error getting user exam status: {str(e)}")

@user_status.get("/user/progress/{user_id}", tags=["User Status"])
async def get_user_progress(
    user_id: str = Path(..., description="The user ID to get progress for"),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Get user's progress summary with percentage completion and current stage.
    """
    try:
        # Authorization check - only allow if the authenticated user is requesting their own progress, or is admin
        if str(current_user.get("_id")) != user_id and not current_user.get("is_admin", False):
            raise HTTPException(status_code=403, detail="Not authorized to access this user's progress.")
        
        # Get comprehensive user status
        status_data = await auth_service.get_user_comprehensive_status(user_id)
        
        if "error" in status_data:
            raise HTTPException(status_code=404, detail=status_data["error"])
        
        # Extract progress information
        progress_summary = {
            "user_id": user_id,
            "progress_percentage": status_data.get("progress_percentage", 0),
            "current_round": status_data.get("current_round", 1),
            "current_section": status_data.get("current_section", "aptitude"),
            "overall_status": status_data.get("overall_status", "in_progress"),
            "next_action": status_data.get("next_action", "start_aptitude"),
            "guidance": status_data.get("guidance", {})
        }
        
        return progress_summary
        
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Error getting user progress: {str(e)}")

@user_status.get("/user/round-status/{user_id}", tags=["User Status"])
async def get_user_round_status(
    user_id: str = Path(..., description="The user ID to get round status for"),
    current_user: dict = Depends(auth_service.get_current_user)
):
    """
    Get raw round status data from MongoDB.
    Returns exactly what's stored in the database for round_1, round_2, and round_3.
    """
    try:
        # Authorization check - only allow if the authenticated user is requesting their own status, or is admin
        if str(current_user.get("_id")) != user_id and not current_user.get("is_admin", False):
            raise HTTPException(status_code=403, detail="Not authorized to access this user's round status.")
        
        # Get raw round status from database
        from bson import ObjectId
        user = await client.ProctorLockExamNext.users.find_one({"_id": ObjectId(user_id)})
        
        if not user:
            raise HTTPException(status_code=404, detail="User not found")
        
        # Extract round data exactly as stored in MongoDB
        round_status = {
            "user_id": user_id,
            "round_1": user.get("round_1", None),
            "round_2": user.get("round_2", None),
            "round_3": user.get("round_3", None)
        }
        
        return round_status
        
    except HTTPException:
        raise
    except Exception as e:
        raise HTTPException(status_code=500, detail=f"Error getting user round status: {str(e)}") 