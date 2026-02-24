import sounddevice as sd
import numpy as np
import time

# Define your passage
PASSAGE = """
Reading practice: In a quiet library room, your voice should be calm and moderate in volume.
Let's test how loud or soft you're speaking while reading this.
"""

# Target range for quiet environments like libraries (in dB)
MIN_DB = -50
MAX_DB = -40

def record_audio(duration=20, fs=44100):
    print(f"\n🎤 Recording for {duration} seconds. Please read the passage aloud now...")
    audio = sd.rec(int(duration * fs), samplerate=fs, channels=1, dtype='float64')
    sd.wait()
    return audio

def get_volume_db(audio_data):
    rms = np.sqrt(np.mean(np.square(audio_data)))
    db = 20 * np.log10(rms + 1e-6)  # dB scale
    return db

def evaluate_volume(db_level):
    print(f"\n🔊 Your average volume: {db_level:.2f} dB")

    if db_level < MIN_DB:
        print("📢 You're speaking too softly. Try increasing your volume slightly.")
    elif db_level > MAX_DB:
        print("🔇 You're speaking too loudly. Try to lower your voice to suit a silent room.")
    else:
        print("✅ Perfect! Your volume is suitable for a this test.")

def main():
    print("📖 Please read the following passage aloud:\n")
    print(PASSAGE)
    input("\nPress Enter when you're ready to start recording...")

    audio = record_audio(duration=20)
    db = get_volume_db(audio)
    evaluate_volume(db)

if __name__ == "__main__":
    main()
