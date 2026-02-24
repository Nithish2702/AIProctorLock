using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Linq;
using System.Threading;
using SafeExamBrowser.Properties;
using SafeExamBrowser.Config;

namespace SafeExamBrowser.Services
{
    public class CodingService
    {
        private readonly HttpClient _httpClient;
        private readonly string _baseUrl;
        private List<BackendCodingQuestion> _cachedQuestions;
        private readonly object _cacheLock = new object();
        private DateTime _lastCacheUpdate = DateTime.MinValue;
        private readonly TimeSpan _cacheExpiration = TimeSpan.FromMinutes(5);
        private string _currentUserId;
        private string _currentToken;

        public CodingService()
        {
            _httpClient = new HttpClient();
            _baseUrl = BackendSettings.BaseUrl; // Use centralized configuration
            _httpClient.Timeout = TimeSpan.FromSeconds(BackendSettings.TimeoutSeconds);
            _cachedQuestions = new List<BackendCodingQuestion>();
            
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
                    Console.WriteLine($"CodingService: Loaded stored authentication data");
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
                    Console.WriteLine("CodingService: No stored authentication data found");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"CodingService: Error loading stored authentication: {ex.Message}");
            }
        }

        public async Task<List<BackendCodingQuestion>> GetCodingQuestionsAsync()
        {
            // Check if cache is valid
            if (IsCacheValid())
            {
                Console.WriteLine($"CodingService: Using cached questions ({_cachedQuestions.Count} questions)");
                return _cachedQuestions;
            }
            
            Console.WriteLine($"CodingService: Cache invalid or empty, fetching fresh questions");
            
            // Check if user is authenticated
            if (!IsAuthenticated())
            {
                throw new UnauthorizedAccessException("Authentication required. Please login first.");
            }



            const int maxRetries = 1; // Reduced to prevent multiple requests
            const int delayMilliseconds = 1000;

            for (int attempt = 0; attempt < maxRetries; attempt++)
            {
                try
                {
                    Console.WriteLine($"Attempt {attempt + 1} of {maxRetries} to fetch coding questions");
                    Console.WriteLine($"Connecting to: {_baseUrl}/coding/questions/random?count=2&user_id={_currentUserId}");
                    
                    var response = await _httpClient.GetAsync($"{_baseUrl}/coding/questions/random?count=2&user_id={_currentUserId}");
                    Console.WriteLine($"Response status: {response.StatusCode}");
                    
                    response.EnsureSuccessStatusCode();
                    
                    var jsonString = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Response content length: {jsonString.Length}");
                    Console.WriteLine($"CodingService: Raw JSON response: {jsonString}");
                    
                    var options = new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    };
                    
                    var questions = JsonSerializer.Deserialize<List<BackendCodingQuestion>>(jsonString, options);
                    
                    Console.WriteLine($"CodingService: Deserialized {questions?.Count ?? 0} questions");
                    if (questions != null)
                    {
                        foreach (var q in questions)
                        {
                            Console.WriteLine($"CodingService: Question '{q.Title}' - Id: '{q.Id}' (Length: {q.Id?.Length ?? 0})");
                            Console.WriteLine($"CodingService: Question properties - Title: '{q.Title}', Description: '{q.Description?.Substring(0, Math.Min(50, q.Description?.Length ?? 0))}...'");
                        }
                    }
                    else
                    {
                        Console.WriteLine("CodingService: Failed to deserialize questions - result is null");
                    }
                    
                    if (questions == null || !questions.Any())
                    {
                        throw new Exception("No coding questions received from backend");
                    }

                    Console.WriteLine($"CodingService: Successfully fetched {questions.Count} questions (Expected: 2)");
                    
                    if (questions.Count != 2)
                    {
                        Console.WriteLine($"CodingService: WARNING - Expected 2 questions, got {questions.Count}");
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
                        Console.WriteLine("Returning cached coding questions due to fetch failure");
                        return _cachedQuestions;
                    }
                    
                    Console.WriteLine("Returning empty list due to fetch failure and no cache");
                    return new List<BackendCodingQuestion>();
                }
            }

            return new List<BackendCodingQuestion>();
        }

        public async Task<SubmitResponse> SubmitCodeAsync(string questionId, string sourceCode, string language)
        {
            try
            {
                // Create the request in the exact MongoDB collection format you specified
                var request = new
                {
                    userId = _currentUserId,
                    questions = new[]
                    {
                        new
                        {
                            questionId = questionId,
                            userCode = sourceCode,
                            totalTestCasesPassed = 0
                        }
                    }
                };

                var json = JsonSerializer.Serialize(request);
                var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

                Console.WriteLine($"Submitting code for question {questionId} in {language}");
                Console.WriteLine($"Request JSON: {json}");
                var response = await _httpClient.PostAsync($"{_baseUrl}/coding/submissions/submit-mongodb-format", content);
                
                response.EnsureSuccessStatusCode();
                
                var responseJson = await response.Content.ReadAsStringAsync();
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };
                
                return JsonSerializer.Deserialize<SubmitResponse>(responseJson, options);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error submitting code: {ex.Message}");
                throw;
            }
        }

        public async Task<SubmitResponse> CompileAndRunCodeAsync(string questionId, string sourceCode, string language)
        {
            try
            {
                if (string.IsNullOrEmpty(_currentUserId))
                {
                    throw new InvalidOperationException("User ID not set. Please call SetUserCredentials first.");
                }

                var request = new SubmitRequest
                {
                    UserId = _currentUserId,
                    QuestionId = questionId,
                    SourceCode = sourceCode,
                    Language = language
                };

                var json = JsonSerializer.Serialize(request);
                var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

                Console.WriteLine($"Compiling and running code for question {questionId} in {language}");
                var response = await _httpClient.PostAsync($"{_baseUrl}/coding/submissions/submit", content);
                
                var responseJson = await response.Content.ReadAsStringAsync();
                Console.WriteLine($"API Response Status: {response.StatusCode}");
                Console.WriteLine($"API Response Content: {responseJson}");
                
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };
                
                if (!response.IsSuccessStatusCode)
                {
                    Console.WriteLine($"API returned error status: {response.StatusCode}");
                    Console.WriteLine($"Error response content: {responseJson}");
                    
                    // Try to parse error response as SubmitResponse first
                    try
                    {
                        var errorResponse = JsonSerializer.Deserialize<SubmitResponse>(responseJson, options);
                        if (!string.IsNullOrEmpty(errorResponse?.ErrorMessage))
                        {
                            Console.WriteLine($"Parsed error message: {errorResponse.ErrorMessage}");
                            return errorResponse;
                        }
                    }
                    catch (Exception parseEx)
                    {
                        Console.WriteLine($"Failed to parse as SubmitResponse: {parseEx.Message}");
                    }
                    
                    // Try to parse as a generic error response
                    try
                    {
                        var genericError = JsonSerializer.Deserialize<Dictionary<string, object>>(responseJson, options);
                        if (genericError != null)
                        {
                            string errorMsg = "";
                            if (genericError.ContainsKey("detail"))
                            {
                                errorMsg = genericError["detail"]?.ToString() ?? "";
                            }
                            else if (genericError.ContainsKey("message"))
                            {
                                errorMsg = genericError["message"]?.ToString() ?? "";
                            }
                            else if (genericError.ContainsKey("error"))
                            {
                                errorMsg = genericError["error"]?.ToString() ?? "";
                            }
                            else if (genericError.ContainsKey("stderr"))
                            {
                                errorMsg = genericError["stderr"]?.ToString() ?? "";
                            }
                            else if (genericError.ContainsKey("status_description"))
                            {
                                errorMsg = genericError["status_description"]?.ToString() ?? "";
                            }
                            
                            if (!string.IsNullOrEmpty(errorMsg))
                            {
                                // Clean up common error patterns
                                if (errorMsg.Contains("Compilation Error:"))
                                {
                                    errorMsg = errorMsg.Replace("Compilation Error:", "").Trim();
                                    errorMsg = $"Compilation Error: {errorMsg}";
                                }
                                else if (errorMsg.Contains("Runtime Error:"))
                                {
                                    errorMsg = errorMsg.Replace("Runtime Error:", "").Trim();
                                    errorMsg = $"Runtime Error: {errorMsg}";
                                }
                                else if (errorMsg.Contains("API Error"))
                                {
                                    errorMsg = $"External API Error: {errorMsg}";
                                }
                                
                                return new SubmitResponse
                                {
                                    Status = "error",
                                    ErrorMessage = errorMsg,
                                    TotalTestCases = 0,
                                    PassedTestCases = 0,
                                    FailedTestCases = 0
                                };
                            }
                        }
                    }
                    catch (Exception parseEx)
                    {
                        Console.WriteLine($"Failed to parse as generic error: {parseEx.Message}");
                    }
                    
                    // Create a generic error response
                    return new SubmitResponse
                    {
                        Status = "error",
                        ErrorMessage = $"HTTP {response.StatusCode}: {response.ReasonPhrase}\n\nResponse: {responseJson}",
                        TotalTestCases = 0,
                        PassedTestCases = 0,
                        FailedTestCases = 0
                    };
                }
                
                return JsonSerializer.Deserialize<SubmitResponse>(responseJson, options);
            }
            catch (HttpRequestException httpEx)
            {
                Console.WriteLine($"HTTP Error compiling and running code: {httpEx.Message}");
                return new SubmitResponse
                {
                    Status = "error",
                    ErrorMessage = $"Network Error: {httpEx.Message}",
                    TotalTestCases = 0,
                    PassedTestCases = 0,
                    FailedTestCases = 0
                };
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error compiling and running code: {ex.Message}");
                return new SubmitResponse
                {
                    Status = "error",
                    ErrorMessage = $"Compilation Error: {ex.Message}",
                    TotalTestCases = 0,
                    PassedTestCases = 0,
                    FailedTestCases = 0
                };
            }
        }

        public async Task<DraftResponse> AutoSaveCodeAsync(string questionId, string sourceCode, string language)
        {
            try
            {
                var request = new DraftRequest
                {
                    UserId = _currentUserId,
                    QuestionId = questionId,
                    SourceCode = sourceCode,
                    Language = language
                };

                var json = JsonSerializer.Serialize(request);
                var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

                Console.WriteLine($"Auto-saving code for question {questionId}");
                var response = await _httpClient.PostAsync($"{_baseUrl}/coding/submissions/autosave", content);
                
                response.EnsureSuccessStatusCode();
                
                var responseJson = await response.Content.ReadAsStringAsync();
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };
                
                return JsonSerializer.Deserialize<DraftResponse>(responseJson, options);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error auto-saving code: {ex.Message}");
                throw;
            }
        }

        public async Task<object> GetSubmissionResultAsync(string submissionId)
        {
            try
            {
                Console.WriteLine($"Getting submission result for {submissionId}");
                var response = await _httpClient.GetAsync($"{_baseUrl}/coding/submissions/{submissionId}/result");
                
                response.EnsureSuccessStatusCode();
                
                var responseJson = await response.Content.ReadAsStringAsync();
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };
                
                return JsonSerializer.Deserialize<object>(responseJson, options);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error getting submission result: {ex.Message}");
                throw;
            }
        }

        public async Task<string> GetSavedCodeAsync(string questionId)
        {
            try
            {
                if (string.IsNullOrEmpty(_currentUserId))
                {
                    Console.WriteLine($"❌ CodingService.GetSavedCodeAsync: User ID is null or empty");
                    throw new InvalidOperationException("User ID not set. Please call SetUserCredentials first.");
                }

                Console.WriteLine($"Getting saved code for question {questionId}");
                var response = await _httpClient.GetAsync($"{_baseUrl}/coding/user/{_currentUserId}/question/{questionId}/saved-code");
                
                response.EnsureSuccessStatusCode();
                
                var responseJson = await response.Content.ReadAsStringAsync();
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };
                
                var result = JsonSerializer.Deserialize<SavedCodeResponse>(responseJson, options);
                return result?.SavedCode ?? "";
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error getting saved code: {ex.Message}");
                return ""; // Return empty string if there's an error
            }
        }

        public async Task<bool> SaveCodeAsync(string questionId, string sourceCode, string language)
        {
            try
            {
                if (string.IsNullOrEmpty(_currentUserId))
                {
                    Console.WriteLine($"❌ CodingService.SaveCodeAsync: User ID is null or empty");
                    throw new InvalidOperationException("User ID not set. Please call SetUserCredentials first.");
                }

                Console.WriteLine($"🔍 CodingService.SaveCodeAsync: Starting save operation");
                Console.WriteLine($"   Question ID: {questionId}");
                Console.WriteLine($"   Source Code Length: {sourceCode?.Length ?? 0} characters");
                Console.WriteLine($"   Language: {language}");
                Console.WriteLine($"   User ID: {_currentUserId}");

                var request = new DraftRequest
                {
                    UserId = _currentUserId,
                    QuestionId = questionId,
                    SourceCode = sourceCode,
                    Language = language
                };

                var json = JsonSerializer.Serialize(request);
                var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");

                Console.WriteLine($"🚀 CodingService.SaveCodeAsync: Sending HTTP request...");
                var response = await _httpClient.PostAsync($"{_baseUrl}/coding/submissions/autosave", content);
                
                Console.WriteLine($"📡 CodingService.SaveCodeAsync: Response received");
                Console.WriteLine($"   Status Code: {response.StatusCode}");
                Console.WriteLine($"   Is Success: {response.IsSuccessStatusCode}");
                
                response.EnsureSuccessStatusCode();
                
                var responseJson = await response.Content.ReadAsStringAsync();
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };
                
                var result = JsonSerializer.Deserialize<DraftResponse>(responseJson, options);
                
                if (result?.Status == "success")
                {
                    Console.WriteLine($"✅ CodingService.SaveCodeAsync: Code saved successfully for question {questionId}");
                    return true;
                }
                else
                {
                    Console.WriteLine($"❌ CodingService.SaveCodeAsync: Failed to save code for question {questionId}");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ CodingService.SaveCodeAsync: Error saving code: {ex.Message}");
                Console.WriteLine($"   Stack trace: {ex.StackTrace}");
                return false;
            }
        }

        public async Task<CodingVerificationResult> VerifyAnswersAsync()
        {
            if (string.IsNullOrEmpty(_currentUserId))
            {
                Console.WriteLine("CodingService: User ID is null or empty");
                throw new InvalidOperationException("User ID not set. Please call SetUserCredentials first.");
            }

            try
            {
                Console.WriteLine($"CodingService: Verifying answers for user {_currentUserId}");
                Console.WriteLine($"CodingService: Making request to {_baseUrl}/coding/verify_answers/{_currentUserId}");

                var response = await _httpClient.PostAsync($"{_baseUrl}/coding/verify_answers/{_currentUserId}", null);
                
                Console.WriteLine($"CodingService: Response status code: {response.StatusCode}");
                
                if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                {
                    Console.WriteLine("CodingService: Unauthorized response received");
                    throw new UnauthorizedAccessException("Authentication required. Please login again.");
                }
                
                response.EnsureSuccessStatusCode();
                
                var jsonString = await response.Content.ReadAsStringAsync();
                Console.WriteLine($"CodingService: Verification response: {jsonString}");
                
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };
                
                var result = JsonSerializer.Deserialize<CodingVerificationResult>(jsonString, options);
                
                Console.WriteLine($"CodingService: Verification completed - CodingStatus: {result?.Round1?.CodingStatus}, Round1Progress: {result?.Round1?.Round1Progress}");
                
                return result;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"CodingService: Error verifying answers: {ex.Message}");
                Console.WriteLine($"CodingService: Exception type: {ex.GetType().Name}");
                if (ex.InnerException != null)
                {
                    Console.WriteLine($"CodingService: Inner exception: {ex.InnerException.Message}");
                }
                throw;
            }
        }

        public async Task<CodingUserResult> GetUserResultAsync()
        {
            if (string.IsNullOrEmpty(_currentUserId))
            {
                Console.WriteLine("CodingService: User ID is null or empty");
                throw new InvalidOperationException("User ID not set. Please call SetUserCredentials first.");
            }

            try
            {
                Console.WriteLine($"CodingService: Getting user result for user {_currentUserId}");
                Console.WriteLine($"CodingService: Making request to {_baseUrl}/coding/user/{_currentUserId}/result");

                var response = await _httpClient.GetAsync($"{_baseUrl}/coding/user/{_currentUserId}/result");
                
                Console.WriteLine($"CodingService: Response status code: {response.StatusCode}");
                
                if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                {
                    Console.WriteLine("CodingService: Unauthorized response received");
                    throw new UnauthorizedAccessException("Authentication required. Please login again.");
                }
                
                response.EnsureSuccessStatusCode();
                
                var jsonString = await response.Content.ReadAsStringAsync();
                Console.WriteLine($"CodingService: User result response: {jsonString}");
                
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };
                
                var result = JsonSerializer.Deserialize<CodingUserResult>(jsonString, options);
                
                Console.WriteLine($"CodingService: User result retrieved - CodingStatus: {result?.Round1?.CodingStatus}");
                
                return result;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"CodingService: Error getting user result: {ex.Message}");
                Console.WriteLine($"CodingService: Exception type: {ex.GetType().Name}");
                if (ex.InnerException != null)
                {
                    Console.WriteLine($"CodingService: Inner exception: {ex.InnerException.Message}");
                }
                throw;
            }
        }

        public async Task<Round1Status> GetRound1StatusAsync()
        {
            if (string.IsNullOrEmpty(_currentUserId))
            {
                Console.WriteLine("CodingService: User ID is null or empty");
                throw new InvalidOperationException("User ID not set. Please call SetUserCredentials first.");
            }

            try
            {
                Console.WriteLine($"CodingService: Getting Round 1 status for user {_currentUserId}");
                Console.WriteLine($"CodingService: Making request to {_baseUrl}/coding/round1-status/{_currentUserId}");

                var response = await _httpClient.GetAsync($"{_baseUrl}/coding/round1-status/{_currentUserId}");
                
                Console.WriteLine($"CodingService: Response status code: {response.StatusCode}");
                
                if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                {
                    Console.WriteLine("CodingService: Unauthorized response received");
                    throw new UnauthorizedAccessException("Authentication required. Please login again.");
                }
                
                response.EnsureSuccessStatusCode();
                
                var jsonString = await response.Content.ReadAsStringAsync();
                Console.WriteLine($"CodingService: Round 1 status response: {jsonString}");
                
                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };
                
                var result = JsonSerializer.Deserialize<Round1Status>(jsonString, options);
                
                Console.WriteLine($"CodingService: Round 1 status retrieved - CodingStatus: {result?.CodingStatus}");
                
                return result;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"CodingService: Error getting Round 1 status: {ex.Message}");
                Console.WriteLine($"CodingService: Exception type: {ex.GetType().Name}");
                if (ex.InnerException != null)
                {
                    Console.WriteLine($"CodingService: Inner exception: {ex.InnerException.Message}");
                }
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

        public bool IsAuthenticated()
        {
            var token = Properties.Settings.Default.AuthToken;
            var userId = Properties.Settings.Default.UserId;
            return !string.IsNullOrEmpty(token) && !string.IsNullOrEmpty(userId);
        }

        public void Dispose()
        {
            _httpClient?.Dispose();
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
    }

    // Data models matching the backend response
    public class BackendCodingQuestion
    {
        [JsonPropertyName("_id")]
        public string Id { get; set; } = "";

        [JsonPropertyName("id")]
        public int? QuestionId { get; set; }

        [JsonPropertyName("title")]
        public string Title { get; set; } = "";

        [JsonPropertyName("description")]
        public string Description { get; set; } = "";

        [JsonPropertyName("level")]
        public string Level { get; set; } = "";

        [JsonPropertyName("input_format")]
        public string InputFormat { get; set; } = "";

        [JsonPropertyName("output_format")]
        public string OutputFormat { get; set; } = "";

        [JsonPropertyName("test_cases")]
        public List<TestCase> TestCases { get; set; } = new List<TestCase>();

        [JsonPropertyName("core_concept")]
        public string? CoreConcept { get; set; }

        [JsonPropertyName("main_logic")]
        public string? MainLogic { get; set; }

        [JsonPropertyName("created_at")]
        public string CreatedAt { get; set; } = "";

        [JsonPropertyName("updated_at")]
        public string UpdatedAt { get; set; } = "";
    }

    public class TestCase
    {
        [JsonPropertyName("_id")]
        public string Id { get; set; } = "";

        [JsonPropertyName("input")]
        public string Input { get; set; } = "";

        [JsonPropertyName("expected_output")]
        public string ExpectedOutput { get; set; } = "";

        [JsonPropertyName("is_sample")]
        public bool IsSample { get; set; }

        [JsonPropertyName("test_case_number")]
        public int TestCaseNumber { get; set; }

        [JsonPropertyName("stderr")]
        public string Stderr { get; set; } = "";

        [JsonPropertyName("status_description")]
        public string StatusDescription { get; set; } = "";

        [JsonPropertyName("stdout")]
        public string Stdout { get; set; } = "";

        [JsonPropertyName("output")]
        public string Output { get; set; } = "";

        [JsonPropertyName("status")]
        public string Status { get; set; } = "";
    }

    public class SubmitRequest
    {
        [JsonPropertyName("user_id")]
        public string UserId { get; set; }

        [JsonPropertyName("question_id")]
        public string QuestionId { get; set; }

        [JsonPropertyName("source_code")]
        public string SourceCode { get; set; }

        [JsonPropertyName("language")]
        public string Language { get; set; }
    }

    public class DraftRequest
    {
        [JsonPropertyName("user_id")]
        public string UserId { get; set; }

        [JsonPropertyName("question_id")]
        public string QuestionId { get; set; }

        [JsonPropertyName("source_code")]
        public string SourceCode { get; set; }

        [JsonPropertyName("language")]
        public string Language { get; set; }
    }

    public class SubmitResponse
    {
        [JsonPropertyName("submission_id")]
        public string SubmissionId { get; set; } = "";

        [JsonPropertyName("status")]
        public string Status { get; set; } = "";

        [JsonPropertyName("sample_test_cases")]
        public List<TestCase> SampleTestCases { get; set; } = new List<TestCase>();

        [JsonPropertyName("hidden_test_cases_passed")]
        public List<string> HiddenTestCasesPassed { get; set; } = new List<string>();

        [JsonPropertyName("total_test_cases")]
        public int TotalTestCases { get; set; }

        [JsonPropertyName("passed_test_cases")]
        public int PassedTestCases { get; set; }

        [JsonPropertyName("failed_test_cases")]
        public int FailedTestCases { get; set; }

        [JsonPropertyName("debug_info")]
        public List<string>? DebugInfo { get; set; }

        [JsonPropertyName("error_message")]
        public string? ErrorMessage { get; set; }
    }

    public class DraftResponse
    {
        [JsonPropertyName("status")]
        public string Status { get; set; } = "";

        [JsonPropertyName("message")]
        public string Message { get; set; } = "";

        [JsonPropertyName("timestamp")]
        public double Timestamp { get; set; }
    }

    public class SavedCodeResponse
    {
        [JsonPropertyName("user_id")]
        public string UserId { get; set; } = "";

        [JsonPropertyName("question_id")]
        public string QuestionId { get; set; } = "";

        [JsonPropertyName("saved_code")]
        public string SavedCode { get; set; } = "";
    }

    public class CodingVerificationResult
    {
        [JsonPropertyName("round_1")]
        public Round1Status Round1 { get; set; } = new Round1Status();
    }

    public class Round1Status
    {
        [JsonPropertyName("aptitude")]
        public string Aptitude { get; set; } = "";

        [JsonPropertyName("aptitude_status")]
        public string AptitudeStatus { get; set; } = "";

        [JsonPropertyName("technical")]
        public string Technical { get; set; } = "";

        [JsonPropertyName("technical_status")]
        public string TechnicalStatus { get; set; } = "";

        [JsonPropertyName("coding")]
        public string Coding { get; set; } = "";

        [JsonPropertyName("coding_status")]
        public string CodingStatus { get; set; } = "";

        [JsonPropertyName("round_1")]
        public string Round1Progress { get; set; } = "";

        [JsonPropertyName("round_1_status")]
        public string OverallStatus { get; set; } = "";
    }

    public class CodingUserResult
    {
        [JsonPropertyName("round_1")]
        public Round1Status Round1 { get; set; } = new Round1Status();
    }
} 