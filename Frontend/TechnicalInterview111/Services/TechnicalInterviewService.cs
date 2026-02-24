using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Text.Json;
using System.IO;
using TechnicalInterview111.Config;

namespace TechnicalInterview111.Services
{
    public class TechnicalInterviewService
    {
        private readonly HttpClient _httpClient;
        private readonly string _baseUrl;
        private readonly AuthenticationService _authService;

        public TechnicalInterviewService(AuthenticationService authService = null)
        {
            _httpClient = new HttpClient();
            _baseUrl = BackendSettings.BaseUrl; // Use centralized configuration
            _httpClient.Timeout = TimeSpan.FromSeconds(BackendSettings.TimeoutSeconds);
            _authService = authService;
        }

        public class QuestionData
        {
            public string questionId { get; set; }
            public string question { get; set; }
            public string answerUrl { get; set; }
        }

        public class QuestionsResponse
        {
            public string message { get; set; }
            public List<QuestionData> questions { get; set; }
            public int total { get; set; }
        }

        public async Task<List<QuestionData>> GetTechnicalQuestionsAsync(string userId)
        {
            try
            {
                Console.WriteLine($"Fetching technical questions for user: {userId}");
                
                var url = $"{_baseUrl}/tech-interview/questions/{userId}";
                Console.WriteLine($"Request URL: {url}");

                // Create a new request message to avoid header conflicts
                var request = new HttpRequestMessage(HttpMethod.Get, url);
                
                // Add authorization header if available
                if (_authService != null && _authService.IsAuthenticated())
                {
                    var token = _authService.GetAccessToken();
                    request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                    Console.WriteLine($"Added authorization header for questions request");
                }
                else
                {
                    Console.WriteLine($"No authentication service available or user not authenticated");
                }

                var response = await _httpClient.SendAsync(request);
                
                if (response.IsSuccessStatusCode)
                {
                    var jsonResponse = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Response received: {jsonResponse}");

                    var questionsResponse = JsonSerializer.Deserialize<QuestionsResponse>(jsonResponse, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });

                    if (questionsResponse?.questions != null)
                    {
                        Console.WriteLine($"Successfully fetched {questionsResponse.questions.Count} questions");
                        return questionsResponse.questions;
                    }
                    else
                    {
                        Console.WriteLine("No questions found in response");
                        return new List<QuestionData>();
                    }
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Error response: {response.StatusCode} - {errorContent}");
                    throw new Exception($"Failed to fetch questions. Status: {response.StatusCode}, Error: {errorContent}");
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
            catch (Exception ex)
            {
                Console.WriteLine($"Unexpected error: {ex.Message}");
                throw new Exception($"An unexpected error occurred: {ex.Message}");
            }
        }

        public async Task<bool> CheckRound1EligibilityAsync(string userId)
        {
            try
            {
                Console.WriteLine($"Checking Round 1 eligibility for user: {userId}");
                
                var url = $"{_baseUrl}/tech-interview/questions/{userId}";
                Console.WriteLine($"Request URL: {url}");

                // Add authorization header if available
                if (_authService != null && _authService.IsAuthenticated())
                {
                    var token = _authService.GetAccessToken();
                    _httpClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                }

                var response = await _httpClient.GetAsync(url);
                
                if (response.IsSuccessStatusCode)
                {
                    // User is eligible - Round 1 completed and passed
                    Console.WriteLine("User is eligible for technical interview");
                    return true;
                }
                else if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Round 1 eligibility check failed: {errorContent}");
                    
                    // Parse the error message to show specific reason
                    if (errorContent.Contains("You must complete Round 1 first"))
                    {
                        throw new Exception("You must complete Round 1 first before proceeding to the Technical Interview.");
                    }
                    else if (errorContent.Contains("You must pass Round 1 overall"))
                    {
                        throw new Exception("You must pass Round 1 overall to proceed to the Technical Interview.");
                    }
                    else
                    {
                        throw new Exception("You are not eligible for the Technical Interview. Please complete Round 1 first.");
                    }
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Error checking eligibility: {response.StatusCode} - {errorContent}");
                    throw new Exception($"Failed to check eligibility. Status: {response.StatusCode}, Error: {errorContent}");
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
            catch (Exception ex)
            {
                // Re-throw the specific Round 1 eligibility exceptions
                if (ex.Message.Contains("Round 1") || ex.Message.Contains("eligibility"))
                {
                    throw;
                }
                Console.WriteLine($"Unexpected error: {ex.Message}");
                throw new Exception($"An unexpected error occurred: {ex.Message}");
            }
        }

        public async Task<string> UploadAudioAnswerAsync(string userId, string questionId, byte[] audioData, string fileName)
        {
            try
            {
                Console.WriteLine($"Uploading audio answer for user: {userId}, question: {questionId}");
                
                var url = $"{_baseUrl}/tech-interview/upload-audio";
                Console.WriteLine($"Request URL: {url}");

                // Create multipart form data
                using var formData = new MultipartFormDataContent();
                
                // Add the audio file
                var audioContent = new ByteArrayContent(audioData);
                audioContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("audio/mpeg");
                formData.Add(audioContent, "audio_file", fileName);
                
                // Add user_id and question_id
                formData.Add(new StringContent(userId), "user_id");
                formData.Add(new StringContent(questionId), "question_id");

                // Create a new request message to avoid header conflicts
                var request = new HttpRequestMessage(HttpMethod.Post, url)
                {
                    Content = formData
                };
                
                // Add authorization header if available
                if (_authService != null && _authService.IsAuthenticated())
                {
                    var token = _authService.GetAccessToken();
                    request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                    Console.WriteLine($"Added authorization header for audio upload request");
                }
                else
                {
                    Console.WriteLine($"No authentication service available or user not authenticated");
                }

                var response = await _httpClient.SendAsync(request);
                
                if (response.IsSuccessStatusCode)
                {
                    var jsonResponse = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Audio upload response: {jsonResponse}");

                    var uploadResponse = JsonSerializer.Deserialize<AudioUploadResponse>(jsonResponse, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });

                    Console.WriteLine($"Audio uploaded successfully. URL: {uploadResponse?.audio_url}");
                    return uploadResponse?.audio_url ?? "";
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Audio upload error: {response.StatusCode} - {errorContent}");
                    
                    // Try to parse the error response for more details
                    string detailedError = errorContent;
                    try
                    {
                        var errorResponse = JsonSerializer.Deserialize<ErrorResponse>(errorContent, new JsonSerializerOptions
                        {
                            PropertyNameCaseInsensitive = true
                        });
                        if (errorResponse?.detail != null)
                        {
                            detailedError = errorResponse.detail;
                        }
                    }
                    catch
                    {
                        // If JSON parsing fails, use the raw error content
                        detailedError = errorContent;
                    }
                    
                    throw new Exception($"Failed to upload audio. Status: {response.StatusCode}, Error: {detailedError}");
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
            catch (Exception ex)
            {
                Console.WriteLine($"Unexpected error: {ex.Message}");
                throw new Exception($"An unexpected error occurred: {ex.Message}");
            }
        }

        public class AudioUploadResponse
        {
            public string message { get; set; }
            public string audio_url { get; set; }
            public string user_id { get; set; }
            public string question_id { get; set; }
        }

        public class ErrorResponse
        {
            public string detail { get; set; }
        }

        public class EvaluationResult
        {
            public string questionId { get; set; }
            public string question { get; set; }
            public string audioUrl { get; set; }
            public double score { get; set; }
            public string summary { get; set; }
        }

        public class EvaluationResponse
        {
            public string message { get; set; }
            public string user_id { get; set; }
            public int total_questions_evaluated { get; set; }
            public double average_score { get; set; }
            public string performance_level { get; set; }
            public string technical_interview_status { get; set; }
            public List<EvaluationResult> evaluation_results { get; set; }
            public DetailedScores detailed_scores { get; set; }
        }

        public class DetailedScores
        {
            public int excellent_answers { get; set; }
            public int good_answers { get; set; }
            public int fair_answers { get; set; }
            public int poor_answers { get; set; }
        }

        public async Task<EvaluationResponse> EvaluateAnswersAsync(string userId)
        {
            try
            {
                Console.WriteLine($"Evaluating technical interview answers for user: {userId}");
                
                var url = $"{_baseUrl}/tech-interview/evaluate-answers/{userId}";
                Console.WriteLine($"Request URL: {url}");

                // Create a new request message to avoid header conflicts
                var request = new HttpRequestMessage(HttpMethod.Post, url);
                
                // Add authorization header if available
                if (_authService != null && _authService.IsAuthenticated())
                {
                    var token = _authService.GetAccessToken();
                    request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                    Console.WriteLine($"Added authorization header for evaluation request");
                }
                else
                {
                    Console.WriteLine($"No authentication service available or user not authenticated");
                }

                var response = await _httpClient.SendAsync(request);
                
                if (response.IsSuccessStatusCode)
                {
                    var jsonResponse = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Evaluation response: {jsonResponse}");

                    var evaluationResponse = JsonSerializer.Deserialize<EvaluationResponse>(jsonResponse, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });

                    Console.WriteLine($"Evaluation completed successfully. Average score: {evaluationResponse?.average_score}");
                    return evaluationResponse;
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Evaluation error: {response.StatusCode} - {errorContent}");
                    
                    // Try to parse the error response for more details
                    string detailedError = errorContent;
                    try
                    {
                        var errorResponse = JsonSerializer.Deserialize<ErrorResponse>(errorContent, new JsonSerializerOptions
                        {
                            PropertyNameCaseInsensitive = true
                        });
                        if (errorResponse?.detail != null)
                        {
                            detailedError = errorResponse.detail;
                        }
                    }
                    catch
                    {
                        // If JSON parsing fails, use the raw error content
                        detailedError = errorContent;
                    }
                    
                    throw new Exception($"Failed to evaluate answers. Status: {response.StatusCode}, Error: {detailedError}");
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