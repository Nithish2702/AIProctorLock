import React, { useState, useRef } from "react";
import "./FileUpload.css";

const FileUpload = ({ onFileSelect, error, isValid }) => {
  const [selectedFile, setSelectedFile] = useState(null);
  const [fileError, setFileError] = useState("");
  const fileInputRef = useRef(null);

  const handleFileChange = (e) => {
    const file = e.target.files[0];

    if (file) {
      // Validate file type
      if (file.type !== "application/pdf") {
        setFileError("Only PDF files are allowed");
        setSelectedFile(null);
        onFileSelect(null);
        return;
      }

      // Validate file size (2MB limit)
      if (file.size > 2 * 1024 * 1024) {
        setFileError("File size must be less than 2MB");
        setSelectedFile(null);
        onFileSelect(null);
        return;
      }

      // File is valid
      setFileError("");
      setSelectedFile(file);
      onFileSelect(file);
    } else {
      setSelectedFile(null);
      onFileSelect(null);
    }
  };

  const handleButtonClick = () => {
    fileInputRef.current.click();
  };

  const handleRemoveFile = () => {
    setSelectedFile(null);
    onFileSelect(null);
    setFileError("");
    if (fileInputRef.current) {
      fileInputRef.current.value = "";
    }
  };

  return (
    <div className="form-group">
      <label>
        Upload Resume (PDF, max 2MB)
        <span className={`required-star ${isValid ? "valid" : "invalid"}`}>
          *
        </span>
      </label>

      <div className="custom-file-upload-area">
        <input
          ref={fileInputRef}
          type="file"
          accept="application/pdf"
          onChange={handleFileChange}
          style={{ display: "none" }}
        />

        <button
          type="button"
          className="custom-file-upload-btn"
          onClick={handleButtonClick}
        >
          <span className="pdf-icon">📄</span>
          <span className="upload-text">
            {selectedFile ? selectedFile.name : "Choose PDF Resume"}
          </span>
        </button>

        {selectedFile && (
          <button
            type="button"
            className="remove-file-btn"
            onClick={handleRemoveFile}
            title="Remove file"
          >
            ×
          </button>
        )}
      </div>

      {selectedFile && (
        <div className="file-info">
          <span className="file-name">{selectedFile.name}</span>
          <span className="file-size">
            ({(selectedFile.size / 1024 / 1024).toFixed(2)} MB)
          </span>
        </div>
      )}

      {(error || fileError) && (
        <small className="error">{error || fileError}</small>
      )}
    </div>
  );
};

export default FileUpload;
