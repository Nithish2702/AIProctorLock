# Face Comparison Integration

This document describes the integration of face comparison functionality into the SafeExamBrowser camera capture system.

## Overview

The camera capture system has been modified to use face comparison instead of storing images in databases. When a user takes a photo, it is sent directly to the backend face comparison API for verification.

## Changes Made

### 1. FaceComparisonService.cs

- **New service** for handling face comparison API calls
- Sends captured images to `/face/compare-faces` endpoint
- Handles authentication and response parsing
- Supports configurable similarity thresholds

### 2. CameraCaptureWindow.xaml.cs

- **Removed** MongoDB and Supabase service dependencies
- **Added** FaceComparisonService integration
- **Modified** ConfirmButton_Click to use face comparison
- **Added** popup results with retry functionality

## API Integration

### Backend Endpoint

```
POST /face/compare-faces
Content-Type: multipart/form-data

Parameters:
- user_id: string (required)
- uploaded_image: file (required)
- model: string (optional, default: "VGG-Face")
- detector: string (optional, default: "opencv")
- similarity_threshold: float (optional, default: 70.0)
```

### Response Format

```json
{
  "user_id": "string",
  "user_name": "string",
  "user_email": "string",
  "comparison_result": {
    "is_match": boolean,
    "similarity_percentage": float,
    "distance": float,
    "threshold": float,
    "custom_threshold": float,
    "model_used": "string",
    "deepface_verified": boolean
  },
  "settings": object,
  "message": "string"
}
```

## User Flow

1. **Camera Capture**: User takes a photo using the camera
2. **Face Comparison**: Image is sent to backend for face comparison
3. **Result Popup**:
   - **Success**: Shows similarity percentage and asks to proceed
   - **Failure**: Shows similarity percentage and asks to retry
4. **Action**:
   - **Success + Proceed**: Moves to next exam step
   - **Failure**: Allows retry with new photo

## Configuration

### Backend URL

- Default: `http://127.0.0.1:5000`
- Configurable in `FaceComparisonService` constructor

### Face Comparison Settings

- **Model**: VGG-Face (default)
- **Detector**: OpenCV (default)
- **Similarity Threshold**: 70% (default)

## Error Handling

### Network Errors

- Connection timeout (30 seconds)
- Retry logic for failed requests
- User-friendly error messages

### Authentication Errors

- Token validation
- Automatic token refresh
- Fallback to login if needed

### Face Detection Errors

- No face detected in image
- Multiple faces detected
- Poor image quality

## Security Features

### Authentication

- Bearer token authentication
- Automatic token management
- User ID validation

### Data Privacy

- Images not stored permanently
- Temporary processing only
- Secure transmission over HTTPS

## Testing

### Prerequisites

1. Backend server running on `http://127.0.0.1:5000`
2. Face comparison API available at `/face/compare-faces`
3. User authentication working
4. Camera access available

### Test Scenarios

1. **Successful Verification**: Same person, high similarity
2. **Failed Verification**: Different person, low similarity
3. **Network Error**: Backend unavailable
4. **Authentication Error**: Invalid/expired token
5. **Camera Error**: No camera available

## Troubleshooting

### Common Issues

1. **"User ID not found"**

   - Check authentication service
   - Verify user is logged in
   - Check token validity

2. **"Face comparison failed"**

   - Check backend server status
   - Verify API endpoint availability
   - Check network connectivity

3. **"No face detected"**

   - Ensure good lighting
   - Position face clearly in frame
   - Check camera quality

4. **"Network timeout"**
   - Check backend server
   - Verify network connection
   - Increase timeout if needed

### Debug Information

- Console logging for API calls
- Error details in popup messages
- Network request/response logging

## Future Enhancements

### Potential Improvements

1. **Multiple Face Models**: Support for different AI models
2. **Liveness Detection**: Prevent photo spoofing
3. **Quality Assessment**: Automatic image quality checking
4. **Batch Processing**: Handle multiple images
5. **Offline Mode**: Local face comparison fallback

### Configuration Options

1. **Adjustable Thresholds**: Per-user similarity settings
2. **Model Selection**: Choose different AI models
3. **Retry Limits**: Configurable retry attempts
4. **Timeout Settings**: Adjustable network timeouts
