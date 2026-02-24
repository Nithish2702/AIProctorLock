using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Linq;
using SafeExamBrowser.Properties;
using System.Text;
using SafeExamBrowser.Config;

namespace SafeExamBrowser.Services
{
    public class TechnicalService
    {
        private readonly HttpClient _httpClient;
        private readonly string _baseUrl;
        private List<BackendTechnicalQuestion> _cachedQuestions;
        private readonly object _cacheLock = new object();
        private DateTime _lastCacheUpdate = DateTime.MinValue;
        private readonly TimeSpan _cacheExpiration = TimeSpan.FromMinutes(5);
        private string _currentUserId;
        private string _currentToken;

        public TechnicalService()
        {
            _httpClient = new HttpClient();
            _baseUrl = BackendSettings.BaseUrl; // Use centralized configuration
            _httpClient.Timeout = TimeSpan.FromSeconds(BackendSettings.TimeoutSeconds);
            _cachedQuestions = new List<BackendTechnicalQuestion>();
            
            // Load stored authentication data
            LoadStoredAuthentication();
        }

        private void LoadStoredAuthentication()
        {
            try
            {
                var token = Properties.Settings.Default.AuthToken;
                var userId = Properties.Settings.Default.UserId;
                
                if (!string.IsNullOrEmpty(token) && !string.IsNullOrEmpty(userId))
                {
                    Console.WriteLine($"TechnicalService: Loaded stored authentication data");
                    Console.WriteLine($"User ID: {userId}");
                    
                    // Set both the stored values and the current values
                    _currentUserId = userId;
                    _currentToken = token;
                    
                    // Set authorization header
                    _httpClient.DefaultRequestHeaders.Authorization = 
                        new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                }
                else
                {
                    Console.WriteLine("TechnicalService: No stored authentication data found");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"TechnicalService: Error loading stored authentication: {ex.Message}");
            }
        }

        public async Task<List<BackendTechnicalQuestion>> GetTechnicalQuestionsAsync()
        {
            // Check if cache is valid
            if (IsCacheValid())
            {
                Console.WriteLine($"TechnicalService: Using cached questions ({_cachedQuestions.Count} questions)");
                return _cachedQuestions;
            }
            
            Console.WriteLine($"TechnicalService: Cache invalid or empty, fetching fresh questions for user {_currentUserId}");
            
            // Check if user is authenticated
            if (!IsAuthenticated() || string.IsNullOrEmpty(_currentUserId))
            {
                throw new UnauthorizedAccessException("Authentication required. Please login first.");
            }

            const int maxRetries = 1; // Reduced to prevent multiple requests
            const int delayMilliseconds = 1000;

            for (int attempt = 0; attempt < maxRetries; attempt++)
            {
                try
                {
                    Console.WriteLine($"Attempt {attempt + 1} of {maxRetries} to fetch technical questions");
                    Console.WriteLine($"Connecting to: {_baseUrl}/technical/questions/{_currentUserId}");
                    
                    var response = await _httpClient.GetAsync($"{_baseUrl}/technical/questions/{_currentUserId}");
                    Console.WriteLine($"Response status: {response.StatusCode}");
                    
                    response.EnsureSuccessStatusCode();
                    
                    var jsonString = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Response content length: {jsonString.Length}");
                    
                    var options = new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    };
                    
                    var questions = JsonSerializer.Deserialize<List<BackendTechnicalQuestion>>(jsonString, options);
                    
                    if (questions == null || !questions.Any())
                    {
                        throw new Exception("No technical questions received from backend");
                    }

                    Console.WriteLine($"TechnicalService: Successfully fetched {questions.Count} technical questions for user {_currentUserId}");
                    
                    if (questions.Count != 25)
                    {
                        Console.WriteLine($"TechnicalService: WARNING - Expected 25 questions, got {questions.Count}");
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
                        await Task.Delay(delayMilliseconds * (attempt + 1)); // Exponential backoff
                        continue;
                    }
                    
                    // On last attempt, return cached questions if available, otherwise empty list
                    if (_cachedQuestions.Any())
                    {
                        Console.WriteLine("Returning cached technical questions due to fetch failure");
                        return _cachedQuestions;
                    }
                    
                    Console.WriteLine("Returning empty list due to fetch failure and no cache");
                    return new List<BackendTechnicalQuestion>();
                }
            }

            return new List<BackendTechnicalQuestion>();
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

        public bool IsAuthenticated()
        {
            var token = Properties.Settings.Default.AuthToken;
            var userId = Properties.Settings.Default.UserId;
            return !string.IsNullOrEmpty(token) && !string.IsNullOrEmpty(userId);
        }

        public void SetUserCredentials(string userId, string token)
        {
            _currentUserId = userId;
            _currentToken = token;
            if (!string.IsNullOrEmpty(_currentToken))
            {
                _httpClient.DefaultRequestHeaders.Authorization =
                    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _currentToken);
            }
        }

        public async Task<bool> SaveAnswerAsync(string questionId, string selectedOption)
        {
            if (string.IsNullOrEmpty(_currentUserId))
            {
                Console.WriteLine($"❌ TechnicalService.SaveAnswerAsync: User ID is null or empty");
                throw new InvalidOperationException("User ID not set. Please call SetUserCredentials first.");
            }

            try
            {
                Console.WriteLine($"🔍 TechnicalService.SaveAnswerAsync: Starting save operation");
                Console.WriteLine($"   Question ID: {questionId}");
                Console.WriteLine($"   Selected Option: {selectedOption}");
                Console.WriteLine($"   User ID: {_currentUserId}");
                Console.WriteLine($"   Token present: {!string.IsNullOrEmpty(_currentToken)}");
                Console.WriteLine($"   Token value: {_currentToken}");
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

                var requestUrl = $"{_baseUrl}/technical/save_answer/{_currentUserId}";
                Console.WriteLine($"   Request URL: {requestUrl}");
                Console.WriteLine($"   Authorization header: {(_httpClient.DefaultRequestHeaders.Authorization != null ? "Present" : "NULL")}");
                Console.WriteLine($"   Authorization scheme: {_httpClient.DefaultRequestHeaders.Authorization?.Scheme}");
                Console.WriteLine($"   Authorization parameter: {_httpClient.DefaultRequestHeaders.Authorization?.Parameter}");

                // Log all request headers
                Console.WriteLine($"   All request headers:");
                foreach (var header in _httpClient.DefaultRequestHeaders)
                {
                    Console.WriteLine($"     {header.Key}: {string.Join(", ", header.Value)}");
                }

                // Log the full request details
                Console.WriteLine($"   HTTP Method: POST");
                Console.WriteLine($"   Content-Type: {content.Headers.ContentType}");
                Console.WriteLine($"   Content-Length: {content.Headers.ContentLength}");

                // Use the userId as-is (backend now supports both email and ObjectId)
                Console.WriteLine($"🚀 TechnicalService.SaveAnswerAsync: Sending HTTP request...");
                var response = await _httpClient.PostAsync(requestUrl, content);
                
                Console.WriteLine($"📡 TechnicalService.SaveAnswerAsync: Response received");
                Console.WriteLine($"   Status Code: {response.StatusCode}");
                Console.WriteLine($"   Is Success: {response.IsSuccessStatusCode}");
                
                // Log response headers
                Console.WriteLine($"   Response headers:");
                foreach (var header in response.Headers)
                {
                    Console.WriteLine($"     {header.Key}: {string.Join(", ", header.Value)}");
                }
                
                if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                {
                    Console.WriteLine($"❌ TechnicalService.SaveAnswerAsync: Unauthorized - Authentication required");
                    throw new UnauthorizedAccessException("Authentication required. Please login again.");
                }
                
                if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
                {
                    Console.WriteLine($"❌ TechnicalService.SaveAnswerAsync: Forbidden - Access denied");
                    var forbiddenResponseContent = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"   Forbidden response content: {forbiddenResponseContent}");
                    return false;
                }
                
                response.EnsureSuccessStatusCode();
                
                var responseContent = await response.Content.ReadAsStringAsync();
                Console.WriteLine($"✅ TechnicalService.SaveAnswerAsync: Answer saved successfully");
                Console.WriteLine($"   Response content: {responseContent}");
                
                return true;
            }
            catch (HttpRequestException ex)
            {
                Console.WriteLine($"❌ TechnicalService.SaveAnswerAsync: HTTP Request Exception");
                Console.WriteLine($"   Error: {ex.Message}");
                Console.WriteLine($"   Inner Exception: {ex.InnerException?.Message}");
                return false;
            }
            catch (TaskCanceledException ex)
            {
                Console.WriteLine($"❌ TechnicalService.SaveAnswerAsync: Request Timeout");
                Console.WriteLine($"   Error: {ex.Message}");
                return false;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ TechnicalService.SaveAnswerAsync: General Exception");
                Console.WriteLine($"   Error: {ex.Message}");
                Console.WriteLine($"   Stack Trace: {ex.StackTrace}");
                return false;
            }
        }

        public async Task<TechnicalVerificationResult> VerifyAnswersAsync()
        {
            if (string.IsNullOrEmpty(_currentUserId))
            {
                throw new InvalidOperationException("User ID not set. Please call SetUserCredentials first.");
            }

            try
            {
                Console.WriteLine($"TechnicalService: Verifying answers for user {_currentUserId}");

                var response = await _httpClient.PostAsync($"{_baseUrl}/technical/verify_answers/{_currentUserId}", null);
                
                if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                {
                    throw new UnauthorizedAccessException("Authentication required. Please login again.");
                }
                
                response.EnsureSuccessStatusCode();
                
                var jsonString = await response.Content.ReadAsStringAsync();
                Console.WriteLine($"TechnicalService: Verification response: {jsonString}");
                
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };
                
                var result = JsonSerializer.Deserialize<TechnicalVerificationResult>(jsonString, options);
                
                Console.WriteLine($"TechnicalService: Verification completed - Status: {result?.Status}, Round2: {result?.Round2Status}");
                
                return result;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"TechnicalService: Error verifying answers: {ex.Message}");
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
                Console.WriteLine($"TechnicalService: Getting saved answers for user {_currentUserId}");

                var response = await _httpClient.GetAsync($"{_baseUrl}/technical/user_answers/{_currentUserId}");
                
                if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                {
                    throw new UnauthorizedAccessException("Authentication required. Please login again.");
                }
                
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                {
                    Console.WriteLine($"TechnicalService: No saved answers found for user {_currentUserId}");
                    return new UserAnswersResponse
                    {
                        UserId = _currentUserId,
                        Questions = new List<UserQuestion>()
                    };
                }
                
                response.EnsureSuccessStatusCode();
                
                var jsonString = await response.Content.ReadAsStringAsync();
                Console.WriteLine($"TechnicalService: User answers response: {jsonString}");
                
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };
                
                var result = JsonSerializer.Deserialize<UserAnswersResponse>(jsonString, options);
                
                Console.WriteLine($"TechnicalService: Retrieved {result?.Questions?.Count ?? 0} saved answers for user {_currentUserId}");
                
                return result;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"TechnicalService: Error getting user answers: {ex.Message}");
                throw;
            }
        }

        public class TechnicalVerificationResult
        {
            [JsonPropertyName("status")]
            public string Status { get; set; }

            [JsonPropertyName("round_2_status")]
            public string Round2Status { get; set; }

            [JsonPropertyName("round_2_progress")]
            public string Round2Progress { get; set; }
        }

        public void Dispose()
        {
            _httpClient?.Dispose();
        }
    }

    // Data model matching the backend response
    public class BackendTechnicalQuestion
    {
        [JsonPropertyName("question_id")]
        public string Id { get; set; } = "";

        [JsonPropertyName("question")]
        public string Question { get; set; } = "";

        [JsonPropertyName("question_img")]
        public string? QuestionImg { get; set; }

        // Make these fields optional for compatibility with backend
        [JsonPropertyName("correct_answer")]
        public string? CorrectAnswer { get; set; } = null;

        [JsonPropertyName("main_topic")]
        public string? MainTopic { get; set; } = null;

        [JsonPropertyName("options")]
        public Dictionary<string, OptionData> Options { get; set; } = new Dictionary<string, OptionData>();
    }

} 