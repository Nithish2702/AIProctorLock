using System;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Text.Json;
using System.IO;
using System.Net.Http.Headers;
using System.Collections.Generic;
using TechnicalInterview111.Config;

namespace TechnicalInterview111.Services
{
    public class VoiceCheckingService
    {
        private HttpClient _httpClient;
        private readonly string _baseUrl;
        private readonly AuthenticationService _authService;

        public VoiceCheckingService(AuthenticationService authService = null)
        {
            _httpClient = new HttpClient();
            _baseUrl = BackendSettings.BaseUrl; // Use centralized configuration
            _httpClient.Timeout = TimeSpan.FromSeconds(60); // Longer timeout for audio processing
            _authService = authService ?? AuthenticationService.SharedInstance;
        }

        public class VoiceCheckResponse
        {
            public double similarity_score { get; set; }
            public string transcribed_text { get; set; }
            public string reference_text { get; set; }
            public double accuracy_percentage { get; set; }
            public bool is_acceptable { get; set; }
            public Dictionary<string, object> details { get; set; }
        }

        public class VoiceCheckStatusResponse
        {
            public string status { get; set; }
            public double min_db { get; set; }
            public double max_db { get; set; }
            public string description { get; set; }
        }

        public async Task<VoiceCheckResponse> CheckVoiceFromAudioAsync(Stream audioStream, string fileName)
        {
            try
            {
                // Ensure HttpClient is available
                EnsureHttpClientAvailable();

                // Get user ID from authentication service
                string userId = _authService.GetUserId();
                string debugMessage = $"VoiceCheckingService: Auth service is null: {_authService == null}";
                Console.WriteLine(debugMessage);
                
                debugMessage = $"VoiceCheckingService: Auth service is authenticated: {_authService?.IsAuthenticated()}";
                Console.WriteLine(debugMessage);
                
                debugMessage = $"VoiceCheckingService: User ID from auth service: {userId}";
                Console.WriteLine(debugMessage);
                
                if (string.IsNullOrEmpty(userId))
                {
                    throw new InvalidOperationException("User ID not available. Please ensure you are logged in.");
                }

                // Create multipart form data
                using var formData = new MultipartFormDataContent();
                
                // Add user_id as form field
                formData.Add(new StringContent(userId), "user_id");
                
                // Add audio file
                var fileContent = new StreamContent(audioStream);
                fileContent.Headers.ContentType = new MediaTypeHeaderValue("audio/mpeg"); // For MP3 files
                formData.Add(fileContent, "audio_file", fileName);

                // Add authorization header if available
                string accessToken = _authService.GetAccessToken();
                if (!string.IsNullOrEmpty(accessToken))
                {
                    _httpClient.DefaultRequestHeaders.Authorization = 
                        new AuthenticationHeaderValue("Bearer", accessToken);
                }

                // Make the API call
                var url = $"{_baseUrl}/voice-checking/check-voice-file";
                Console.WriteLine($"Calling voice check API: {url}");
                Console.WriteLine($"User ID: {userId}");
                Console.WriteLine($"File name: {fileName}");

                var response = await _httpClient.PostAsync(url, formData);
                
                if (response.IsSuccessStatusCode)
                {
                    var responseContent = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Voice check response: {responseContent}");
                    
                    var voiceCheckResponse = JsonSerializer.Deserialize<VoiceCheckResponse>(responseContent);
                    return voiceCheckResponse;
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Voice check failed with status {response.StatusCode}: {errorContent}");
                    throw new HttpRequestException($"Voice check failed: {response.StatusCode} - {errorContent}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in voice check API call: {ex.Message}");
                throw;
            }
        }

        private void EnsureHttpClientAvailable()
        {
            if (_httpClient == null)
            {
                _httpClient = new HttpClient();
                _httpClient.Timeout = TimeSpan.FromSeconds(60); // Longer timeout for audio processing
            }
        }

        public async Task<VoiceCheckStatusResponse> GetVoiceCheckStatusAsync()
        {
            try
            {
                // Ensure HttpClient is available
                EnsureHttpClientAvailable();

                var url = $"{_baseUrl}/voice-check/status";
                var response = await _httpClient.GetAsync(url);
                
                if (response.IsSuccessStatusCode)
                {
                    var responseContent = await response.Content.ReadAsStringAsync();
                    return JsonSerializer.Deserialize<VoiceCheckStatusResponse>(responseContent);
                }
                else
                {
                    throw new HttpRequestException($"Failed to get voice check status: {response.StatusCode}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error getting voice check status: {ex.Message}");
                throw;
            }
        }

        public void Dispose()
        {
            // Only dispose if not already disposed
            if (_httpClient != null)
            {
                _httpClient.Dispose();
                _httpClient = null;
            }
        }
    }
} 