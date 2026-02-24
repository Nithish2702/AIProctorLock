import random
import logging
from datetime import datetime
from typing import Optional, Dict, Any
from bson import ObjectId
from motor.motor_asyncio import AsyncIOMotorClient
import os

# Import email service
from r1_email_service import email_service

# Configure logging
logging.basicConfig(level=logging.INFO)
logger = logging.getLogger(__name__)

# Database connection
MONGO_URI = os.getenv("MONGO_URI")
client = AsyncIOMotorClient(MONGO_URI)
db = client["ProctorLockExamNext"]
exam_rounds_collection = db["exam_rounds"]
users_collection = db["users"]

ROUND2_NAME = "Round-2"

async def assign_round2_slot_to_user(user_id: str) -> Optional[Dict[str, Any]]:
    """
    Assign a Round 2 slot to a specific user who passed Round 1
    
    Args:
        user_id: The user ID to assign a slot to
        
    Returns:
        Dict containing slot details if assignment successful, None otherwise
    """
    try:
        # Get user details
        user = await users_collection.find_one({"_id": ObjectId(user_id)})
        if not user:
            logger.error(f"User {user_id} not found")
            return None
        
        # Check if user already has a Round 2 slot assigned
        if user.get("round2"):
            logger.info(f"User {user_id} already has Round 2 slot assigned")
            return user.get("round2")
        
        # Get all available Round 2 slots
        round2 = await exam_rounds_collection.find_one({"round_name": ROUND2_NAME})
        if not round2 or not round2.get("exam_slots"):
            logger.error("No Round 2 slots available")
            return None
        
        slots = round2["exam_slots"]
        
        # Find slots with available seats
        available_slots = []
        for slot in slots:
            registered_users = slot.get("registered_users", [])
            if len(registered_users) < slot.get("availableSeats", 0):
                available_slots.append(slot)
        
        if not available_slots:
            logger.error("No available seats in Round 2 slots")
            return None
        
        # Randomly select an available slot
        selected_slot = random.choice(available_slots)
        
        # Add user to the slot's registered users
        if "registered_users" not in selected_slot:
            selected_slot["registered_users"] = []
        selected_slot["registered_users"].append(user_id)
        
        # Update the slot in the database
        slot_updated = False
        for idx, slot in enumerate(round2["exam_slots"]):
            if slot["slot_id"] == selected_slot["slot_id"]:
                round2["exam_slots"][idx] = selected_slot
                slot_updated = True
                break
        
        if not slot_updated:
            logger.error(f"Failed to update slot {selected_slot['slot_id']}")
            return None
        
        # Update the round2 document
        await exam_rounds_collection.update_one(
            {"round_name": ROUND2_NAME},
            {"$set": {"exam_slots": round2["exam_slots"], "updated_at": datetime.utcnow()}}
        )
        
        # Prepare slot details for user document
        slot_datetime = f"{selected_slot['date']} {selected_slot['time']}"
        round2_slot_details = {
            "slotId": selected_slot["slot_id"],
            "date": selected_slot["date"],
            "time": selected_slot["time"]
        }
        
        # Update user document with Round 2 slot assignment
        await users_collection.update_one(
            {"_id": ObjectId(user_id)},
            {"$set": {
                "round2": round2_slot_details,
                "exam_slot": slot_datetime
            }}
        )
        
        logger.info(f"Successfully assigned Round 2 slot {selected_slot['slot_id']} to user {user_id}")
        
        return round2_slot_details
        
    except Exception as e:
        logger.error(f"Error assigning Round 2 slot to user {user_id}: {str(e)}")
        return None

async def process_round1_completion(user_id: str, round1_status: str) -> Dict[str, Any]:
    """
    Process Round 1 completion and handle Round 2 assignment if user passes
    
    Args:
        user_id: The user ID
        round1_status: The overall Round 1 status ("pass" or "fail")
        
    Returns:
        Dict containing the result of the processing
    """
    try:
        # Get user details
        user = await users_collection.find_one({"_id": ObjectId(user_id)})
        if not user:
            return {"success": False, "error": "User not found"}
        
        user_email = user.get("email")
        # Check if name is stored as 'name' field (single field) or 'firstName' + 'lastName' (separate fields)
        if user.get("name"):
            user_name = user.get("name")
        else:
            user_name = f"{user.get('firstName', '')} {user.get('lastName', '')}".strip()
        
        result = {
            "success": True,
            "user_id": user_id,
            "round1_status": round1_status,
            "round2_assigned": False,
            "email_sent": False
        }
        
        if round1_status == "pass":
            # Assign Round 2 slot
            slot_details = await assign_round2_slot_to_user(user_id)
            
            if slot_details:
                result["round2_assigned"] = True
                result["slot_details"] = slot_details
                
                # Send email notification
                if user_email and user_name:
                    email_sent = email_service.send_round2_assignment_email(
                        user_email=user_email,
                        user_name=user_name,
                        slot_date=slot_details["date"],
                        slot_time=slot_details["time"],
                        slot_id=slot_details["slotId"]
                    )
                    result["email_sent"] = email_sent
                    
                    if email_sent:
                        logger.info(f"Round 2 assignment email sent to {user_email}")
                    else:
                        logger.warning(f"Failed to send Round 2 assignment email to {user_email}")
                else:
                    logger.warning(f"User {user_id} missing email or name for notification")
            else:
                result["error"] = "Failed to assign Round 2 slot"
                logger.error(f"Failed to assign Round 2 slot to user {user_id}")
        
        else:  # round1_status == "fail"
            # Send failure notification email
            if user_email and user_name:
                email_sent = email_service.send_round1_failed_email(
                    user_email=user_email,
                    user_name=user_name
                )
                result["email_sent"] = email_sent
                
                if email_sent:
                    logger.info(f"Round 1 failure email sent to {user_email}")
                else:
                    logger.warning(f"Failed to send Round 1 failure email to {user_email}")
            else:
                logger.warning(f"User {user_id} missing email or name for notification")
        
        return result
        
    except Exception as e:
        logger.error(f"Error processing Round 1 completion for user {user_id}: {str(e)}")
        return {"success": False, "error": str(e)}

async def get_available_round2_slots() -> list:
    """
    Get all available Round 2 slots with their current occupancy
    
    Returns:
        List of available slots with occupancy information
    """
    try:
        round2 = await exam_rounds_collection.find_one({"round_name": ROUND2_NAME})
        if not round2 or not round2.get("exam_slots"):
            return []
        
        available_slots = []
        for slot in round2["exam_slots"]:
            registered_users = slot.get("registered_users", [])
            available_seats = slot.get("availableSeats", 0)
            occupied_seats = len(registered_users)
            
            available_slots.append({
                "slot_id": slot["slot_id"],
                "date": slot["date"],
                "time": slot["time"],
                "total_seats": available_seats,
                "occupied_seats": occupied_seats,
                "available_seats": max(0, available_seats - occupied_seats),
                "is_available": occupied_seats < available_seats
            })
        
        return available_slots
        
    except Exception as e:
        logger.error(f"Error getting available Round 2 slots: {str(e)}")
        return [] 