from fastapi import APIRouter, HTTPException, WebSocket, WebSocketDisconnect, UploadFile, File, Form
from fastapi.responses import JSONResponse
from typing import Dict, Any, Optional
import json
import logging
from datetime import datetime

# Import the voice checking service
try:
    from .voice_checking_helper import VoiceCheckRequest, VoiceCheckResponse, voice_checking_service
except ImportError:
    # Fallback for dynamic imports
    import sys
    import os
    current_dir = os.path.dirname(os.path.abspath(__file__))
    sys.path.insert(0, current_dir)
    from voice_checking_helper import VoiceCheckRequest, VoiceCheckResponse, voice_checking_service

# Configure logging
logging.basicConfig(level=logging.INFO)
logger = logging.getLogger(__name__)

# Create router
voice_checking_router = APIRouter(prefix="/voice-checking", tags=["Voice Checking"])

# Store active voice checking sessions
voice_checking_sessions: Dict[str, Dict[str, Any]] = {}

@voice_checking_router.post("/check-voice-file")
async def check_voice_file(
    audio_file: UploadFile = File(...),
    user_id: str = Form(...)
):
    """
    Check user's voice from uploaded MP3 file against reference text using Groq
    """
    try:
        logger.info(f"Voice check file request received for user {user_id}")
        
        # Validate input
        if not audio_file:
            raise HTTPException(status_code=400, detail="Audio file is required")
        
        if not user_id:
            raise HTTPException(status_code=400, detail="User ID is required")
        
        # Validate file type
        if not audio_file.content_type or not audio_file.content_type.startswith("audio/"):
            raise HTTPException(status_code=400, detail="File must be an audio file")
        
        # Perform voice check
        response = voice_checking_service.check_voice_file(
            audio_file=audio_file,
            user_id=user_id
        )
        
        return response
        
    except Exception as e:
        logger.error(f"Error in voice check file endpoint: {str(e)}")
        raise HTTPException(status_code=500, detail=f"Voice check failed: {str(e)}")



@voice_checking_router.get("/reference-text")
async def get_reference_text():
    """
    Get the default reference text that users should read
    """
    return {
        "reference_text": voice_checking_service.default_reference_text,
        "message": "This is the text that all users should read aloud during voice checking"
    }

@voice_checking_router.get("/health")
async def voice_checking_health():
    """
    Health check for voice checking service
    """
    try:
        # Test if Groq API key is available
        if not voice_checking_service.groq_api_key:
            return JSONResponse(
                status_code=503,
                content={
                    "status": "unhealthy",
                    "message": "GROQ_API_KEY not configured",
                    "timestamp": datetime.utcnow().isoformat()
                }
            )
        
        return {
            "status": "healthy",
            "service": "voice_checking",
            "groq_configured": True,
            "active_sessions": len(voice_checking_sessions),
            "timestamp": datetime.utcnow().isoformat()
        }
        
    except Exception as e:
        logger.error(f"Health check failed: {str(e)}")
        return JSONResponse(
            status_code=503,
            content={
                "status": "unhealthy",
                "message": str(e),
                "timestamp": datetime.utcnow().isoformat()
            }
        )

# WebSocket endpoint for real-time voice checking
@voice_checking_router.websocket("/ws/{user_id}")
async def voice_checking_websocket(websocket: WebSocket, user_id: str):
    """
    WebSocket endpoint for real-time voice checking
    """
    await websocket.accept()
    
    try:
        logger.info(f"Voice checking WebSocket connected for user {user_id}")
        
        # Send connection confirmation
        await websocket.send_text(json.dumps({
            "type": "connected",
            "user_id": user_id,
            "message": "Voice checking WebSocket connected"
        }))
        
        while True:
            try:
                # Receive message from client
                data = await websocket.receive_text()
                message = json.loads(data)
                
                if message.get("type") == "voice_check":
                    # Handle voice check request
                    audio_data = message.get("audio_data")
                    
                    if not audio_data:
                        await websocket.send_text(json.dumps({
                            "type": "error",
                            "message": "audio_data is required"
                        }))
                        continue
                    
                    # Create request
                    request = VoiceCheckRequest(
                        audio_data=audio_data,
                        user_id=user_id
                    )
                    
                    # Perform voice check
                    response = voice_checking_service.check_voice(request)
                    
                    # Send result back to client
                    await websocket.send_text(json.dumps({
                        "type": "voice_check_result",
                        "user_id": user_id,
                        "result": response.dict()
                    }))
                
                elif message.get("type") == "ping":
                    # Respond to ping
                    await websocket.send_text(json.dumps({
                        "type": "pong",
                        "user_id": user_id
                    }))
                
                elif message.get("type") == "disconnect":
                    # Handle disconnect request
                    break
                
                else:
                    await websocket.send_text(json.dumps({
                        "type": "error",
                        "message": f"Unknown message type: {message.get('type')}"
                    }))
                    
            except json.JSONDecodeError:
                await websocket.send_text(json.dumps({
                    "type": "error",
                    "message": "Invalid JSON format"
                }))
                
    except WebSocketDisconnect:
        logger.info(f"Voice checking WebSocket disconnected for user {user_id}")
    except Exception as e:
        logger.error(f"Error in voice checking WebSocket: {str(e)}")
        try:
            await websocket.send_text(json.dumps({
                "type": "error",
                "message": f"WebSocket error: {str(e)}"
            }))
        except:
            pass 