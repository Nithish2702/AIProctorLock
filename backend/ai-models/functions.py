import cv2
import numpy as np
import time
from ultralytics import YOLO
import logging
import sounddevice as sd
import asyncio

logging.basicConfig(level=logging.INFO)
logger = logging.getLogger(__name__)


# ======================= OBJECT DETECTOR ============================
class ObjectDetector:
    def __init__(self):
        self.model = YOLO("yolov8n.pt")

    def detect(self, frame):
        results = self.model(frame)[0]
        person_count = 0
        phone_detected = False
        for box in results.boxes:
            cls = int(box.cls[0])
            label = self.model.names[cls]
            conf = float(box.conf[0])
            if label == "person" and conf > 0.5:
                person_count += 1
            elif label == "cell phone" and conf > 0.5:
                phone_detected = True
        return person_count, phone_detected

# ===================== MAIN ANALYSIS FUNCTION =======================

class ProctoringAnalyzer:
    """
    Each user should be given a separate instance of ProctoringAnalyzer.
    """
    def __init__(self):
        self.object_detector = ObjectDetector()
        self.start_time = time.time()

    def analyze_frame(self, frame):
        # Elapsed time for session-based checks (e.g., for the first N seconds)
        elapsed_time = time.time() - self.start_time

        # Object detection (people, phone)
        person_count, phone_detected = self.object_detector.detect(frame)

        logger.info(f"Analysis: person_count={person_count}, phone_detected={phone_detected}")

        # Violation Prioritization
        if person_count < 1:
            logger.info("Violation detected: no_person_detected")
            return {"violation": "no_person_detected"}
        elif person_count > 1:
            logger.info("Violation detected: multiple_people_detected")
            return {"violation": "multiple_people_detected"}
        elif phone_detected:
            logger.info("Violation detected: phone_detected")
            return {"violation": "phone_detected"}
        else:
            logger.info("No violation detected")
            return {"violation": None}

    def reset(self):
        self.start_time = time.time()

# ======================= VOICE MONITOR ============================
class VoiceMonitor:
    """
    Voice monitoring class for detecting loud voices during exams.
    Only active for Round 1 (aptitude tests).
    """
    REFERENCE_THRESHOLD = 106.27  # avg amplitude from "real voice.wav"
    SAMPLE_RATE = 48000           # Hz
    CHUNK_DURATION = 1            # check every 1 second
    MAX_STREAK = 2                # trigger error after 2 loud seconds

    def __init__(self, websocket, user_id, users_collection, round_violation_counts):
        self.websocket = websocket
        self.user_id = user_id
        self.users_collection = users_collection
        self.round_violation_counts = round_violation_counts
        
        self.is_monitoring = False
        self.stream = None
        self.pending_violation = None

    def callback(self, indata, frames, time, status):
        """Callback function for sounddevice to process audio chunks"""
        if status:
            logger.error(f"Audio callback status: {status}")
            return

        # Convert audio input to flat array (same as exp-1.py)
        data = indata[:, 0]
        amplitude = np.mean(np.abs(data)) * 32768  # scale to 16-bit range
        
        if amplitude > self.REFERENCE_THRESHOLD:
            logger.warning(f"❌ Loud voice detected for user {self.user_id}! Amplitude: {amplitude:.2f}")

            # Store violation data to be sent later (triggered immediately)
            self.pending_violation = {
                "type": "voice_violation",
                "violation": "loud_voice",
                "amplitude": amplitude,
                "threshold": self.REFERENCE_THRESHOLD,
                "message": f"Voice too loud! (Amplitude: {amplitude:.2f})"
            }
            logger.error(f"🚨 ERROR: User {self.user_id} voice exceeded allowed loudness!")
        else:
            # Normal voice level
            self.pending_violation = {
                "type": "amplitude_update",
                "amplitude": amplitude,
                "threshold": self.REFERENCE_THRESHOLD,
                "message": f"Voice level normal (Amplitude: {amplitude:.2f})"
            }


    def start_monitoring(self):
        """Start voice monitoring"""
        if not self.is_monitoring:
            try:
                self.stream = sd.InputStream(
                    callback=self.callback,
                    channels=1,
                    samplerate=self.SAMPLE_RATE,
                    blocksize=int(self.SAMPLE_RATE * self.CHUNK_DURATION)
                )
                self.stream.start()
                self.is_monitoring = True
                logger.info(f"Voice monitoring started for user {self.user_id}")
            except Exception as e:
                logger.error(f"Error starting voice monitoring for user {self.user_id}: {e}")

    def stop_monitoring(self):
        """Stop voice monitoring"""
        if self.is_monitoring and self.stream:
            try:
                self.stream.stop()
                self.stream.close()
                self.is_monitoring = False
                
                self.pending_violation = None
                logger.info(f"Voice monitoring stopped for user {self.user_id}")
            except Exception as e:
                logger.error(f"Error stopping voice monitoring for user {self.user_id}: {e}")

    async def send_pending_violation(self):
        """Send any pending violation to the frontend and update database"""
        if self.pending_violation:
            try:
                # If it's a voice violation, update the violation count
                if self.pending_violation.get("type") == "voice_violation" and self.pending_violation.get("violation"):
                    # Get current round (default to round_1 for voice monitoring)
                    current_round = "round_1"
                    
                    # Increase violation count for the round
                    self.round_violation_counts[current_round] += 1
                    current_violation_count = self.round_violation_counts[current_round]
                    
                    # Update MongoDB with round-specific violation count
                    from bson import ObjectId
                    update_field = f"violation_counts.{current_round}"
                    await self.users_collection.update_one(
                        {"_id": ObjectId(self.user_id)},
                        {"$set": {update_field: current_violation_count}}
                    )
                    
                    # Add violation count info to the message
                    self.pending_violation.update({
                        "count": current_violation_count,
                        "round": current_round,
                        "total_violations": sum(self.round_violation_counts.values())
                    })
                    
                    logger.info(f"Voice violation recorded for user {self.user_id}, round {current_round}, count: {current_violation_count}")
                
                await self.websocket.send_json(self.pending_violation)
                self.pending_violation = None
            except Exception as e:
                logger.error(f"Error sending pending violation for user {self.user_id}: {e}")
