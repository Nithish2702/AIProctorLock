"""
Helper functions for exam slots management
Contains all business logic for exam rounds and slot operations
"""

import asyncio
import motor.motor_asyncio
import os
from datetime import datetime, timedelta
from typing import List, Dict, Any, Optional
from bson.objectid import ObjectId
from dotenv import load_dotenv

load_dotenv()

# Database connection
MONGO_URI = os.getenv("MONGO_URI")
client = motor.motor_asyncio.AsyncIOMotorClient(MONGO_URI)
db = client["ProctorLockExamNext"]
exam_rounds_collection = db["exam_rounds"]
users_collection = db["users"]


# ============================================================================
# EXAM ROUNDS MANAGEMENT HELPERS
# ============================================================================

async def create_exam_round_helper(round_data: dict) -> Dict[str, Any]:
    """Helper function to create exam round with slots"""
    try:
        # Validate required fields
        if not round_data.get("round_name") or not round_data.get("exam_slots"):
            raise ValueError("Round name and exam slots are required")
        
        # Validate each slot
        for slot in round_data["exam_slots"]:
            # Validate date format
            try:
                datetime.strptime(slot["date"], "%Y-%m-%d")
            except ValueError:
                raise ValueError(f"Invalid date format for slot {slot['slot_id']}. Use YYYY-MM-DD")
            
            # Validate time format
            try:
                datetime.strptime(slot["time"], "%H:%M:%S")
            except ValueError:
                raise ValueError(f"Invalid time format for slot {slot['slot_id']}. Use HH:MM:SS")
            
            # Validate available seats
            if slot["availableSeats"] < 0:
                raise ValueError(f"Available seats must be a positive integer for slot {slot['slot_id']}")
        
        # For Round 1, check if slot with same date and time already exists
        if round_data["round_name"] == "Round-1":
            # Check if any slot with the same date and time already exists
            for new_slot in round_data["exam_slots"]:
                existing_slot = await exam_rounds_collection.find_one({
                    "round_name": "Round-1",
                    "exam_slots": {
                        "$elemMatch": {
                            "date": new_slot["date"],
                            "time": new_slot["time"]
                        }
                    }
                })
                if existing_slot:
                    raise ValueError(f"Slot with date {new_slot['date']} and time {new_slot['time']} already exists in Round-1")
        else:
            # For other rounds, check if round already exists
            existing_round = await exam_rounds_collection.find_one({"round_name": round_data["round_name"]})
            if existing_round:
                raise ValueError(f"Round '{round_data['round_name']}' already exists")
        
        # For Round 1, append to existing round or create new one
        if round_data["round_name"] == "Round-1":
            existing_round = await exam_rounds_collection.find_one({"round_name": "Round-1"})
            if existing_round:
                # Append new slots to existing Round-1
                result = await exam_rounds_collection.update_one(
                    {"round_name": "Round-1"},
                    {
                        "$push": {"exam_slots": {"$each": round_data["exam_slots"]}},
                        "$set": {"updated_at": datetime.utcnow()}
                    }
                )
                return {
                    "round_id": str(existing_round["_id"]),
                    "round_name": round_data["round_name"],
                    "total_slots": len(round_data["exam_slots"]),
                    "message": "Slots added to existing Round-1"
                }
            else:
                # Create new Round-1 with slots
                round_dict = round_data.copy()
                round_dict["created_at"] = datetime.utcnow()
                round_dict["updated_at"] = datetime.utcnow()
                result = await exam_rounds_collection.insert_one(round_dict)
                return {
                    "round_id": str(result.inserted_id),
                    "round_name": round_data["round_name"],
                    "total_slots": len(round_data["exam_slots"])
                }
        else:
            # For other rounds, create new round
            round_dict = round_data.copy()
            round_dict["created_at"] = datetime.utcnow()
            round_dict["updated_at"] = datetime.utcnow()
            result = await exam_rounds_collection.insert_one(round_dict)
            return {
                "round_id": str(result.inserted_id),
                "round_name": round_data["round_name"],
                "total_slots": len(round_data["exam_slots"])
            }
        
    except Exception as e:
        raise Exception(f"Failed to create exam round: {str(e)}")

async def get_exam_rounds_helper(round_name: Optional[str] = None) -> Dict[str, Any]:
    """Helper function to get exam rounds"""
    try:
        if round_name:
            # Get specific round
            round_data = await exam_rounds_collection.find_one({"round_name": round_name})
            if not round_data:
                raise ValueError(f"Round '{round_name}' not found")
            
            # Calculate available seats for each slot
            for slot in round_data["exam_slots"]:
                registered_count = len(slot.get("registered_users", []))
                slot["availableSeats"] = max(0, slot["availableSeats"] - registered_count)
            
            return {
                "round_name": round_data["round_name"],
                "exam_slots": round_data["exam_slots"],
                "total_slots": len(round_data["exam_slots"])
            }
        else:
            # Get all rounds
            rounds = await exam_rounds_collection.find().to_list(length=None)
            
            # Calculate available seats for each round
            for round_data in rounds:
                for slot in round_data["exam_slots"]:
                    registered_count = len(slot.get("registered_users", []))
                    slot["availableSeats"] = max(0, slot["availableSeats"] - registered_count)
            
            return {
                "rounds": rounds,
                "total_rounds": len(rounds)
            }
        
    except Exception as e:
        raise Exception(f"Failed to get exam rounds: {str(e)}")

async def update_exam_round_helper(round_name: str, round_data: dict) -> Dict[str, Any]:
    """Helper function to update exam round and sync user exam_slot data"""
    try:
        # Validate required fields
        if "exam_slots" not in round_data:
            raise ValueError("Exam slots are required")
        
        if not isinstance(round_data["exam_slots"], list):
            raise ValueError("Exam slots must be a list")
        
        # Validate each slot
        for slot in round_data["exam_slots"]:
            required_fields = ["slot_id", "date", "time", "availableSeats"]
            for field in required_fields:
                if field not in slot:
                    raise ValueError(f"Slot missing required field: {field}")
            
            # Validate date format
            try:
                datetime.strptime(slot["date"], "%Y-%m-%d")
            except ValueError:
                raise ValueError(f"Invalid date format for slot {slot['slot_id']}. Use YYYY-MM-DD")
            
            # Validate time format
            try:
                datetime.strptime(slot["time"], "%H:%M:%S")
            except ValueError:
                raise ValueError(f"Invalid time format for slot {slot['slot_id']}. Use HH:MM:SS")
            
            # Validate available seats
            if not isinstance(slot["availableSeats"], int) or slot["availableSeats"] < 0:
                raise ValueError(f"Available seats must be a positive integer for slot {slot['slot_id']}")
        
        # Check if round exists
        existing_round = await exam_rounds_collection.find_one({"round_name": round_name})
        if not existing_round:
            raise ValueError(f"Round '{round_name}' not found")
        
        # Create mapping of old slot times to new slot times for user updates
        old_slot_times = {}
        new_slot_times = {}
        
        # Build mapping from existing slots
        for slot in existing_round.get("exam_slots", []):
            old_slot_datetime = f"{slot['date']} {slot['time']}"
            old_slot_times[slot['slot_id']] = old_slot_datetime
        
        # Build mapping from new slots
        for slot in round_data["exam_slots"]:
            new_slot_datetime = f"{slot['date']} {slot['time']}"
            new_slot_times[slot['slot_id']] = new_slot_datetime
        
        # Update the round
        update_data = {
            "exam_slots": round_data["exam_slots"],
            "updated_at": datetime.utcnow()
        }
        
        result = await exam_rounds_collection.update_one(
            {"round_name": round_name},
            {"$set": update_data}
        )
        
        if result.modified_count == 0:
            raise Exception("Failed to update exam round")
        
        # Sync user exam_slot data for changed slots
        updated_users = 0
        for slot_id, new_datetime in new_slot_times.items():
            old_datetime = old_slot_times.get(slot_id)
            
            # If slot time changed, update all users registered for this slot
            if old_datetime and old_datetime != new_datetime:
                # Find the slot in new data to get registered users
                slot_users = []
                for slot in round_data["exam_slots"]:
                    if slot["slot_id"] == slot_id:
                        slot_users = slot.get("registered_users", [])
                        break
                
                # Update exam_slot for all registered users
                if slot_users:
                    user_update_result = await users_collection.update_many(
                        {"_id": {"$in": [ObjectId(user_id) for user_id in slot_users]}},
                        {"$set": {"exam_slot": new_datetime}}
                    )
                    updated_users += user_update_result.modified_count
                    print(f"Updated {user_update_result.modified_count} users for slot {slot_id}: {old_datetime} -> {new_datetime}")
        
        return {
            "round_name": round_name,
            "total_slots": len(round_data["exam_slots"]),
            "users_updated": updated_users
        }
        
    except Exception as e:
        raise Exception(f"Failed to update exam round: {str(e)}")

async def delete_exam_round_helper(round_name: str) -> Dict[str, Any]:
    """Helper function to delete exam round"""
    try:
        # Check if round exists
        existing_round = await exam_rounds_collection.find_one({"round_name": round_name})
        if not existing_round:
            raise ValueError(f"Round '{round_name}' not found")
        
        # Delete the round
        result = await exam_rounds_collection.delete_one({"round_name": round_name})
        
        if result.deleted_count == 0:
            raise Exception("Failed to delete exam round")
        
        return {
            "round_name": round_name
        }
        
    except Exception as e:
        raise Exception(f"Failed to delete exam round: {str(e)}")

# ============================================================================
# SLOT REGISTRATION HELPERS
# ============================================================================

async def register_user_for_slot_helper(round_name: str, slot_id: str, user_id: str) -> Dict[str, Any]:
    """Helper function to register a user for a specific exam slot"""
    try:
        # Validate user exists
        user = await users_collection.find_one({"_id": ObjectId(user_id)})
        if not user:
            raise ValueError("User not found")
        
        # Get the round
        round_data = await exam_rounds_collection.find_one({"round_name": round_name})
        if not round_data:
            raise ValueError(f"Round '{round_name}' not found")
        
        # Find the specific slot
        slot_found = False
        slot_datetime = None
        for slot in round_data["exam_slots"]:
            if slot["slot_id"] == slot_id:
                slot_found = True
                slot_datetime = f"{slot['date']} {slot['time']}"
                
                # Check if user is already registered
                if user_id in slot.get("registered_users", []):
                    raise ValueError("User is already registered for this slot")
                
                # Check if slot has available seats
                registered_count = len(slot.get("registered_users", []))
                if registered_count >= slot["availableSeats"]:
                    raise ValueError("No available seats for this slot")
                
                # Add user to registered_users array
                if "registered_users" not in slot:
                    slot["registered_users"] = []
                slot["registered_users"].append(user_id)
                break
        
        if not slot_found:
            raise ValueError(f"Slot '{slot_id}' not found in round '{round_name}'")
        
        # Update the round in database
        result = await exam_rounds_collection.update_one(
            {"round_name": round_name},
            {"$set": {"exam_slots": round_data["exam_slots"], "updated_at": datetime.utcnow()}}
        )
        
        if result.modified_count == 0:
            raise Exception("Failed to register user for slot")
        
        # Update user's exam_slot field
        await users_collection.update_one(
            {"_id": ObjectId(user_id)},
            {"$set": {"exam_slot": slot_datetime}}
        )
        
        return {
            "user_id": user_id,
            "round_name": round_name,
            "slot_id": slot_id,
            "exam_slot": slot_datetime
        }
        
    except Exception as e:
        raise Exception(f"Failed to register user for slot: {str(e)}")

async def unregister_user_from_slot_helper(round_name: str, slot_id: str, user_id: str) -> Dict[str, Any]:
    """Helper function to unregister a user from a specific exam slot"""
    try:
        # Get the round
        round_data = await exam_rounds_collection.find_one({"round_name": round_name})
        if not round_data:
            raise ValueError(f"Round '{round_name}' not found")
        
        # Find the specific slot
        slot_found = False
        for slot in round_data["exam_slots"]:
            if slot["slot_id"] == slot_id:
                slot_found = True
                
                # Check if user is registered
                if user_id not in slot.get("registered_users", []):
                    raise ValueError("User is not registered for this slot")
                
                # Remove user from registered_users array
                slot["registered_users"].remove(user_id)
                break
        
        if not slot_found:
            raise ValueError(f"Slot '{slot_id}' not found in round '{round_name}'")
        
        # Update the round in database
        result = await exam_rounds_collection.update_one(
            {"round_name": round_name},
            {"$set": {"exam_slots": round_data["exam_slots"], "updated_at": datetime.utcnow()}}
        )
        
        if result.modified_count == 0:
            raise Exception("Failed to unregister user from slot")
        
        # Clear user's exam_slot field
        await users_collection.update_one(
            {"_id": ObjectId(user_id)},
            {"$unset": {"exam_slot": ""}}
        )
        
        return {
            "user_id": user_id,
            "round_name": round_name,
            "slot_id": slot_id
        }
        
    except Exception as e:
        raise Exception(f"Failed to unregister user from slot: {str(e)}")

async def get_slot_registered_users_helper(round_name: str, slot_id: str) -> Dict[str, Any]:
    """Helper function to get all users registered for a specific slot"""
    try:
        # Get the round
        round_data = await exam_rounds_collection.find_one({"round_name": round_name})
        if not round_data:
            raise ValueError(f"Round '{round_name}' not found")
        
        # Find the specific slot
        slot_found = False
        registered_users = []
        for slot in round_data["exam_slots"]:
            if slot["slot_id"] == slot_id:
                slot_found = True
                registered_users = slot.get("registered_users", [])
                break
        
        if not slot_found:
            raise ValueError(f"Slot '{slot_id}' not found in round '{round_name}'")
        
        # Get user details for registered users
        users_data = []
        for user_id in registered_users:
            user = await users_collection.find_one({"_id": ObjectId(user_id)})
            if user:
                users_data.append({
                    "user_id": user_id,
                    "name": user.get('name', ''),
                    "email": user.get('email', ''),
                    "contact": user.get('phone', ''),
                    "exam_slot": user.get('exam_slot', '')
                })
        
        return {
            "round_name": round_name,
            "slot_id": slot_id,
            "registered_users": users_data,
            "total_registered": len(users_data)
        }
        
    except Exception as e:
        raise Exception(f"Failed to get slot registered users: {str(e)}")

async def get_flattened_exam_slots_helper() -> Dict[str, Any]:
    """Helper function to get all exam slots flattened for dropdown use"""
    try:
        # Get all rounds
        rounds = await exam_rounds_collection.find().to_list(length=None)
        
        flattened_slots = []
        
        for round_data in rounds:
            for slot in round_data["exam_slots"]:
                registered_count = len(slot.get("registered_users", []))
                available_seats = max(0, slot["availableSeats"] - registered_count)
                
                # Only include slots with available seats
                if available_seats > 0:
                    flattened_slots.append({
                        "date": slot["date"],
                        "time": slot["time"],
                        "available_seats": available_seats,
                        "slot_datetime": f"{slot['date']} {slot['time']}",
                        "round_name": round_data["round_name"],
                        "slot_id": slot["slot_id"]
                    })
        
        return {
            "available_slots": flattened_slots,
            "total_slots": len(flattened_slots)
        }
        
    except Exception as e:
        raise Exception(f"Failed to get flattened exam slots: {str(e)}")

# ============================================================================
# SAMPLE DATA CREATION HELPERS
# ============================================================================

async def create_sample_exam_rounds_helper() -> Dict[str, Any]:
    """Helper function to create sample exam rounds with slots"""
    try:
        print("Creating sample exam rounds...")
        
        # Sample data for Round 1
        round_1_data = {
            "round_name": "Round-1",
            "exam_slots": [
                {
                    "slot_id": "slot1",
                    "date": "2025-01-20",
                    "time": "09:00:00",
                    "availableSeats": 50
                },
                {
                    "slot_id": "slot2",
                    "date": "2025-01-20",
                    "time": "14:00:00",
                    "availableSeats": 40
                },
                {
                    "slot_id": "slot3",
                    "date": "2025-01-21",
                    "time": "10:00:00",
                    "availableSeats": 35
                }
            ],
            "created_at": datetime.utcnow(),
            "updated_at": datetime.utcnow()
        }
        
        # Sample data for Round 2
        round_2_data = {
            "round_name": "Round-2",
            "exam_slots": [
                {
                    "slot_id": "slot1",
                    "date": "2025-01-25",
                    "time": "09:00:00",
                    "availableSeats": 30
                },
                {
                    "slot_id": "slot2",
                    "date": "2025-01-25",
                    "time": "15:00:00",
                    "availableSeats": 25
                }
            ],
            "created_at": datetime.utcnow(),
            "updated_at": datetime.utcnow()
        }
        
        # Sample data for Round 3
        round_3_data = {
            "round_name": "Round-3",
            "exam_slots": [
                {
                    "slot_id": "slot1",
                    "date": "2025-01-30",
                    "time": "10:00:00",
                    "availableSeats": 20
                },
                {
                    "slot_id": "slot2",
                    "date": "2025-01-30",
                    "time": "16:00:00",
                    "availableSeats": 15
                }
            ],
            "created_at": datetime.utcnow(),
            "updated_at": datetime.utcnow()
        }
        
        # Insert sample data
        rounds_data = [round_1_data, round_2_data, round_3_data]
        created_rounds = 0
        
        for round_data in rounds_data:
            # Check if round already exists
            existing = await exam_rounds_collection.find_one({"round_name": round_data["round_name"]})
            if existing:
                print(f"Round {round_data['round_name']} already exists, skipping...")
                continue
            
            result = await exam_rounds_collection.insert_one(round_data)
            print(f"Created {round_data['round_name']} with {len(round_data['exam_slots'])} slots")
            created_rounds += 1
        
        # Show created data
        total_rounds = await exam_rounds_collection.count_documents({})
        
        return {
            "created_rounds": created_rounds,
            "total_rounds": total_rounds
        }
        
    except Exception as e:
        raise Exception(f"Failed to create sample data: {str(e)}")
