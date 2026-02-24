from pydantic import BaseModel, Field
from typing import Dict, Any, Optional, List
from datetime import datetime

# ======================= REQUEST MODELS ============================

class StartSessionRequest(BaseModel):
    """Request model for starting a proctoring session"""
    session_id: str = Field(..., description="Unique session identifier")
    user_id: str = Field(..., description="User ID for violation tracking")

class StopSessionRequest(BaseModel):
    """Request model for stopping a proctoring session"""
    session_id: str = Field(..., description="Session ID to stop")
    user_id: str = Field(..., description="User ID for the session")

class FrameData(BaseModel):
    """Request model for processing a single frame"""
    session_id: str = Field(..., description="Session ID for the frame")
    user_id: str = Field(..., description="User ID for violation tracking")
    frame_data: str = Field(..., description="Base64 encoded frame data")

class ViolationReport(BaseModel):
    """Request model for manually reporting a violation"""
    user_id: str = Field(..., description="User ID for the violation")
    violation_type: str = Field(..., description="Type of violation")
    violation_data: Dict[str, Any] = Field(default_factory=dict, description="Additional violation data")

# ======================= RESPONSE MODELS ============================

class SessionResponse(BaseModel):
    """Response model for session operations"""
    success: bool = Field(..., description="Operation success status")
    session_id: str = Field(..., description="Session identifier")
    user_id: str = Field(..., description="User identifier")
    message: str = Field(..., description="Response message")

class FrameProcessingResponse(BaseModel):
    """Response model for frame processing"""
    success: bool = Field(..., description="Processing success status")
    session_id: str = Field(..., description="Session identifier")
    user_id: str = Field(..., description="User identifier")
    result: Dict[str, Any] = Field(..., description="Processing results")

class SessionStatusResponse(BaseModel):
    """Response model for session status"""
    session_id: str = Field(..., description="Session identifier")
    user_id: Optional[str] = Field(None, description="User identifier")
    start_time: float = Field(..., description="Session start timestamp")
    time_elapsed: int = Field(..., description="Time elapsed in seconds")
    active: bool = Field(..., description="Session active status")

class ActiveSessionsResponse(BaseModel):
    """Response model for active sessions list"""
    active_sessions: List[Dict[str, Any]] = Field(..., description="List of active sessions")
    total_sessions: int = Field(..., description="Total number of sessions")

class ViolationResponse(BaseModel):
    """Response model for violation operations"""
    success: bool = Field(..., description="Operation success status")
    user_id: str = Field(..., description="User identifier")
    violation_type: Optional[str] = Field(None, description="Type of violation")
    message: str = Field(..., description="Response message")

# ======================= WEBSOCKET MODELS ============================

class WebSocketMessage(BaseModel):
    """Base model for WebSocket messages"""
    type: str = Field(..., description="Message type")
    timestamp: Optional[str] = Field(None, description="Message timestamp")

class ConnectionMessage(WebSocketMessage):
    """WebSocket connection establishment message"""
    user_id: str = Field(..., description="User identifier")
    message: str = Field(..., description="Connection message")

class FrameMessage(WebSocketMessage):
    """WebSocket frame processing message"""
    frame_data: str = Field(..., description="Base64 encoded frame data")
    session_id: Optional[str] = Field(None, description="Session identifier")
    user_id: Optional[str] = Field(None, description="User identifier")

class AnalysisResultMessage(WebSocketMessage):
    """WebSocket analysis result message"""
    session_id: str = Field(..., description="Session identifier")
    user_id: str = Field(..., description="User identifier")
    data: Dict[str, Any] = Field(..., description="Analysis results")

class ViolationMessage(WebSocketMessage):
    """WebSocket violation detection message"""
    user_id: str = Field(..., description="User identifier")
    violation_type: str = Field(..., description="Type of violation")
    violation_count: int = Field(..., description="Current violation count")
    violation_data: Dict[str, Any] = Field(..., description="Violation details")

class StatusMessage(WebSocketMessage):
    """WebSocket status update message"""
    user_id: str = Field(..., description="User identifier")
    violations: int = Field(..., description="Current violation count")
    session_active: bool = Field(..., description="Session active status")
    connected_at: Optional[str] = Field(None, description="Connection timestamp")
    last_activity: Optional[str] = Field(None, description="Last activity timestamp")

class ErrorMessage(WebSocketMessage):
    """WebSocket error message"""
    message: str = Field(..., description="Error message")
    user_id: Optional[str] = Field(None, description="User identifier")

# ======================= AI ANALYSIS MODELS ============================

class LivenessResult(BaseModel):
    """Model for liveness detection results"""
    face_found: bool = Field(..., description="Face detected status")
    movement_detected: bool = Field(..., description="Movement detected status")
    texture_score: float = Field(..., description="Texture analysis score")
    blink_count: int = Field(..., description="Number of blinks detected")
    movement_count: int = Field(..., description="Number of movements detected")

class FaceTiltResult(BaseModel):
    """Model for face tilt detection results"""
    face_detected: bool = Field(..., description="Face detected status")
    yaw_angle: float = Field(..., description="Yaw angle (left-right rotation)")
    pitch_angle: float = Field(..., description="Pitch angle (up-down rotation)")
    roll_angle: float = Field(..., description="Roll angle (head tilt)")
    violations: List[str] = Field(default_factory=list, description="Detected tilt violations")

class ObjectDetectionResult(BaseModel):
    """Model for object detection results"""
    detections: List[Dict[str, Any]] = Field(default_factory=list, description="Detected objects")
    phone_count: int = Field(..., description="Number of phones detected")
    person_count: int = Field(..., description="Number of persons detected")
    violations: List[str] = Field(default_factory=list, description="Detected object violations")

class AIAnalysisResult(BaseModel):
    """Model for complete AI analysis results"""
    warnings: List[str] = Field(default_factory=list, description="Warning messages")
    violations: List[str] = Field(default_factory=list, description="Violation messages")
    warning_count: int = Field(..., description="Current warning count")
    max_warnings: int = Field(..., description="Maximum allowed warnings")
    terminated: bool = Field(..., description="Session termination status")
    liveness_status: str = Field(..., description="Liveness detection status")
    blink_count: int = Field(..., description="Total blink count")
    movement_count: int = Field(..., description="Total movement count")
    time_elapsed: int = Field(..., description="Time elapsed in seconds")
    face_detected: bool = Field(..., description="Face detection status")
    person_detected: bool = Field(..., description="Person detection status")
    phone_detected: bool = Field(..., description="Phone detection status")
    multiple_persons: bool = Field(..., description="Multiple persons detected")
    face_tilt: Dict[str, float] = Field(default_factory=dict, description="Face tilt angles")

# ======================= VIOLATION MODELS ============================

class ViolationRecord(BaseModel):
    """Model for violation records stored in database"""
    timestamp: datetime = Field(..., description="Violation timestamp")
    type: str = Field(..., description="Violation type")
    data: Dict[str, Any] = Field(default_factory=dict, description="Violation data")
    violation_number: int = Field(..., description="Violation sequence number")
    ai_analysis: Optional[Dict[str, Any]] = Field(None, description="AI analysis context")

class UserViolationData(BaseModel):
    """Model for user violation data"""
    user_id: str = Field(..., description="User identifier")
    user_name: str = Field(..., description="User name")
    database_violations: int = Field(..., description="Violations stored in database")
    session_violations: int = Field(..., description="Violations in current session")
    session_active: bool = Field(..., description="Session active status")
    connected_at: Optional[str] = Field(None, description="Connection timestamp")
    last_activity: Optional[str] = Field(None, description="Last activity timestamp")
    violation_history: List[Dict[str, Any]] = Field(default_factory=list, description="Violation history")

class ActiveConnectionData(BaseModel):
    """Model for active connection data"""
    user_id: str = Field(..., description="User identifier")
    connected_at: Optional[str] = Field(None, description="Connection timestamp")
    last_activity: Optional[str] = Field(None, description="Last activity timestamp")
    violations: int = Field(..., description="Current violation count")

class ActiveConnectionsResponse(BaseModel):
    """Response model for active connections"""
    active_connections: int = Field(..., description="Number of active connections")
    active_users: List[ActiveConnectionData] = Field(default_factory=list, description="Active user data")
    total_sessions: int = Field(..., description="Total number of sessions")

# ======================= ERROR MODELS ============================

class ErrorResponse(BaseModel):
    """Model for error responses"""
    error: str = Field(..., description="Error message")
    user_id: Optional[str] = Field(None, description="User identifier")
    session_id: Optional[str] = Field(None, description="Session identifier")

class TestResponse(BaseModel):
    """Model for test endpoint responses"""
    message: str = Field(..., description="Test message")
    status: str = Field(..., description="Test status")

class TestViolationResponse(BaseModel):
    """Model for test violation endpoint responses"""
    success: bool = Field(..., description="Test success status")
    user_id: str = Field(..., description="User identifier")
    user_name: str = Field(..., description="User name")
    violation_count: int = Field(..., description="Updated violation count")
    message: str = Field(..., description="Test message")

# ======================= UTILITY MODELS ============================

class PingMessage(WebSocketMessage):
    """WebSocket ping message"""
    pass

class PongMessage(WebSocketMessage):
    """WebSocket pong message"""
    user_id: Optional[str] = Field(None, description="User identifier")
    session_id: Optional[str] = Field(None, description="Session identifier")

class SessionTerminationMessage(WebSocketMessage):
    """WebSocket session termination message"""
    session_id: str = Field(..., description="Session identifier")
    user_id: str = Field(..., description="User identifier")
    message: str = Field(..., description="Termination message")

class SessionStoppedMessage(WebSocketMessage):
    """WebSocket session stopped message"""
    session_id: str = Field(..., description="Session identifier")
    user_id: str = Field(..., description="User identifier")
    message: str = Field(..., description="Stop message") 