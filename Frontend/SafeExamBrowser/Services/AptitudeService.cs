using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Linq;
using System.Text;
using SafeExamBrowser.Properties;
using SafeExamBrowser.Config;

namespace SafeExamBrowser.Services
{
    public class AptitudeService
    {
        private readonly HttpClient _httpClient;
        private readonly string _baseUrl;
        private List<BackendAptitudeQuestion> _cachedQuestions;
        private readonly object _cacheLock = new object();
        private DateTime _lastCacheUpdate = DateTime.MinValue;
        private readonly TimeSpan _cacheExpiration = TimeSpan.FromMinutes(5);
        private string _currentUserId;
        private string _currentToken;

        public AptitudeService()
        {
            _httpClient = new HttpClient();
            _baseUrl = BackendSettings.BaseUrl; // Use centralized configuration
            _httpClient.Timeout = TimeSpan.FromSeconds(BackendSettings.TimeoutSeconds);
            _cachedQuestions = new List<BackendAptitudeQuestion>();
            
            // Load stored authentication data
            LoadStoredAuthentication();
        }

        private void LoadStoredAuthentication()
        {
            try
            {
                _currentToken = Properties.Settings.Default.AuthToken;
                _currentUserId = Properties.Settings.Default.UserId;
                
                if (!string.IsNullOrEmpty(_currentToken) && !string.IsNullOrEmpty(_currentUserId))
                {
                    Console.WriteLine($"AptitudeService: Loaded stored authentication data");
                    Console.WriteLine($"User ID: {_currentUserId}");
                    
                    // Set authorization header
                    _httpClient.DefaultRequestHeaders.Authorization = 
                        new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _currentToken);
                }
                else
                {
                    Console.WriteLine("AptitudeService: No stored authentication data found");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"AptitudeService: Error loading stored authentication: {ex.Message}");
            }
        }

        public void SetUserCredentials(string userId, string token)
        {
            _currentUserId = userId;
            _currentToken = token;
            
            // Set authorization header for all requests
            if (!string.IsNullOrEmpty(_currentToken))
            {
                _httpClient.DefaultRequestHeaders.Authorization = 
                    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _currentToken);
            }
        }

        public bool IsAuthenticated()
        {
            return !string.IsNullOrEmpty(_currentToken) && !string.IsNullOrEmpty(_currentUserId);
        }

        public async Task<List<BackendAptitudeQuestion>> GetAptitudeQuestionsAsync()
        {
            if (string.IsNullOrEmpty(_currentUserId))
            {
                throw new InvalidOperationException("User ID not set. Please call SetUserCredentials first.");
            }

            // Check if cache is valid
            if (IsCacheValid())
            {
                Console.WriteLine($"AptitudeService: Using cached questions ({_cachedQuestions.Count} questions)");
                return _cachedQuestions;
            }
            
            Console.WriteLine($"AptitudeService: Cache invalid or empty, fetching fresh questions for user {_currentUserId}");

            const int maxRetries = 1;
            const int delayMilliseconds = 1000;

            for (int attempt = 0; attempt < maxRetries; attempt++)
            {
                try
                {
                    Console.WriteLine($"Attempt {attempt + 1} of {maxRetries} to fetch questions");
                    Console.WriteLine($"Connecting to: {_baseUrl}/aptitude/questions/{_currentUserId}");
                    
                    var response = await _httpClient.GetAsync($"{_baseUrl}/aptitude/questions/{_currentUserId}");
                    Console.WriteLine($"Response status: {response.StatusCode}");
                    
                    if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                    {
                        throw new UnauthorizedAccessException("Authentication required. Please login again.");
                    }
                    
                    response.EnsureSuccessStatusCode();
                    
                    var jsonString = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Response content length: {jsonString.Length}");
                    
                    var options = new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    };
                    
                    var questions = JsonSerializer.Deserialize<List<BackendAptitudeQuestion>>(jsonString, options);
                    
                    if (questions == null || !questions.Any())
                    {
                        throw new Exception("No questions received from backend");
                    }

                    Console.WriteLine($"AptitudeService: Successfully fetched {questions.Count} questions for user {_currentUserId}");
                    
                    if (questions.Count != 25)
                    {
                        Console.WriteLine($"AptitudeService: WARNING - Expected 25 questions, got {questions.Count}");
                    }
                    
                    // Update cache
                    lock (_cacheLock)
                    {
                        _cachedQuestions = questions;
                        _lastCacheUpdate = DateTime.Now;
                    }
                    
                    return questions;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error on attempt {attempt + 1}: {ex.Message}");
                    Console.WriteLine($"Stack trace: {ex.StackTrace}");
                    
                    if (attempt < maxRetries - 1)
                    {
                        await Task.Delay(delayMilliseconds * (attempt + 1));
                        continue;
                    }
                    
                    // On last attempt, return cached questions if available, otherwise empty list
                    if (_cachedQuestions.Any())
                    {
                        Console.WriteLine("Returning cached questions due to fetch failure");
                        return _cachedQuestions;
                    }
                    
                    Console.WriteLine("Returning empty list due to fetch failure and no cache");
                    return new List<BackendAptitudeQuestion>();
                }
            }

            return new List<BackendAptitudeQuestion>();
        }

        public async Task<bool> TestBackendConnectionAsync()
        {
            try
            {
                Console.WriteLine($"🔍 AptitudeService.TestBackendConnectionAsync: Testing connection to {_baseUrl}");
                
                var response = await _httpClient.GetAsync($"{_baseUrl}/docs");
                Console.WriteLine($"   Response status: {response.StatusCode}");
                
                if (response.IsSuccessStatusCode)
                {
                    Console.WriteLine("✅ Backend connection test successful");
                    return true;
                }
                else
                {
                    Console.WriteLine($"❌ Backend connection test failed: {response.StatusCode}");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Backend connection test error: {ex.Message}");
                return false;
            }
        }

        public async Task<bool> SaveAnswerAsync(string questionId, string selectedOption)
        {
            if (string.IsNullOrEmpty(_currentUserId))
            {
                Console.WriteLine($"❌ AptitudeService.SaveAnswerAsync: User ID is null or empty");
                throw new InvalidOperationException("User ID not set. Please call SetUserCredentials first.");
            }

            try
            {
                Console.WriteLine($"🔍 AptitudeService.SaveAnswerAsync: Starting save operation");
                Console.WriteLine($"   Question ID: {questionId}");
                Console.WriteLine($"   Selected Option: {selectedOption}");
                Console.WriteLine($"   User ID: {_currentUserId}");
                Console.WriteLine($"   Token present: {!string.IsNullOrEmpty(_currentToken)}");
                Console.WriteLine($"   Base URL: {_baseUrl}");

                var saveData = new
                {
                    question_id = questionId,
                    selected_option = selectedOption
                };

                var jsonData = JsonSerializer.Serialize(saveData);
                Console.WriteLine($"   JSON payload: {jsonData}");

                var content = new StringContent(
                    jsonData,
                    Encoding.UTF8,
                    "application/json");

                var requestUrl = $"{_baseUrl}/aptitude/save_answer/{_currentUserId}";
                Console.WriteLine($"   Request URL: {requestUrl}");
                Console.WriteLine($"   Authorization header: {(_httpClient.DefaultRequestHeaders.Authorization != null ? "Present" : "NULL")}");

                // Log the full request details
                Console.WriteLine($"   HTTP Method: POST");
                Console.WriteLine($"   Content-Type: {content.Headers.ContentType}");
                Console.WriteLine($"   Content-Length: {content.Headers.ContentLength}");

                // Use the userId as-is (backend now supports both email and ObjectId)
                Console.WriteLine($"🚀 AptitudeService.SaveAnswerAsync: Sending HTTP request...");
                var response = await _httpClient.PostAsync(requestUrl, content);
                
                Console.WriteLine($"📡 AptitudeService.SaveAnswerAsync: Response received");
                Console.WriteLine($"   Status Code: {response.StatusCode}");
                Console.WriteLine($"   Is Success: {response.IsSuccessStatusCode}");
                
                if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                {
                    Console.WriteLine($"❌ AptitudeService.SaveAnswerAsync: Unauthorized - Authentication required");
                    throw new UnauthorizedAccessException("Authentication required. Please login again.");
                }
                
                response.EnsureSuccessStatusCode();
                
                var responseContent = await response.Content.ReadAsStringAsync();
                Console.WriteLine($"✅ AptitudeService.SaveAnswerAsync: Answer saved successfully");
                Console.WriteLine($"   Response content: {responseContent}");
                
                return true;
            }
            catch (HttpRequestException ex)
            {
                Console.WriteLine($"❌ AptitudeService.SaveAnswerAsync: HTTP Request Exception");
                Console.WriteLine($"   Error: {ex.Message}");
                Console.WriteLine($"   Inner Exception: {ex.InnerException?.Message}");
                return false;
            }
            catch (TaskCanceledException ex)
            {
                Console.WriteLine($"❌ AptitudeService.SaveAnswerAsync: Request Timeout");
                Console.WriteLine($"   Error: {ex.Message}");
                return false;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ AptitudeService.SaveAnswerAsync: General Exception");
                Console.WriteLine($"   Error: {ex.Message}");
                Console.WriteLine($"   Stack Trace: {ex.StackTrace}");
                return false;
            }
        }

        public async Task<AptitudeVerificationResult> VerifyAnswersAsync()
        {
            if (string.IsNullOrEmpty(_currentUserId))
            {
                throw new InvalidOperationException("User ID not set. Please call SetUserCredentials first.");
            }

            try
            {
                Console.WriteLine($"AptitudeService: Verifying answers for user {_currentUserId}");

                var response = await _httpClient.PostAsync($"{_baseUrl}/aptitude/verify_answers/{_currentUserId}", null);
                
                if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                {
                    throw new UnauthorizedAccessException("Authentication required. Please login again.");
                }
                
                response.EnsureSuccessStatusCode();
                
                var jsonString = await response.Content.ReadAsStringAsync();
                Console.WriteLine($"AptitudeService: Verification response: {jsonString}");
                
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };
                
                var result = JsonSerializer.Deserialize<AptitudeVerificationResult>(jsonString, options);
                
                Console.WriteLine($"AptitudeService: Verification completed - Status: {result?.Status}, Round1: {result?.Round1Status}");
                
                return result;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"AptitudeService: Error verifying answers: {ex.Message}");
                throw;
            }
        }

        public async Task<UserAnswersResponse> GetUserAnswersAsync()
        {
            if (string.IsNullOrEmpty(_currentUserId))
            {
                throw new InvalidOperationException("User ID not set. Please call SetUserCredentials first.");
            }

            try
            {
                Console.WriteLine($"AptitudeService: Getting saved answers for user {_currentUserId}");

                var response = await _httpClient.GetAsync($"{_baseUrl}/aptitude/user_answers/{_currentUserId}");
                
                if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                {
                    throw new UnauthorizedAccessException("Authentication required. Please login again.");
                }
                
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    Console.WriteLine($"AptitudeService: No saved answers found for user {_currentUserId}");
                    return new UserAnswersResponse
                    {
                        UserId = _currentUserId,
                        Questions = new List<UserQuestion>()
                    };
                }
                
                response.EnsureSuccessStatusCode();
                
                var jsonString = await response.Content.ReadAsStringAsync();
                Console.WriteLine($"AptitudeService: User answers response: {jsonString}");
                
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };
                
                var result = JsonSerializer.Deserialize<UserAnswersResponse>(jsonString, options);
                
                Console.WriteLine($"AptitudeService: Retrieved {result?.Questions?.Count ?? 0} saved answers for user {_currentUserId}");
                
                return result;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"AptitudeService: Error getting user answers: {ex.Message}");
                throw;
            }
        }

        private bool IsCacheValid()
        {
            lock (_cacheLock)
            {
                return _cachedQuestions.Any() && 
                       DateTime.Now - _lastCacheUpdate < _cacheExpiration;
            }
        }

        public void ClearCache()
        {
            lock (_cacheLock)
            {
                _cachedQuestions.Clear();
                _lastCacheUpdate = DateTime.MinValue;
            }
        }

        public void Dispose()
        {
            _httpClient?.Dispose();
        }
    }

    public class BackendAptitudeQuestion
    {
        [JsonPropertyName("question_id")]
        public string Id { get; set; }

        [JsonPropertyName("question")]
        public string Question { get; set; }

        [JsonPropertyName("question_img")]
        public string QuestionImg { get; set; }

        [JsonPropertyName("options")]
        public Dictionary<string, OptionData> Options { get; set; }
    }



    public class AptitudeVerificationResult
    {
        [JsonPropertyName("status")]
        public string Status { get; set; }

        [JsonPropertyName("round_1_status")]
        public string Round1Status { get; set; }

        [JsonPropertyName("round_1_progress")]
        public string Round1Progress { get; set; }
    }

} 