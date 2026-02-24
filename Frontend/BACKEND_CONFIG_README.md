# Backend Configuration Guide

This document explains how to use the centralized backend configuration system implemented across all frontend projects.

## Overview

All frontend projects now use a centralized configuration system for backend URLs and settings. This allows you to change the backend URL in one place and have it apply across all services.

## Configuration Files

Each project has its own configuration file located in the `Config` directory:

- **SafeExamBrowser**: `Frontend/SafeExamBrowser/Config/BackendSettings.cs`
- **HRInterview**: `Frontend/HRInterview/Config/BackendSettings.cs`
- **TechnicalInterview111**: `Frontend/TechnicalInterview111/Config/BackendSettings.cs`

## How to Change Backend URL

To change the backend URL for all services in a project:

1. Open the appropriate `BackendSettings.cs` file
2. Modify the `BaseUrl` property:

```csharp
public static string BaseUrl { get; set; } = "http://your-new-backend-url:port";
```

3. Save the file
4. Rebuild the project

## Configuration Properties

Each `BackendSettings` class contains:

- `BaseUrl`: The base URL for all API calls (default: "http://127.0.0.1:5000")
- `TimeoutSeconds`: HTTP request timeout in seconds (default: 30)
- `EnableLogging`: Whether to enable detailed logging (default: true)

## Updated Services

The following services have been updated to use the centralized configuration:

### SafeExamBrowser

- `AptitudeService`
- `AuthenticationService`
- `CodingService`
- `TechnicalService`
- `FaceComparisonService`

### HRInterview

- `AuthenticationService`
- `HRInterviewService`

### TechnicalInterview111

- `AuthenticationService`
- `HRInterviewService`
- `TechnicalInterviewService`
- `VoiceCheckingService`
- `TestBackendConnection`

## Benefits

1. **Single Point of Change**: Update the backend URL in one place
2. **Consistency**: All services use the same configuration
3. **Maintainability**: Easier to manage and update
4. **Environment Support**: Easy to switch between development, staging, and production environments

## Example Usage

```csharp
// In any service constructor
public MyService()
{
    _httpClient = new HttpClient();
    _baseUrl = BackendSettings.BaseUrl; // Uses centralized configuration
    _httpClient.Timeout = TimeSpan.FromSeconds(BackendSettings.TimeoutSeconds);
}
```

## Migration Notes

All hardcoded `"http://127.0.0.1:5000"` URLs have been replaced with `BackendSettings.BaseUrl`. The timeout values have also been centralized to use `BackendSettings.TimeoutSeconds`.

## Troubleshooting

If you encounter issues:

1. Ensure the `BackendSettings.cs` file exists in your project's `Config` directory
2. Verify that the service is importing the correct namespace (e.g., `using SafeExamBrowser.Config;`)
3. Rebuild the project after making configuration changes
4. Check that the backend URL is accessible from your development environment
