import os
import base64
import asyncio
import cv2
import numpy as np
from fastapi import APIRouter, WebSocket, WebSocketDisconnect
from bson import ObjectId
from motor.motor_asyncio import AsyncIOMotorClient
from functions import ProctoringAnalyzer, VoiceMonitor
import logging

logging.basicConfig(level=logging.INFO)
logger = logging.getLogger(__name__)

websocket_router = APIRouter()

MONGO_URI = os.getenv("MONGO_URI")
client = AsyncIOMotorClient(MONGO_URI)
db = client["ProctorLockExamNext"]
users_collection = db["users"]

# Helper to validate user id
async def validate_user(user_id):
    try:
        user = await users_collection.find_one({"_id": ObjectId(user_id)})
        return user is not None
    except Exception:
        return False

@websocket_router.websocket("/ws/proctor/{user_id}")
async def proctor_route(websocket: WebSocket, user_id: str):
    # Validate user before accepting the connection
    logger.info(f"Received connection request for user: {user_id}")
    if not await validate_user(user_id):
        await websocket.close(code=4001)  # custom close code for invalid user
        return

    logger.info(f"User {user_id} validated, accepting connection")
    await websocket.accept()
    analyzer = ProctoringAnalyzer()
    
    # Initialize round-specific violation counts
    round_violation_counts = {
        "round_1": 0,
        "round_2": 0,
        "round_3": 0
    }
    
    # Initialize voice monitor (only for Round 1)
    voice_monitor = VoiceMonitor(websocket, user_id, users_collection, round_violation_counts)
    voice_monitoring_active = False

    try:
        while True:
            # Accept a frame: assume as JSON base64 string for "frame"
            data = await websocket.receive_json()
            logger.info(f"Received data from user {user_id}: {len(str(data))} chars")
            logger.info(f"Data keys: {list(data.keys()) if isinstance(data, dict) else 'Not a dict'}")
            
            frame_b64 = data.get("frame")
            current_round = data.get("round", "round_1")  # Default to round_1 if not specified
            
            # Handle voice monitoring for Round 1 only
            if current_round == "round_1":
                # Start voice monitoring if not already active
                if not voice_monitoring_active:
                    voice_monitor.start_monitoring()
                    voice_monitoring_active = True
                    logger.info(f"Voice monitoring activated for user {user_id} in Round 1")
            else:
                # Stop voice monitoring for other rounds
                if voice_monitoring_active:
                    voice_monitor.stop_monitoring()
                    voice_monitoring_active = False
                    logger.info(f"Voice monitoring deactivated for user {user_id} (not Round 1)")
            
            if not frame_b64:
                logger.info(f"No frame data found in message for user {user_id}")
                # Still check for voice violations even without frame
                if voice_monitoring_active:
                    await voice_monitor.send_pending_violation()
                    
                    # Check if voice violations have reached the limit
                    current_voice_violation_count = round_violation_counts.get("round_1", 0)
                    if current_voice_violation_count >= 5:
                        await websocket.send_json({
                            "type": "termination",
                            "termination": f"Voice violation limit reached for round_1. Exam terminated.",
                            "round": "round_1",
                            "count": current_voice_violation_count
                        })
                        await websocket.close(code=4002)
                        break
                continue
                
            logger.info(f"Processing frame for user {user_id}, round: {current_round}, frame size: {len(frame_b64)} chars")
            
            try:
                jpg_bytes = base64.b64decode(frame_b64)
                np_arr = np.frombuffer(jpg_bytes, np.uint8)
                frame = cv2.imdecode(np_arr, cv2.IMREAD_COLOR)
                if frame is None:
                    logger.error(f"Failed to decode frame for user {user_id}")
                    continue
                logger.info(f"Frame decoded successfully for user {user_id}, shape: {frame.shape}")
            except Exception as e:
                logger.error(f"Error decoding frame for user {user_id}: {e}")
                continue

            # Analyze frame
            analysis = analyzer.analyze_frame(frame)
            violation = analysis.get("violation")
            
            # Get current violation count for the specific round
            current_violation_count = round_violation_counts.get(current_round, 0)
            
            logger.info(f"Analysis result for user {user_id}, round {current_round}: violation={violation}, current count={current_violation_count}")
            
            if violation:
                # Increase violation count for the specific round
                round_violation_counts[current_round] += 1
                current_violation_count = round_violation_counts[current_round]
                
                # Update MongoDB with round-specific violation count
                update_field = f"violation_counts.{current_round}"
                await users_collection.update_one(
                    {"_id": ObjectId(user_id)},
                    {"$set": {update_field: current_violation_count}}
                )
                
                # Send violation message with round-specific count
                await websocket.send_json({
                    "type": "visual_violation",
                    "violation": violation, 
                    "count": current_violation_count,
                    "round": current_round,
                    "total_violations": sum(round_violation_counts.values())
                })

                # Check if this round has reached the limit
                if current_violation_count >= 5:
                    await websocket.send_json({
                        "type": "termination",
                        "termination": f"Violation limit reached for {current_round}. Exam terminated.",
                        "round": current_round,
                        "count": current_violation_count
                    })
                    await websocket.close(code=4002)
                    break
            else:
                logger.info(f"No violation detected for user {user_id}, round {current_round}, count remains {current_violation_count}")
                await websocket.send_json({
                    "type": "visual_violation",
                    "violation": None, 
                    "count": current_violation_count,
                    "round": current_round,
                    "total_violations": sum(round_violation_counts.values())
                })
            
            # Always check for pending voice violations (regardless of frame processing)
            if voice_monitoring_active:
                await voice_monitor.send_pending_violation()
                
                # Check if voice violations have reached the limit
                current_voice_violation_count = round_violation_counts.get("round_1", 0)
                if current_voice_violation_count >= 5:
                    await websocket.send_json({
                        "type": "termination",
                        "termination": f"Voice violation limit reached for round_1. Exam terminated.",
                        "round": "round_1",
                        "count": current_voice_violation_count
                    })
                    await websocket.close(code=4002)
                    break

    except WebSocketDisconnect:
        logger.info(f"WebSocket disconnected for user {user_id}")
        pass

    finally:
        # Stop voice monitoring when connection closes
        if voice_monitoring_active:
            voice_monitor.stop_monitoring()
        logger.info(f"WebSocket connection closed for user {user_id}")


@websocket_router.websocket("/ws/voice-test/{user_id}")
async def voice_test_route(websocket: WebSocket, user_id: str):
    # Validate user before accepting the connection
    logger.info(f"Received voice test connection request for user: {user_id}")
    if not await validate_user(user_id):
        await websocket.close(code=4001)  # custom close code for invalid user
        return

    logger.info(f"User {user_id} validated, accepting voice test connection")
    await websocket.accept()
    
    # Initialize round-specific violation counts
    round_violation_counts = {
        "round_1": 0,
        "round_2": 0,
        "round_3": 0
    }
    
    # Initialize voice monitor
    voice_monitor = VoiceMonitor(websocket, user_id, users_collection, round_violation_counts)
    voice_monitoring_active = False

    try:
        while True:
            # Accept messages from client
            data = await websocket.receive_json()
            logger.info(f"Received voice test data from user {user_id}: {data}")
            
            action = data.get("action")
            
            if action == "start_monitoring":
                if not voice_monitoring_active:
                    voice_monitor.start_monitoring()
                    voice_monitoring_active = True
                    logger.info(f"Voice monitoring started for user {user_id}")
                    await websocket.send_json({
                        "type": "monitoring_status",
                        "message": "Voice monitoring started"
                    })
                else:
                    await websocket.send_json({
                        "type": "monitoring_status",
                        "message": "Voice monitoring already active"
                    })
                    
            elif action == "stop_monitoring":
                if voice_monitoring_active:
                    voice_monitor.stop_monitoring()
                    voice_monitoring_active = False
                    logger.info(f"Voice monitoring stopped for user {user_id}")
                    await websocket.send_json({
                        "type": "monitoring_status",
                        "message": "Voice monitoring stopped"
                    })
                else:
                    await websocket.send_json({
                        "type": "monitoring_status",
                        "message": "Voice monitoring not active"
                    })
                    
            elif action == "reset_violations":
                round_violation_counts["round_1"] = 0
                # Update MongoDB
                from bson import ObjectId
                await users_collection.update_one(
                    {"_id": ObjectId(user_id)},
                    {"$set": {"violation_counts.round_1": 0}}
                )
                logger.info(f"Violations reset for user {user_id}")
                await websocket.send_json({
                    "type": "monitoring_status",
                    "message": "Violations reset"
                })

    except WebSocketDisconnect:
        logger.info(f"Voice test WebSocket disconnected for user {user_id}")
        pass

    finally:
        # Stop voice monitoring when connection closes
        if voice_monitoring_active:
            voice_monitor.stop_monitoring()
        logger.info(f"Voice test WebSocket connection closed for user {user_id}")
