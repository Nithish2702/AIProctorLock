from pydantic import BaseModel, EmailStr
from typing import Dict, Optional
from datetime import datetime

# ============================================================================
# AUTHENTICATION MODELS
# ============================================================================

class UserLogin(BaseModel):
    email: EmailStr
    password: str


class UserRegister(BaseModel):
    email: EmailStr
    password: str
    full_name: str
    role: str = "user"


class UserResponse(BaseModel):
    id: str
    email: EmailStr
    full_name: str
    role: str
    created_at: datetime
    is_active: bool = True


class Token(BaseModel):
    access_token: str
    token_type: str = "bearer"
    expires_in: int
    refresh_token: Optional[str] = None
    user_id: Optional[str] = None


class TokenData(BaseModel):
    email: Optional[str] = None
    user_id: Optional[str] = None


class RefreshToken(BaseModel):
    refresh_token: str


class PasswordChange(BaseModel):
    current_password: str
    new_password: str


# ============================================================================
# TOKEN STORAGE MODELS
# ============================================================================

class UserTokenInfo(BaseModel):
    access_token: str
    refresh_token: str
    token_type: str = "bearer"
    expires_at: datetime
    created_at: datetime
    is_active: bool = True
    last_used: Optional[datetime] = None


class UserTokenUpdate(BaseModel):
    access_token: Optional[str] = None
    refresh_token: Optional[str] = None
    expires_at: Optional[datetime] = None
    last_used: Optional[datetime] = None
    is_active: Optional[bool] = None 