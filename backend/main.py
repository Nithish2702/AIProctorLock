from fastapi import FastAPI
from fastapi.middleware.cors import CORSMiddleware
from Auth.reg import register
from Auth.login import login
from Auth.user_status import user_status
import uvicorn
# Import routers from round-1 directory
import importlib.util
import os
import sys

app = FastAPI()

# Load environment variables from .env file
try:
    from dotenv import load_dotenv
    load_dotenv()
except ImportError:
    print("python-dotenv not installed. Install it with: pip install python-dotenv")
except Exception as e:
    print(f"Error loading .env file: {e}")
    
# Add round-1 directory to Python path for imports
round_1_path = os.path.join(os.path.dirname(__file__), "round-1")
sys.path.insert(0, round_1_path)

def import_router_from_file(file_path, router_name):
    """Helper function to import a router from a file"""
    try:
        spec = importlib.util.spec_from_file_location(router_name, file_path)
        if spec is None or spec.loader is None:
            print(f"Warning: Could not load module from {file_path}")
            return None
        module = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(module)
        return getattr(module, router_name)
    except Exception as e:
        print(f"Warning: Error importing {router_name} from {file_path}: {e}")
        return None

# Import aptitude and technical routers
aptitude = import_router_from_file(os.path.join(round_1_path, "aptitude.py"), "aptitude")
print(f"Aptitude router imported: {aptitude is not None}")
technical = import_router_from_file(os.path.join(round_1_path, "technical.py"), "technical")
print(f"Technical router imported: {technical is not None}")
coding = import_router_from_file(os.path.join(round_1_path, "coding.py"), "coding")
print(f"Coding router imported: {coding is not None}")
technical = import_router_from_file(os.path.join(round_1_path, "technical.py"), "technical")
coding = import_router_from_file(os.path.join(round_1_path, "coding.py"), "coding")

# Import technical interview router (includes question generation)
round_2_path = os.path.join(os.path.dirname(__file__), "round-2")
sys.path.insert(0, round_2_path)
technical_interview = import_router_from_file(os.path.join(round_2_path, "technical_interview.py"), "technical_interview")
print(f"Technical interview router imported: {technical_interview is not None}")

# Import HR interview router
round_3_path = os.path.join(os.path.dirname(__file__), "round-3")
sys.path.insert(0, round_3_path)
hr_interview = import_router_from_file(os.path.join(round_3_path, "hr_interview.py"), "hr_interview")
print(f"HR interview router imported: {hr_interview is not None}")

# Import exam slots router
exam_slots_path = os.path.join(os.path.dirname(__file__), "exam-slots")
sys.path.insert(0, exam_slots_path)
r1_exam_slots = import_router_from_file(os.path.join(exam_slots_path, "r1_exam_slot.py"), "r1_exam_slot")
print(f"R1 exam slots router imported: {r1_exam_slots is not None}")
r2_exam_slots = import_router_from_file(os.path.join(exam_slots_path, "r2_exam_slot.py"), "r2_exam_slot")
print(f"R2 exam slots router imported: {r2_exam_slots is not None}")

# Import voice checking router
voice_checking_path = os.path.join(os.path.dirname(__file__), "voice_checking")
sys.path.insert(0, voice_checking_path)
voice_checking = import_router_from_file(os.path.join(voice_checking_path, "voice_checking_routes.py"), "voice_checking_router")
print(f"Voice checking router imported: {voice_checking is not None}")

# Import AI models router
websocket_path = os.path.join(os.path.dirname(__file__), "ai-models")
sys.path.insert(0, websocket_path)
websocket_router = import_router_from_file(os.path.join(websocket_path, "routes.py"), "websocket_router")
print(f"WebSocket router imported: {websocket_router is not None}")

# Import face comparison router
face_comp_path = os.path.join(os.path.dirname(__file__), "facce_comp")
sys.path.insert(0, face_comp_path)
face_comp = import_router_from_file(os.path.join(face_comp_path, "face_routes.py"), "face_router")
print(f"Face comparison router imported: {face_comp is not None}")

# Add CORS middleware
app.add_middleware(
    CORSMiddleware,
    allow_origins=["*"],  # Configure based on your frontend URL
    allow_credentials=True,
    allow_methods=["*"],
    allow_headers=["*"],
)

# Include routers (only include if they were successfully imported)
if login:
    app.include_router(login)  # Authentication router
if register:
    app.include_router(register)
if user_status:
    app.include_router(user_status)  # User status router
if aptitude:
    app.include_router(aptitude)
if technical:
    app.include_router(technical)
if technical_interview:
    app.include_router(technical_interview)
if hr_interview:
    app.include_router(hr_interview)
if coding:
    app.include_router(coding)
if r1_exam_slots:
    app.include_router(r1_exam_slots)
if r2_exam_slots:
    app.include_router(r2_exam_slots)
if voice_checking:
    app.include_router(voice_checking)
if websocket_router:
    app.include_router(websocket_router)
if face_comp:
    app.include_router(face_comp)

@app.get("/")
def read_root():
    return {"message": "ProctorLock Exam Next API"}



