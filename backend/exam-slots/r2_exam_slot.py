"""
FastAPI routes for Round 2 exam slots management
Uses direct database operations for business logic
"""

from fastapi import APIRouter, HTTPException, Body, Path
from fastapi.responses import JSONResponse
from datetime import datetime
from typing import List, Optional
from bson.objectid import ObjectId
import motor.motor_asyncio
import os
import sys
from dotenv import load_dotenv
import random

# Add current directory to Python path for imports
current_dir = os.path.dirname(os.path.abspath(__file__))
if current_dir not in sys.path:
    sys.path.insert(0, current_dir)

from exam_models import ExamSlotModel, RoundRegistrationModel

load_dotenv()

# Database connection
MONGO_URI = os.getenv("MONGO_URI")
client = motor.motor_asyncio.AsyncIOMotorClient(MONGO_URI)
db = client["ProctorLockExamNext"]
exam_rounds_collection = db["exam_rounds"]
users_collection = db["users"]

r2_exam_slot = APIRouter()

ROUND2_NAME = "Round-2"

# ============================================================================
# VALIDATION FUNCTIONS
# ============================================================================

def validate_slot_data(slot_data: dict, slot_id: str = "unknown"):
    """Validate slot data with consistent date/time format"""
    # Validate date format
    try:
        datetime.strptime(slot_data["date"], "%Y-%m-%d")
    except ValueError:
        raise HTTPException(status_code=400, detail=f"Invalid date format for slot {slot_id}. Use YYYY-MM-DD")
    
    # Validate time format
    try:
        datetime.strptime(slot_data["time"], "%H:%M:%S")
    except ValueError:
        raise HTTPException(status_code=400, detail=f"Invalid time format for slot {slot_id}. Use HH:MM:SS")
    
    # Validate available seats
    if not isinstance(slot_data["availableSeats"], int) or slot_data["availableSeats"] < 0:
        raise HTTPException(status_code=400, detail=f"Available seats must be a positive integer for slot {slot_id}")

# ============================================================================
# CRUD FOR ROUND 2 SLOTS
# ============================================================================

@r2_exam_slot.post("/round2/slots", tags=["Round 2 Slots"])
async def create_round2_slot(slot: ExamSlotModel):
    """
    Create a new slot for Round 2
    
    **Example Request Body:**
    ```json
    {
        "slot_id": "slot1",
        "date": "2025-07-25",
        "time": "09:00:00",
        "availableSeats": 30
    }
    ```
    
    **Example Response:**
    ```json
    {
        "message": "Slot created",
        "slot_id": "slot1"
    }
    ```
    """
    # Validate slot data
    slot_data = slot.dict()
    validate_slot_data(slot_data, slot.slot_id)
    
    round2 = await exam_rounds_collection.find_one({"round_name": ROUND2_NAME})
    if not round2:
        # Create round2 if not exists
        round2 = {
            "round_name": ROUND2_NAME,
            "exam_slots": [],
            "created_at": datetime.utcnow(),
            "updated_at": datetime.utcnow()
        }
        await exam_rounds_collection.insert_one(round2)
        # Fetch the created round2
        round2 = await exam_rounds_collection.find_one({"round_name": ROUND2_NAME})
        if not round2:
            raise HTTPException(status_code=500, detail="Failed to create Round 2")
    # Check for duplicate slot_id
    for s in round2["exam_slots"]:
        if s["slot_id"] == slot.slot_id:
            raise HTTPException(status_code=400, detail="Slot ID already exists")
    
    # Check for duplicate date and time
    for s in round2["exam_slots"]:
        if s["date"] == slot.date and s["time"] == slot.time:
            raise HTTPException(status_code=400, detail=f"Slot with date {slot.date} and time {slot.time} already exists")
    
    # Create slot without registered users
    slot_data["registered_users"] = []  # Ensure no registered users initially
    
    round2["exam_slots"].append(slot_data)
    round2["updated_at"] = datetime.utcnow()
    await exam_rounds_collection.update_one({"round_name": ROUND2_NAME}, {"$set": {"exam_slots": round2["exam_slots"], "updated_at": round2["updated_at"]}})
    return {"message": "Slot created", "slot_id": slot.slot_id}

@r2_exam_slot.put("/round2/slots/{slot_id}", tags=["Round 2 Slots"])
async def update_round2_slot(slot_id: str, slot: ExamSlotModel):
    """
    Update a slot for Round 2 and sync user exam_slot data
    
    **Example Request:**
    ```
    PUT /round2/slots/slot1
    ```
    
    **Example Request Body:**
    ```json
    {
        "slot_id": "slot1",
        "date": "2025-07-25",
        "time": "10:00:00",
        "availableSeats": 35
    }
    ```
    
    **Example Response:**
    ```json
    {
        "message": "Slot updated",
        "slot_id": "slot1",
        "users_updated": 5
    }
    ```
    """
    # Validate slot data
    slot_data = slot.dict()
    validate_slot_data(slot_data, slot_id)
    
    round2 = await exam_rounds_collection.find_one({"round_name": ROUND2_NAME})
    if not round2:
        raise HTTPException(status_code=404, detail="Round 2 not found")
    
    # Find the existing slot to get old time and registered users
    old_slot = None
    old_datetime = None
    registered_users = []
    
    for s in round2["exam_slots"]:
        if s["slot_id"] == slot_id:
            old_slot = s
            old_datetime = f"{s['date']} {s['time']}"
            registered_users = s.get("registered_users", [])
            break
    
    if not old_slot:
        raise HTTPException(status_code=404, detail="Slot not found")
    
    # Check for duplicate date and time (excluding the current slot being updated)
    for s in round2["exam_slots"]:
        if s["slot_id"] != slot_id and s["date"] == slot.date and s["time"] == slot.time:
            raise HTTPException(status_code=400, detail=f"Slot with date {slot.date} and time {slot.time} already exists")
    
    # Create new slot data
    new_slot_data = slot_data
    new_slot_data["registered_users"] = registered_users  # Preserve registered users
    new_datetime = f"{slot.date} {slot.time}"
    
    # Update the slot
    updated = False
    for idx, s in enumerate(round2["exam_slots"]):
        if s["slot_id"] == slot_id:
            round2["exam_slots"][idx] = new_slot_data
            updated = True
            break
    
    if not updated:
        raise HTTPException(status_code=404, detail="Slot not found")
    
    round2["updated_at"] = datetime.utcnow()
    await exam_rounds_collection.update_one({"round_name": ROUND2_NAME}, {"$set": {"exam_slots": round2["exam_slots"], "updated_at": round2["updated_at"]}})
    
    # Sync user exam_slot and round2 data if time changed and there are registered users
    updated_users = 0
    if old_datetime != new_datetime and registered_users:
        # Prepare updated round2 slot details
        updated_round2_details = {
            "slotId": slot_id,
            "date": slot.date,
            "time": slot.time
        }
        
        user_update_result = await users_collection.update_many(
            {"_id": {"$in": [ObjectId(user_id) for user_id in registered_users]}},
            {"$set": {
                "exam_slot": new_datetime,
                "round2": updated_round2_details
            }}
        )
        updated_users = user_update_result.modified_count
        print(f"Updated {updated_users} users for Round 2 slot {slot_id}: {old_datetime} -> {new_datetime}")
    
    return {
        "message": "Slot updated", 
        "slot_id": slot_id,
        "users_updated": updated_users
    }

@r2_exam_slot.delete("/round2/slots/{slot_id}", tags=["Round 2 Slots"])
async def delete_round2_slot(slot_id: str):
    """
    Delete a slot for Round 2
    
    **Example Request:**
    ```
    DELETE /round2/slots/slot1
    ```
    
    **Example Response:**
    ```json
    {
        "message": "Slot deleted",
        "slot_id": "slot1"
    }
    ```
    """
    round2 = await exam_rounds_collection.find_one({"round_name": ROUND2_NAME})
    if not round2:
        raise HTTPException(status_code=404, detail="Round 2 not found")
    new_slots = [s for s in round2["exam_slots"] if s["slot_id"] != slot_id]
    if len(new_slots) == len(round2["exam_slots"]):
        raise HTTPException(status_code=404, detail="Slot not found")
    round2["exam_slots"] = new_slots
    round2["updated_at"] = datetime.utcnow()
    await exam_rounds_collection.update_one({"round_name": ROUND2_NAME}, {"$set": {"exam_slots": new_slots, "updated_at": round2["updated_at"]}})
    return {"message": "Slot deleted", "slot_id": slot_id}


# ============================================================================
# ASSIGNMENT ROUTES
# ============================================================================

@r2_exam_slot.post("/round2/assign-slots", tags=["Round 2 Slots"])
async def assign_users_to_round2_slots():
    """
    Assign all users who passed Round 1 to Round 2 slots randomly and evenly
    
    **Example Request:**
    ```
    POST /round2/assign-slots
    ```
    
    **Example Response:**
    ```json
    {
        "message": "Assigned 25 users to 3 slots"
    }
    ```
    """
    # 1. Get all users who passed Round 1
    passed_users = await users_collection.find({"round_1.status_overall": "pass"}).to_list(length=None)
    if not passed_users:
        raise HTTPException(status_code=404, detail="No users passed Round 1")
    user_ids = [str(u["_id"]) for u in passed_users]
    # 2. Get all Round 2 slots
    round2 = await exam_rounds_collection.find_one({"round_name": ROUND2_NAME})
    if not round2 or not round2["exam_slots"]:
        raise HTTPException(status_code=404, detail="No slots for Round 2")
    slots = round2["exam_slots"]
    # 3. Shuffle users and assign nearly equally
    random.shuffle(user_ids)
    slot_count = len(slots)
    for idx, user_id in enumerate(user_ids):
        slot_idx = idx % slot_count
        if "registered_users" not in slots[slot_idx]:
            slots[slot_idx]["registered_users"] = []
        slots[slot_idx]["registered_users"].append(user_id)
        # Update user doc with assigned slot info (same format as Round 1)
        slot_datetime = f"{slots[slot_idx]['date']} {slots[slot_idx]['time']}"
        round2_slot_details = {
            "slotId": slots[slot_idx]["slot_id"],
            "date": slots[slot_idx]["date"],
            "time": slots[slot_idx]["time"]
        }
        await users_collection.update_one(
            {"_id": ObjectId(user_id)}, 
            {"$set": {
                "round2": round2_slot_details,
                "exam_slot": slot_datetime
            }}
        )
    # 4. Save updated slots
    await exam_rounds_collection.update_one({"round_name": ROUND2_NAME}, {"$set": {"exam_slots": slots, "updated_at": datetime.utcnow()}})
    return {"message": f"Assigned {len(user_ids)} users to {slot_count} slots"} 