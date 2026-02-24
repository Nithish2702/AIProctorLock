using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Text.Json;
using TechnicalInterview111.Config;
 
namespace TechnicalInterview111.Services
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
            public string questionId { get; set; }
            public string question { get; set; }
            public string answerUrl { get; set; }
        }
 
        public class QuestionsResponse
        {
            public string userId { get; set; }
            public List<QuestionData> questions { get; set; }
            public int questionCount { get; set; }
        }
 
        public async Task<List<string>> GetHRQuestionsAsync(string userId)
        {
            try
            {
                Console.WriteLine($"Fetching HR questions for user: {userId}");
               
                var url = $"{_baseUrl}/hr-interview/user-questions/{userId}";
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
                    var jsonResponse = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Response received: {jsonResponse}");
 
                    var questionsResponse = JsonSerializer.Deserialize<QuestionsResponse>(jsonResponse, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });
 
                    if (questionsResponse?.questions != null)
                    {
                        var questions = new List<string>();
                        foreach (var questionData in questionsResponse.questions)
                        {
                            questions.Add(questionData.question);
                        }
 
                        Console.WriteLine($"Successfully fetched {questions.Count} HR questions");
                        return questions;
                    }
                    else
                    {
                        Console.WriteLine("No HR questions found in response");
                        return new List<string>();
                    }
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Error response: {response.StatusCode} - {errorContent}");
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
                Console.WriteLine($"Assigning HR questions for user: {userId}");
               
                var url = $"{_baseUrl}/hr-interview/assign-questions/{userId}";
                Console.WriteLine($"Request URL: {url}");
 
                // Add authorization header if available
                if (_authService != null && _authService.IsAuthenticated())
                {
                    var token = _authService.GetAccessToken();
                    _httpClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                }
 
                var response = await _httpClient.PostAsync(url, null);
               
                if (response.IsSuccessStatusCode)
                {
                    var jsonResponse = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Assignment response: {jsonResponse}");
                    return true;
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Error response: {response.StatusCode} - {errorContent}");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error assigning HR questions: {ex.Message}");
                return false;
            }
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
            public string hr_interview_status { get; set; }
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
 
        public class ErrorResponse
        {
            public string detail { get; set; }
        }
 
        public async Task<EvaluationResponse> EvaluateAnswersAsync(string userId)
        {
            try
            {
                Console.WriteLine($"Evaluating HR interview answers for user: {userId}");
               
                var url = $"{_baseUrl}/hr-interview/evaluate-answers/{userId}";
                Console.WriteLine($"Request URL: {url}");
 
                // Add authorization header if available
                if (_authService != null && _authService.IsAuthenticated())
                {
                    var token = _authService.GetAccessToken();
                    _httpClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                }
 
                var response = await _httpClient.PostAsync(url, null);
               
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
 