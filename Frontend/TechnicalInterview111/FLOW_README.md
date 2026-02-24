# Technical Interview Flow - Updated

This document explains the updated flow for the Technical Interview application, specifically for users who have already passed Round 1.

## Flow Overview

### **UNIFIED FLOW FOR ALL USERS:**

1. **Welcome Page** - System check interface
2. **System Check** - Detects and closes unauthorized applications  
3. **Login** - User enters email and password
4. **Camera Capture** - Photo verification overlay on login card
5. **Status Check** - Verifies if user has passed Round 1
6. **Branch Based on Status:**

### **For Users Who Have Already Passed Round 1:**
6. **Confirmation Dialog** - Asks user to confirm proceeding to Technical Interview
7. **Technical Interview Instructions** - Detailed instructions page
8. **Voice Check** - Microphone test before interview
9. **Technical Interview** - Actual interview with camera

### **For Users Who Haven't Passed Round 1:**
6. **Redirect Message** - Informs user they need to complete Round 1 first
7. **Launch Round 1** - Redirects to SafeExamBrowser for Round 1

## Key Changes Made

✅ **Unified Flow** - All users now go through the same login → camera capture → status check process  
✅ **Camera Overlay** - Camera capture now appears on top of login card for ALL users  
✅ **Consistent Experience** - Same flow regardless of Round 1 status  
✅ **Proper Status Detection** - Checks launch arguments and database status

## Key Features

### Login Interface
- Clean, modern login form
- Email and password fields
- Error handling and status messages
- Integrated with AuthenticationService

### Camera Capture Overlay
- Appears on top of login card after successful login
- Photo verification before proceeding
- Cancel option to return to login

### Status Checking
- Checks user's Round 1 completion status
- Different flows based on status
- Confirmation dialogs for user guidance

### Technical Interview Flow
- **Instruction Page**: Detailed guidelines and requirements
- **Voice Check**: Microphone test with audio level indicators
- **Interview**: Camera-based technical interview

## Technical Implementation

### New Windows Created:
1. `TechnicalInterviewInstructionWindow.xaml` - Instructions page
2. `VoiceCheckWindow.xaml` - Voice check interface

### Modified Components:
1. `MainWindow.xaml` - Added login interface and camera overlay
2. `MainWindow.xaml.cs` - Updated flow logic and status checking

### Key Methods:
- `ShowLoginInterface()` - Displays login form
- `LoginButton_Click()` - Handles login process
- `ShowCameraCaptureOverlay()` - Shows camera verification
- `CheckUserStatusAndProceed()` - Checks Round 1 status
- `ShowRound1PassedConfirmation()` - Confirmation dialog
- `StartTechnicalInterviewFlow()` - Manages interview flow

## Testing

### To Test Different Flows:

1. **Test Round 1 Passed Flow:**
   - Set `simulatePassedRound1 = true` in `CheckIfUserPassedRound1()`

2. **Test Round 1 Not Passed Flow:**
   - Set `simulatePassedRound1 = false` in `CheckIfUserPassedRound1()`

## Backend Setup

### MongoDB Setup:
1. Run `start_backend.bat` to start MongoDB and backend
2. Or manually run: `docker-compose up -d mongodb`
3. Then start the FastAPI server: `uvicorn main:app --reload`

### Environment Variables:
The backend now uses local MongoDB instead of Atlas to avoid connection issues.

## Notes

- The flow now matches exactly what users who haven't attempted Round 1 experience
- Camera capture appears as an overlay on the login card
- Status checking determines the appropriate next step
- Voice check includes audio level simulation for testing
- All windows are modal and prevent interaction with background windows
