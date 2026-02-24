import os
import re
import numpy as np
import speech_recognition as sr
import noisereduce as nr
from groq import Groq
from functools import lru_cache
from pydub import AudioSegment

# Constants
MODEL_NAME = "llama3-70b-8192"
GROQ_API_KEY = os.getenv("GROQ_API_KEY")  # Ensure this is set in your environment

# Groq Client
class GroqClient:
    def __init__(self):
        self.client = Groq(api_key=GROQ_API_KEY)

    def query(self, prompt, max_tokens=150):
        response = self.client.chat.completions.create(
            messages=[{"role": "user", "content": prompt}],
            model=MODEL_NAME,
            temperature=0.3,
            max_tokens=max_tokens
        )
        content = response.choices[0].message.content
        return content.strip() if content else ""

# Evaluator
class Evaluator:
    def __init__(self):
        self.groq = GroqClient()

    @lru_cache(maxsize=100)
    def evaluate(self, question, answer):
        prompt = f"""
Evaluate the interview response on the following dimension (0.0-10.0):
1. Technical Accuracy
Format response as: 
Technical: X.X/10
Summary: 2-3 sentence evaluation
Question: {question}
Response: {answer}
"""
        try:
            response = self.groq.query(prompt)
            return self.parse_response(response)
        except Exception:
            return {"Technical": 0.0, "Summary": "Evaluation failed."}

    def parse_response(self, text):
        scores = {"Technical": 0.0, "Summary": "No summary available"}
        for line in text.split('\n'):
            if ':' in line:
                key, value = line.split(':', 1)
                key = key.strip().lower()
                if 'technical' in key:
                    scores["Technical"] = self.extract_score(value)
                elif 'summary' in key:
                    scores["Summary"] = value.strip()
        return scores

    @staticmethod
    def extract_score(text):
        match = re.search(r"(\d+\.?\d*)/10", text)
        return float(match.group(1)) if match else 0.0

# Audio Processor
class AudioProcessor:
    def __init__(self):
        self.recognizer = sr.Recognizer()

    def convert_to_wav(self, input_path, output_path="converted.wav"):
        try:
            audio = AudioSegment.from_file(input_path)
            audio.export(output_path, format="wav")
            return output_path
        except Exception:
            return None

    def load_and_denoise_audio(self, wav_path):
        try:
            with sr.AudioFile(wav_path) as source:
                audio = self.recognizer.record(source)
            raw_audio = np.frombuffer(audio.get_raw_data(), dtype=np.int16)
            reduced_noise = nr.reduce_noise(y=raw_audio, sr=audio.sample_rate)
            return sr.AudioData(reduced_noise.tobytes(), audio.sample_rate, audio.sample_width)
        except Exception:
            return None

    def transcribe_audio(self, audio):
        if audio is None:
            return "[No audio]"
        try:
            # Use getattr to handle potential method availability issues
            recognize_method = getattr(self.recognizer, 'recognize_google', None)
            if recognize_method:
                return recognize_method(audio)
            else:
                return "[Speech recognition not available]"
        except sr.UnknownValueError:
            return "[Could not understand audio]"
        except sr.RequestError:
            return "[Speech service unavailable]"
        except Exception:
            return "[Speech recognition failed]"

# Main single-question interface
def evaluate_single_response(question: str, audio_path: str):
    processor = AudioProcessor()
    evaluator = Evaluator()

    if not os.path.exists(audio_path):
        print("❌ Audio file not found.")
        return

    if not audio_path.lower().endswith(".wav"):
        print("🔄 Converting audio to WAV...")
        wav_path = processor.convert_to_wav(audio_path)
    else:
        wav_path = audio_path

    if not wav_path:
        print("❌ Conversion failed.")
        return

    print("🎧 Processing audio...")
    audio = processor.load_and_denoise_audio(wav_path)
    answer = processor.transcribe_audio(audio)

    print(f"\n💬 Transcribed Answer:\n{answer}\n")

    print("🔍 Evaluating answer...")
    rating = evaluator.evaluate(question, answer)

    print(f"✅ Technical Score: {rating['Technical']:.1f}/10")
    print(f"📌 Feedback: {rating['Summary']}")
    return rating

# Example usage
if __name__ == "__main__":
    q = input("Enter the question: ").strip()
    a = input("Enter path to answer audio file: ").strip()
    evaluate_single_response(q, a)
