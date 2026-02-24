from pydantic import BaseModel, EmailStr
from typing import Dict, Optional, List, Any
from datetime import datetime


# ============================================================================
# QUESTION MODELS
# ============================================================================

class AptitudeQuestionModel(BaseModel):
    question: str
    question_img: Optional[str] = None
    correct_answer: str
    main_topic: str
    sub_topic: str
    options: dict


class UserAptitudeQuestionModel(BaseModel):
    question_id: str  # Add this field to include the MongoDB ObjectId
    question: str
    question_img: Optional[str] = None
    options: dict


class UserTechnicalQuestionModel(BaseModel):
    question_id: str  # Add this field to include the MongoDB ObjectId
    question: str
    question_img: Optional[str] = None
    options: dict


class TechnicalQuestionModel(BaseModel):
    question: str
    question_img: Optional[str] = None
    correct_answer: str
    main_topic: str
    sub_topic: Optional[str] = None
    options: dict


class UserQuestion(BaseModel):
    questionId: str
    selectedOption: Optional[str] = None


class UserQuestions(BaseModel):
    userId: str
    questions: list[UserQuestion]


# ============================================================================
# ANSWER MODELS
# ============================================================================

class SaveAnswerRequest(BaseModel):
    question_id: str
    option: str


class UserAnswer(BaseModel):
    question_id: str
    answer: str


class UserAnswers(BaseModel):
    user_id: str
    answers: Dict[str, str]  # question_id -> answer mapping


# ============================================================================
# CODING MODELS
# ============================================================================

class SubmitRequest(BaseModel):
    user_id: str
    question_id: str
    source_code: str
    language: str


class DraftRequest(BaseModel):
    user_id: str
    question_id: str
    source_code: str
    language: str


class QuestionResponse(BaseModel):
    _id: str
    id: Optional[int] = None
    title: str
    description: str
    level: str
    input_format: str
    output_format: str
    test_cases: List[Dict[str, Any]]
    core_concept: Optional[str] = None
    main_logic: Optional[str] = None
    created_at: str
    updated_at: str
    
    class Config:
        from_attributes = True


class QuestionsResponse(BaseModel):
    questions: List[QuestionResponse]


class SubmitResponse(BaseModel):
    submission_id: str
    status: str
    sample_test_cases: List[Dict[str, Any]]
    hidden_test_cases_passed: List[str]
    total_test_cases: int
    passed_test_cases: int
    failed_test_cases: int


class DraftResponse(BaseModel):
    status: str
    message: str
    timestamp: float


class CreateQuestionRequest(BaseModel):
    id: Optional[int] = None
    title: str
    description: str
    level: str
    input_format: str
    output_format: str
    sample_test_cases: Optional[List[Dict[str, Any]]] = None
    hidden_test_cases: Optional[List[Dict[str, Any]]] = None
    test_cases: Optional[List[Dict[str, Any]]] = None
    core_concept: Optional[str] = None
    main_logic: Optional[str] = None


class UpdateQuestionRequest(BaseModel):
    title: Optional[str] = None
    description: Optional[str] = None
    level: Optional[str] = None
    input_format: Optional[str] = None
    output_format: Optional[str] = None
    sample_test_cases: Optional[List[Dict[str, Any]]] = None
    hidden_test_cases: Optional[List[Dict[str, Any]]] = None
    test_cases: Optional[List[Dict[str, Any]]] = None
    core_concept: Optional[str] = None
    main_logic: Optional[str] = None


class DeleteResponse(BaseModel):
    status: str
    message: str
    deleted_count: int


# ============================================================================
# USER CODING QUESTION MODELS
# ============================================================================

class UserCodingQuestion(BaseModel):
    questionId: str
    selectedOption: Optional[str] = None


class UserCodingQuestions(BaseModel):
    userId: str
    questions: list[UserCodingQuestion]


class UserCodingQuestionModel(BaseModel):
    _id: str
    title: str
    description: str
    level: str
    input_format: str
    output_format: str
    test_cases: List[Dict[str, Any]]
    core_concept: Optional[str] = None
    main_logic: Optional[str] = None


