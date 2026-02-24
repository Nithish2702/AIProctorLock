using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Text.Json;
using System.Windows;
using System.Net.Http.Headers;
using HRInterview.Config;
 
namespace HRInterview.Services
{
    public class HRInterviewService
    {
        private readonly HttpClient _httpClient;
        private readonly string _baseUrl;
        private readonly AuthenticationService _authService;
 
        public HRInterviewService(AuthenticationService authService = null)
        {
            _httpClient = new HttpClient();
            _baseUrl = BackendSettings.BaseUrl; // Use centralized configuration
            _httpClient.Timeout = TimeSpan.FromSeconds(BackendSettings.TimeoutSeconds);
            _authService = authService;
        }
 
        public class QuestionData
        {
            public string question_id { get; set; }
            public string question { get; set; }
            public string answerUrl { get; set; }
        }
 
        public class QuestionsResponse
        {
            public string userId { get; set; }
            public List<QuestionData> questions { get; set; }
            public int questionCount { get; set; }
        }
 
        public async Task<List<QuestionData>> GetHRQuestionsAsync(string userId)
        {
            try
            {
                Console.WriteLine($"HR Interview Service: GetHRQuestionsAsync - User ID: {userId}");
                var url = $"{_baseUrl}/hr-interview/user-questions/{userId}";
                Console.WriteLine($"HR Interview Service: Request URL: {url}");
                
                // Clear any existing authorization header
                _httpClient.DefaultRequestHeaders.Authorization = null;
                
                // Add authorization header if available
                if (_authService != null && _authService.IsAuthenticated())
                {
                    var token = _authService.GetAccessToken();
                    Console.WriteLine($"HR Interview Service: Adding auth header - Token: {token?.Substring(0, Math.Min(20, token?.Length ?? 0))}...");
                    _httpClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                }
                else
                {
                    Console.WriteLine("HR Interview Service: No valid authentication token available");
                    throw new Exception("No valid authentication token available");
                }
 
                                Console.WriteLine($"HR Interview Service: Sending GET request...");
                var response = await _httpClient.GetAsync(url);
                Console.WriteLine($"HR Interview Service: Response status: {response.StatusCode}");
               
                if (response.IsSuccessStatusCode)
                {
                    var jsonResponse = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"HR Interview Service: Response received: {jsonResponse}");

                    var questionsResponse = JsonSerializer.Deserialize<QuestionsResponse>(jsonResponse, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });

                    if (questionsResponse?.questions != null)
                    {
                        Console.WriteLine($"HR Interview Service: Successfully fetched {questionsResponse.questions.Count} HR questions");
                        return questionsResponse.questions;
                    }
                    else
                    {
                        Console.WriteLine("HR Interview Service: No HR questions found in response");
                        return new List<QuestionData>();
                    }
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"HR Interview Service: Error response: {response.StatusCode} - {errorContent}");
                    throw new Exception($"Failed to fetch HR questions. Status: {response.StatusCode}, Error: {errorContent}");
                }
            }
            catch (HttpRequestException ex)
            {
                Console.WriteLine($"HTTP request error: {ex.Message}");
                throw new Exception($"Failed to connect to backend server. Please ensure the backend is running on {_baseUrl}");
            }
            catch (TaskCanceledException ex)
            {
                Console.WriteLine($"Request timeout: {ex.Message}");
                throw new Exception("Request timed out. Please check your connection and try again.");
            }
            catch (JsonException ex)
            {
                Console.WriteLine($"JSON parsing error: {ex.Message}");
                throw new Exception("Failed to parse response from server.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Unexpected error: {ex.Message}");
                throw new Exception($"An unexpected error occurred: {ex.Message}");
            }
        }
 
        public async Task<bool> AssignHRQuestionsAsync(string userId)
        {
            try
            {
                Console.WriteLine($"HR Interview Service: AssignHRQuestionsAsync - User ID: {userId}");
                var url = $"{_baseUrl}/hr-interview/assign-questions/{userId}";
                Console.WriteLine($"HR Interview Service: Request URL: {url}");
                
                // Clear any existing authorization header
                _httpClient.DefaultRequestHeaders.Authorization = null;
                
                // Add authorization header if available
                if (_authService != null && _authService.IsAuthenticated())
                {
                    var token = _authService.GetAccessToken();
                    Console.WriteLine($"HR Interview Service: Adding auth header - Token: {token?.Substring(0, Math.Min(20, token?.Length ?? 0))}...");
                    _httpClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                }
                else
                {
                    Console.WriteLine("HR Interview Service: No valid authentication token available");
                    throw new Exception("No valid authentication token available");
                }
 
                Console.WriteLine($"HR Interview Service: Sending POST request...");
                var response = await _httpClient.PostAsync(url, null);
                Console.WriteLine($"HR Interview Service: Response status: {response.StatusCode}");
               
                if (response.IsSuccessStatusCode)
                {
                    var jsonResponse = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"HR Interview Service: Assignment response: {jsonResponse}");
                    return true;
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"HR Interview Service: Error response: {response.StatusCode} - {errorContent}");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error assigning HR questions: {ex.Message}");
                return false;
            }
        }
 
        public async Task<string> UploadAudioAnswerAsync(string userId, string questionId, byte[] audioData, string fileName)
        {
            try
            {
                // Debug: Check audio data
                if (audioData == null)
                {
                    throw new Exception("Audio data is null");
                }
                if (audioData.Length == 0)
                {
                    throw new Exception("Audio data is empty");
                }
               
                Console.WriteLine($"HRInterviewService: Audio data received - {audioData.Length} bytes, fileName: {fileName}");
 
                var url = $"{_baseUrl}/hr-interview/upload-audio";
               
                // Clear any existing authorization header
                _httpClient.DefaultRequestHeaders.Authorization = null;
               
                // Add authorization header if available
                if (_authService != null && _authService.IsAuthenticated())
                {
                    var token = _authService.GetAccessToken();
                    _httpClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                }
                else
                {
                    throw new Exception("No valid authentication token available");
                }
 
                using var formData = new MultipartFormDataContent();
               
                // Add the audio file with proper content type
                var audioContent = new ByteArrayContent(audioData);
                audioContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("audio/mpeg");
                formData.Add(audioContent, "audio_file", fileName);
               
                // Add user_id and question_id
                formData.Add(new StringContent(userId), "user_id");
                formData.Add(new StringContent(questionId), "question_id");
 
                var response = await _httpClient.PostAsync(url, formData);
               
                if (response.IsSuccessStatusCode)
                {
                    var jsonResponse = await response.Content.ReadAsStringAsync();
                    var responseData = JsonSerializer.Deserialize<JsonElement>(jsonResponse);
                   
                    if (responseData.TryGetProperty("audio_url", out var audioUrlElement))
                    {
                        return audioUrlElement.GetString();
                    }
                    else
                    {
                        throw new Exception("No audio URL found in response");
                    }
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    string detailedError = errorContent;
                    try
                    {
                        var errorResponse = JsonSerializer.Deserialize<ErrorResponse>(errorContent, new JsonSerializerOptions
                        {
                            PropertyNameCaseInsensitive = true
                        });
                        detailedError = errorResponse?.detail ?? errorContent;
                    }
                    catch
                    {
                        // If parsing fails, use the raw content
                        detailedError = errorContent;
                    }
                    throw new Exception($"Failed to upload audio. Status: {response.StatusCode}, Error: {detailedError}");
                }
            }
            catch (HttpRequestException ex)
            {
                throw new Exception($"Failed to connect to backend server. Please ensure the backend is running on {_baseUrl}. Error: {ex.Message}");
            }
            catch (TaskCanceledException ex)
            {
                throw new Exception($"Request timeout. Please try again. Error: {ex.Message}");
            }
            catch (Exception ex)
            {
                throw new Exception($"Error uploading audio: {ex.Message}");
            }
        }
 
        public class ErrorResponse
        {
            public string detail { get; set; }
        }
 
        public class EvaluationResult
        {
            public string message { get; set; }
            public string user_id { get; set; }
            public int total_questions_evaluated { get; set; }
            public double average_score { get; set; }
            public string performance_level { get; set; }
            public string hr_interview_status { get; set; }
            public List<object> evaluation_results { get; set; }
            public DetailedScores detailed_scores { get; set; }
        }

        public class DetailedScores
        {
            public int excellent_answers { get; set; }
            public int good_answers { get; set; }
            public int fair_answers { get; set; }
            public int poor_answers { get; set; }
        }
 
        public async Task<EvaluationResult> EvaluateAnswersAsync(string userId)
        {
            try
            {
                var url = $"{_baseUrl}/hr-interview/evaluate-answers/{userId}";
               
                // Clear any existing authorization header
                _httpClient.DefaultRequestHeaders.Authorization = null;
               
                // Add authorization header if available
                if (_authService != null && _authService.IsAuthenticated())
                {
                    var token = _authService.GetAccessToken();
                    _httpClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                }
                else
                {
                    throw new Exception("No valid authentication token available");
                }
 
                var response = await _httpClient.PostAsync(url, null);
               
                if (response.IsSuccessStatusCode)
                {
                    var jsonResponse = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Evaluation response: {jsonResponse}");
 
                    var evaluationResult = JsonSerializer.Deserialize<EvaluationResult>(jsonResponse, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });
 
                    if (evaluationResult != null)
                    {
                        Console.WriteLine($"Successfully evaluated HR interview answers. Average score: {evaluationResult.average_score}");
                        return evaluationResult;
                    }
                    else
                    {
                        throw new Exception("Failed to parse evaluation response");
                    }
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Error response: {response.StatusCode} - {errorContent}");
                    throw new Exception($"Failed to evaluate answers. Status: {response.StatusCode}, Error: {errorContent}");
                }
            }
            catch (HttpRequestException ex)
            {
                Console.WriteLine($"HTTP request error: {ex.Message}");
                throw new Exception($"Failed to connect to backend server. Please ensure the backend is running on {_baseUrl}");
            }
            catch (TaskCanceledException ex)
            {
                Console.WriteLine($"Request timeout: {ex.Message}");
                throw new Exception("Request timed out. Please check your connection and try again.");
            }
            catch (JsonException ex)
            {
                Console.WriteLine($"JSON parsing error: {ex.Message}");
                throw new Exception("Failed to parse response from server.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Unexpected error: {ex.Message}");
                throw new Exception($"An unexpected error occurred: {ex.Message}");
            }
        }
 
        public void Dispose()
        {
            _httpClient?.Dispose();
        }
    }
}
 