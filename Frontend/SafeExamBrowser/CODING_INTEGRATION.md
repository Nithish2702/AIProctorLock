# Coding Section Integration

This document explains how the coding section has been integrated with the backend, similar to the aptitude and technical sections.

## Overview

The coding section now fetches questions from the backend API instead of using hardcoded questions. It also supports code submission and auto-save functionality.

## Backend Integration

### CodingService.cs
- **Location**: `Services/CodingService.cs`
- **Purpose**: Handles all communication with the coding backend API
- **Features**:
  - Fetches random coding questions from `/coding/questions/random?count=2`
  - Submits code for evaluation via `/coding/submissions/submit`
  - Auto-saves code drafts via `/coding/submissions/autosave`
  - Retrieves submission results via `/coding/submissions/{id}/result`
  - Includes caching mechanism (5-minute cache)
  - Retry logic for failed requests

### Data Models
- **BackendCodingQuestion**: Matches the backend question structure
- **TestCase**: Represents individual test cases
- **SubmitRequest/Response**: For code submission
- **DraftRequest/Response**: For auto-save functionality

## Frontend Integration

### Updated Models
- **CodingQuestion.cs**: Enhanced to include backend ID and additional properties
- **CodingTestCase**: New model for test case management

### ExamPage.xaml.cs Changes
- Added `CodingService` initialization
- Added `LoadCodingQuestionsFromBackend()` method
- Updated `LoadQuestionsAsync()` to fetch coding questions from backend
- Added fallback questions if backend is unavailable

### CodingQuestionUserControl.xaml.cs Changes
- Integrated `CodingService` for backend communication
- Added auto-save timer (saves every 30 seconds)
- Updated `SubmitCodeButton_Click()` to use backend submission
- Enhanced error handling and user feedback

## API Endpoints Used

### Question Management
- `GET /coding/questions/random?count=2` - Get random coding questions
- `GET /coding/questions/{id}` - Get specific question details

### Code Submission
- `POST /coding/submissions/submit` - Submit code for evaluation
- `POST /coding/submissions/autosave` - Auto-save code drafts
- `GET /coding/submissions/{id}/result` - Get submission results

## Features

### Auto-Save
- Automatically saves code every 30 seconds
- Prevents data loss during exam
- Works only for questions with valid backend IDs

### Code Submission
- Submits code to Judge0 for evaluation
- Shows test case results
- Displays pass/fail statistics
- Prevents multiple submissions

### Fallback Support
- If backend is unavailable, uses hardcoded questions
- Maintains exam functionality even without backend
- Shows warning messages to users

## Error Handling

- Network timeouts (30 seconds)
- Retry logic for failed requests
- Graceful degradation to fallback questions
- User-friendly error messages
- Console logging for debugging

## Configuration

### Backend URL
- Default: `http://127.0.0.1:5000`
- Configurable in `CodingService` constructor

### Cache Settings
- Cache duration: 5 minutes
- Automatic cache invalidation
- Manual cache clearing support

### Auto-Save Settings
- Interval: 30 seconds
- Only saves when question has backend ID
- Silent operation (no user interruption)

## Testing

To test the integration:

1. Start the FastAPI backend server
2. Ensure coding questions are available in the database
3. Run the frontend application
4. Navigate to the coding section
5. Verify questions are loaded from backend
6. Test code submission functionality
7. Check auto-save behavior

## Troubleshooting

### Common Issues
1. **Backend Connection Failed**: Check if FastAPI server is running
2. **No Questions Loaded**: Verify database has coding questions
3. **Submission Failed**: Check Judge0 API configuration
4. **Auto-Save Not Working**: Verify question has valid backend ID

### Debug Information
- Check console output for detailed logs
- Verify network connectivity to backend
- Check MongoDB connection status
- Validate Judge0 API credentials 