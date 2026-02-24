from pydantic import BaseModel
from typing import List, Optional
from datetime import datetime

# ============================================================================
# EXAM SLOTS MODELS
# ============================================================================
class ExamSlotModel(BaseModel):
    slot_id: str
    date: str
    time: str
    availableSeats: int

class ExamRoundModel(BaseModel):
    round_name: str
    exam_slots: List[ExamSlotModel]
    created_at: Optional[datetime] = None
    updated_at: Optional[datetime] = None

class ExamSlotRegistrationModel(BaseModel):
    user_id: str
    slot_id: str
    round_name: str
    registration_date: Optional[datetime] = None

class RoundRegistrationModel(BaseModel):
    round_name: str
    slot_id: str
    date: str
    time: str
    availableSeats: int

class Round1RegistrationModel(BaseModel):
    slot_id: str
    date: str
    time: str
    availableSeats: int