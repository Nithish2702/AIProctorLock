import React, { useState, useRef, useEffect } from "react";
import "./CameraCapture.css";

const CameraCapture = ({ onPhotoCapture, error }) => {
  const [showCamera, setShowCamera] = useState(false);
  const [showPreview, setShowPreview] = useState(false);
  const [capturedImage, setCapturedImage] = useState(null);
  const [photoConfirmed, setPhotoConfirmed] = useState(false);
  const [stream, setStream] = useState(null);
  const [videoLoaded, setVideoLoaded] = useState(false);

  const videoRef = useRef(null);

  useEffect(() => {
    return () => {
      if (stream) {
        stream.getTracks().forEach((track) => track.stop());
      }
    };
  }, [stream]);

  const startCamera = async () => {
    try {
      const mediaStream = await navigator.mediaDevices.getUserMedia({
        video: true,
      });

      setStream(mediaStream);
      setShowCamera(true);
      setShowPreview(false);
      setVideoLoaded(false);

      // Wait for video element to be available
      setTimeout(() => {
        if (videoRef.current) {
          videoRef.current.srcObject = mediaStream;

          // Add event listeners to track video loading
          videoRef.current.onloadedmetadata = () => {
            setVideoLoaded(true);
            videoRef.current.play();
          };

          videoRef.current.oncanplay = () => {
            setVideoLoaded(true);
          };
        }
      }, 100);
    } catch (err) {
      console.error("Camera error:", err);
      alert("Camera access denied: " + err.message);
    }
  };

  const stopCamera = () => {
    if (stream) {
      stream.getTracks().forEach((track) => track.stop());
      setStream(null);
    }
    setShowCamera(false);
    setVideoLoaded(false);
  };

  const capturePhoto = () => {
    if (videoRef.current && videoLoaded) {
      const canvas = document.createElement("canvas");
      const video = videoRef.current;

      canvas.width = video.videoWidth;
      canvas.height = video.videoHeight;

      const ctx = canvas.getContext("2d");
      ctx.drawImage(video, 0, 0);

      const base64Image = canvas.toDataURL("image/jpeg");
      setCapturedImage(base64Image);
      setShowPreview(true);
    }
  };

  const confirmPhoto = () => {
    setPhotoConfirmed(true);
    onPhotoCapture(capturedImage);
    setShowCamera(false);
    if (stream) {
      stream.getTracks().forEach((track) => track.stop());
      setStream(null);
    }
  };

  const cancelPhoto = () => {
    setShowPreview(false);
    setCapturedImage(null);
    stopCamera();
  };

  const removePhoto = () => {
    setPhotoConfirmed(false);
    setCapturedImage(null);
    onPhotoCapture(null);
  };

  return (
    <div className="camera-container">
      {!showCamera && !photoConfirmed && (
        <button
          type="button"
          className="start-camera-btn"
          onClick={startCamera}
        >
          📷 Start Camera
        </button>
      )}

      {showCamera && (
        <div className="camera-section">
          <div className="camera-header">
            <h4>Take Your Photo</h4>
            <button
              type="button"
              className="close-camera-btn"
              onClick={stopCamera}
            >
              ✕
            </button>
          </div>

          <div className="camera-frame">
            {!videoLoaded && !showPreview && (
              <div className="camera-loading">
                <p>Loading camera...</p>
              </div>
            )}

            {!showPreview && (
              <video
                ref={videoRef}
                autoPlay
                playsInline
                muted
                style={{
                  width: "100%",
                  height: "auto",
                }}
                className="camera-video"
              />
            )}

            {showPreview && (
              <img
                src={capturedImage}
                alt="Preview"
                className="camera-preview"
              />
            )}
          </div>

          <div className="camera-buttons">
            {!showPreview ? (
              <>
                <button
                  type="button"
                  className="capture-btn"
                  onClick={capturePhoto}
                  disabled={!videoLoaded}
                >
                  📸 Capture
                </button>
                <button
                  type="button"
                  className="cancel-btn"
                  onClick={stopCamera}
                >
                  Cancel
                </button>
              </>
            ) : (
              <>
                <button
                  type="button"
                  className="confirm-btn"
                  onClick={confirmPhoto}
                >
                  ✅ Confirm
                </button>
                <button
                  type="button"
                  className="cancel-btn"
                  onClick={cancelPhoto}
                >
                  Cancel
                </button>
              </>
            )}
          </div>
        </div>
      )}

      {photoConfirmed && (
        <div className="form-preview-container">
          <div className="form-preview-header">
            <span>✅ Photo Captured</span>
            <button type="button" className="remove-btn" onClick={removePhoto}>
              🗑️ Remove Photo
            </button>
          </div>
          <img src={capturedImage} alt="Captured" className="form-preview" />
        </div>
      )}

      {error && <small className="error">{error}</small>}
    </div>
  );
};

export default CameraCapture;
