"""
FastAPI routes for exam slots management
Uses helper functions from exam_slot_helper.py for business logic
"""

from fastapi import APIRouter, HTTPException, Query, Body, Path
from fastapi.responses import JSONResponse
from datetime import datetime
from typing import List, Optional
from bson.objectid import ObjectId
import motor.motor_asyncio
import os
import sys
from dotenv import load_dotenv

# Add current directory to Python path for imports
current_dir = os.path.dirname(os.path.abspath(__file__))
if current_dir not in sys.path:
    sys.path.insert(0, current_dir)

from exam_models import ExamSlotModel, RoundRegistrationModel, Round1RegistrationModel
from r1_exam_slot_helper import (
    create_exam_round_helper,
    get_exam_rounds_helper,
    update_exam_round_helper,
    delete_exam_round_helper,
    register_user_for_slot_helper,
    unregister_user_from_slot_helper,
    get_slot_registered_users_helper,
    get_flattened_exam_slots_helper,
    create_sample_exam_rounds_helper,

)

load_dotenv()

r1_exam_slot = APIRouter()

# ============================================================================
# EXAM ROUNDS MANAGEMENT ROUTES
# ============================================================================

@r1_exam_slot.post("/round-1/exam-rounds", tags=["Exam Slots - Round Management"])
async def create_exam_round(round_data: Round1RegistrationModel):
    """
    Create exam round with slots using simple schema
    
    **Example Request Body:**
    ```json
    {
        "slot_id": "slot1",
        "date": "2025-07-20",
        "time": "09:00:00",
        "availableSeats": 50
    }
    ```
    
    **Example Response:**
    ```json
    {
        "message": "Exam round created successfully",
        "round_id": "507f1f77bcf86cd799439011",
        "round_name": "Round-1",
        "total_slots": 1
    }
    ```
    """
    try:
        # Create slot data
        slot_data = {
            "slot_id": round_data.slot_id,
            "date": round_data.date,
            "time": round_data.time,
            "availableSeats": round_data.availableSeats
        }
        
        # Create round data
        exam_round_data = {
            "round_name": "Round-1", # Automatically assign "Round-1"
            "exam_slots": [slot_data],
            "created_at": datetime.utcnow(),
            "updated_at": datetime.utcnow()
        }
        
        result = await create_exam_round_helper(exam_round_data)
        return JSONResponse(
            status_code=201,
            content={
                "message": f"Exam round created successfully",
                **result
            }
        )
    except ValueError as e:
        raise HTTPException(status_code=400, detail=str(e))
    except Exception as e:
        raise HTTPException(status_code=500, detail=str(e))

@r1_exam_slot.get("/round-1/exam-rounds", tags=["Exam Slots - Round Management"])
async def get_exam_rounds(round_name: str = Query(None)):
    """
    Get exam rounds - optionally filter by round name
    
    **Example Request:**
    ```
    GET /round-1/exam-rounds
    GET /round-1/exam-rounds?round_name=Round-1
    ```
    
    **Example Response:**
    ```json
    {
        "round_name": "Round-1",
        "exam_slots": [
            {
                "slot_id": "slot1",
                "date": "2025-07-20",
                "time": "09:00:00",
                "availableSeats": 45
            },
            {
                "slot_id": "slot2",
                "date": "2025-07-20",
                "time": "14:00:00",
                "availableSeats": 40
            }
        ],
        "total_slots": 2
    }
    ```
    """
    try:
        result = await get_exam_rounds_helper(round_name)
        return JSONResponse(status_code=200, content=result)
    except ValueError as e:
        raise HTTPException(status_code=404, detail=str(e))
    except Exception as e:
        raise HTTPException(status_code=500, detail=str(e))

@r1_exam_slot.put("/round-1/exam-rounds", tags=["Exam Slots - Round Management"])
async def update_exam_round(round_data: dict):
    """
    Update exam round and sync user exam_slot data
    
    **Example Request Body:**
    ```json
    {
        "exam_slots": [
            {
                "slot_id": "slot1",
                "date": "2025-07-20",
                "time": "10:00:00",
                "availableSeats": 50
            },
            {
                "slot_id": "slot2",
                "date": "2025-07-20",
                "time": "15:00:00",
                "availableSeats": 45
            }
        ]
    }
    ```
    
    **Example Response:**
    ```json
    {
        "message": "Exam round updated successfully",
        "round_name": "Round-1",
        "total_slots": 2,
        "users_updated": 5
    }
    ```
    """
    try:
        result = await update_exam_round_helper("Round-1", round_data)
        return JSONResponse(
            status_code=200,
            content={
                "message": f"Exam round updated successfully",
                **result
            }
        )
    except ValueError as e:
        raise HTTPException(status_code=400, detail=str(e))
    except Exception as e:
        raise HTTPException(status_code=500, detail=str(e))

@r1_exam_slot.delete("/round-1/exam-rounds", tags=["Exam Slots - Round Management"])
async def delete_exam_round():
    """
    Delete exam round
    
    **Example Request:**
    ```
    DELETE /round-1/exam-rounds
    ```
    
    **Example Response:**
    ```json
    {
        "message": "Exam round deleted successfully",
        "round_name": "Round-1",
        "total_slots": 2
    }
    ```
    """
    try:
        result = await delete_exam_round_helper("Round-1")
        return JSONResponse(
            status_code=200,
            content={
                "message": f"Exam round deleted successfully",
                **result
            }
        )
    except ValueError as e:
        raise HTTPException(status_code=404, detail=str(e))
    except Exception as e:
        raise HTTPException(status_code=500, detail=str(e))

# ============================================================================
# ROUND REGISTRATION ROUTES
# ============================================================================

@r1_exam_slot.post("/round-1/register", tags=["Round 1 Registration"])
async def register_round1_slot(registration: Round1RegistrationModel):
    """
    Register a slot for Round 1 with the specified details
    
    **Example Request Body:**
    ```json
    {
        "slot_id": "slot1",
        "date": "2025-07-20",
        "time": "09:00:00",
        "availableSeats": 50
    }
    ```
    
    **Example Response:**
    ```json
    {
        "message": "Round 1 slot registered successfully",
        "round_id": "507f1f77bcf86cd799439011",
        "round_name": "Round-1",
        "total_slots": 1
    }
    ```
    """
    try:
        # Create slot data
        slot_data = {
            "slot_id": registration.slot_id,
            "date": registration.date,
            "time": registration.time,
            "availableSeats": registration.availableSeats
        }
        
        # Create round data
        round_data = {
            "round_name": "Round-1", # Automatically assign "Round-1"
            "exam_slots": [slot_data],
            "created_at": datetime.utcnow(),
            "updated_at": datetime.utcnow()
        }
        
        result = await create_exam_round_helper(round_data)
        return JSONResponse(
            status_code=201,
            content={
                "message": "Round 1 slot registered successfully",
                **result
            }
        )
    except ValueError as e:
        raise HTTPException(status_code=400, detail=str(e))
    except Exception as e:
        raise HTTPException(status_code=500, detail=str(e))

# ============================================================================
# SLOT REGISTRATION ROUTES
# ============================================================================

@r1_exam_slot.post("/round-1/exam-rounds/slots/{slot_id}/register", tags=["Exam Slots - Registration"])
async def register_user_for_slot(
    slot_id: str = Path(..., description="Slot ID"),
    user_id: str = Body(..., embed=True)
):
    """
    Register a user for a specific exam slot
    
    **Example Request:**
    ```
    POST /round-1/exam-rounds/slots/slot1/register
    Body: "507f1f77bcf86cd799439011"
    ```
    
    **Example Response:**
    ```json
    {
        "message": "User registered successfully for exam slot",
        "round_name": "Round-1",
        "slot_id": "slot1",
        "user_id": "507f1f77bcf86cd799439011",
        "registration_date": "2025-01-17T10:30:00Z"
    }
    ```
    """
    try:
        result = await register_user_for_slot_helper("Round-1", slot_id, user_id)
        return JSONResponse(
            status_code=200,
            content={
                "message": "User registered successfully for exam slot",
                **result
            }
        )
    except ValueError as e:
        raise HTTPException(status_code=400, detail=str(e))
    except Exception as e:
        raise HTTPException(status_code=500, detail=str(e))

@r1_exam_slot.delete("/round-1/exam-rounds/slots/{slot_id}/unregister", tags=["Exam Slots - Registration"])
async def unregister_user_from_slot(
    slot_id: str = Path(..., description="Slot ID"),
    user_id: str = Body(..., embed=True)
):
    """
    Unregister a user from a specific exam slot
    
    **Example Request:**
    ```
    DELETE /round-1/exam-rounds/slots/slot1/unregister
    Body: "507f1f77bcf86cd799439011"
    ```
    
    **Example Response:**
    ```json
    {
        "message": "User unregistered successfully from exam slot",
        "round_name": "Round-1",
        "slot_id": "slot1",
        "user_id": "507f1f77bcf86cd799439011"
    }
    ```
    """
    try:
        result = await unregister_user_from_slot_helper("Round-1", slot_id, user_id)
        return JSONResponse(
            status_code=200,
            content={
                "message": "User unregistered successfully from exam slot",
                **result
            }
        )
    except ValueError as e:
        raise HTTPException(status_code=400, detail=str(e))
    except Exception as e:
        raise HTTPException(status_code=500, detail=str(e))

@r1_exam_slot.get("/round-1/exam-rounds/slots/{slot_id}/users", tags=["Exam Slots - Registration"])
async def get_slot_registered_users(
    slot_id: str = Path(..., description="Slot ID")
):
    """
    Get all users registered for a specific slot
    
    **Example Request:**
    ```
    GET /round-1/exam-rounds/slots/slot1/users
    ```
    
    **Example Response:**
    ```json
    {
        "round_name": "Round-1",
        "slot_id": "slot1",
        "registered_users": [
            {
                "user_id": "507f1f77bcf86cd799439011",
                "name": "John Doe",
                "email": "john@example.com",
                "contact": "1234567890",
                "exam_slot": "2025-07-20 09:00:00"
            }
        ],
        "total_registered": 1
    }
    ```
    """
    try:
        result = await get_slot_registered_users_helper("Round-1", slot_id)
        return JSONResponse(status_code=200, content=result)
    except ValueError as e:
        raise HTTPException(status_code=404, detail=str(e))
    except Exception as e:
        raise HTTPException(status_code=500, detail=str(e))

@r1_exam_slot.get("/round-1/exam-rounds/flattened", tags=["Exam Slots - Round Management"])
async def get_flattened_exam_slots():
    """
    Get all exam slots flattened for dropdown use
    
    **Example Request:**
    ```
    GET /round-1/exam-rounds/flattened
    ```
    
    **Example Response:**
    ```json
    {
        "available_slots": [
            {
                "date": "2025-07-20",
                "time": "09:00:00",
                "available_seats": 45,
                "slot_datetime": "2025-07-20 09:00:00",
                "round_name": "Round-1",
                "slot_id": "slot1"
            },
            {
                "date": "2025-07-20",
                "time": "14:00:00",
                "available_seats": 40,
                "slot_datetime": "2025-07-20 14:00:00",
                "round_name": "Round-1",
                "slot_id": "slot2"
            }
        ],
        "total_slots": 2
    }
    ```
    """
    try:
        result = await get_flattened_exam_slots_helper()
        return JSONResponse(status_code=200, content=result)
    except Exception as e:
        raise HTTPException(status_code=500, detail=str(e))




