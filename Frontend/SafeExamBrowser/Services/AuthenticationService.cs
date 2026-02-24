using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using SafeExamBrowser.Models;
using SafeExamBrowser.Properties;
using System.IO;
using Newtonsoft.Json.Linq;
using System.Text.Json.Serialization;
using System.Collections.Generic;
using SafeExamBrowser.Config;
using System.Linq;

namespace SafeExamBrowser.Services
{
    public class AuthenticationService
    {
        private readonly HttpClient _httpClient;
        private readonly string _baseUrl;
        private string _currentToken;
        private string _currentUserId;

        public AuthenticationService()
        {
            _httpClient = new HttpClient();
            _httpClient.Timeout = TimeSpan.FromSeconds(BackendSettings.TimeoutSeconds);
            // Set the base URL to your backend API
            _baseUrl = BackendSettings.BaseUrl;
            Console.WriteLine($"Initialized AuthenticationService with backend API: {_baseUrl}");
            
            // Load stored authentication data on initialization
            LoadStoredAuthentication();
        }

        private void LoadStoredAuthentication()
        {
            _currentToken = Properties.Settings.Default.AuthToken;
            _currentUserId = Properties.Settings.Default.UserId;
            string logLine = $"[DEBUG] Loaded from settings: AuthToken = {_currentToken}, UserId = {_currentUserId}";
            Console.WriteLine(logLine);
            try { File.AppendAllText("log.txt", logLine + "\n"); } catch { }
        }

        private void SaveAuthenticationData()
        {
            Properties.Settings.Default.AuthToken = _currentToken;
            Properties.Settings.Default.UserId = _currentUserId;
            Properties.Settings.Default.Save();
            string logLine = $"[DEBUG] Saved to settings: AuthToken = {_currentToken}, UserId = {_currentUserId}";
            Console.WriteLine(logLine);
            try { File.AppendAllText("log.txt", logLine + "\n"); } catch { }
            
            // Also save to shared file for TechnicalInterview111
            SaveSharedAuthentication();
        }

        private void SaveSharedAuthentication()
        {
            try
            {
                if (!string.IsNullOrEmpty(_currentToken) && !string.IsNullOrEmpty(_currentUserId))
                {
                    string appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ProctorLockExam");
                    Directory.CreateDirectory(appDataDir);
                    
                    string authFile = Path.Combine(appDataDir, "shared_auth.json");
                    
                    var authData = new Dictionary<string, string>
                    {
                        ["access_token"] = _currentToken,
                        ["user_id"] = _currentUserId
                    };
                    
                    string jsonContent = System.Text.Json.JsonSerializer.Serialize(authData);
                    File.WriteAllText(authFile, jsonContent);
                    
                    Console.WriteLine($"Saved shared authentication to: {authFile}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error saving shared authentication: {ex.Message}");
            }
        }

        private void ClearAuthenticationData()
        {
            try
            {
                Properties.Settings.Default.AuthToken = "";
                Properties.Settings.Default.UserId = "";
                Properties.Settings.Default.Save();
                Console.WriteLine("âœ… Authentication data cleared from persistent storage");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"âŒ Error clearing authentication data: {ex.Message}");
            }
        }

        public async Task<bool> ValidateUserAsync(string email, string password)
        {
            try
            {
                Console.WriteLine($"\n=== Login Attempt ===");
                Console.WriteLine($"Email: {email}");
                Console.WriteLine($"Password length: {password?.Length ?? 0}");

                // Create login request payload
                var loginData = new
                {
                    email = email,
                    password = password
                };

                // Convert to JSON
                var content = new StringContent(
                    JsonSerializer.Serialize(loginData),
                    Encoding.UTF8,
                    "application/json");

                // Send request to backend
                var response = await _httpClient.PostAsync($"{_baseUrl}/auth/login", content);
                
                // Check if successful
                if (response.IsSuccessStatusCode)
                {
                    var responseString = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"[DEBUG] Login response: {responseString}");
                    try { File.AppendAllText("log.txt", $"[DEBUG] Login response: {responseString}\n"); } catch { }
                    // Parse the JSON response
                    var json = JObject.Parse(responseString);
                    var token = json["access_token"]?.ToString();
                    var userId = json["user_id"]?.ToString();
                    if (string.IsNullOrEmpty(userId))
                    {
                        Console.WriteLine($"❌ Authentication failed: No user_id in response");
                        return false;
                    }
                    _currentToken = token;
                    _currentUserId = userId;
                    SaveAuthenticationData(); // Ensure credentials are saved after login
                    
                    Console.WriteLine("âœ… Authentication successful!");
                    Console.WriteLine($"User ID: {_currentUserId}");
                    return true;
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"âŒ Authentication failed: {response.StatusCode}");
                    Console.WriteLine($"Error details: {errorContent}");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"âŒ Authentication error: {ex.Message}");
                Console.WriteLine($"Stack trace: {ex.StackTrace}");
                return false;
            }
        }

        public async Task<(bool success, string errorMessage)> ValidateUserWithErrorAsync(string email, string password)
        {
            try
            {
                Console.WriteLine($"\n=== Login Attempt ===");
                Console.WriteLine($"Email: {email}");
                Console.WriteLine($"Password length: {password?.Length ?? 0}");
                Console.WriteLine($"Backend URL: {_baseUrl}");
                Console.WriteLine($"Full endpoint: {_baseUrl}/auth/login");

                // Create login request payload
                var loginData = new
                {
                    email = email,
                    password = password
                };

                // Convert to JSON
                var jsonPayload = JsonSerializer.Serialize(loginData);
                Console.WriteLine($"Request payload: {jsonPayload}");
                
                var content = new StringContent(
                    jsonPayload,
                    Encoding.UTF8,
                    "application/json");

                Console.WriteLine("Sending HTTP request...");
                // Send request to backend
                var response = await _httpClient.PostAsync($"{_baseUrl}/auth/login", content);
                
                Console.WriteLine($"Response status: {response.StatusCode}");
                Console.WriteLine($"Response headers: {string.Join(", ", response.Headers.Select(h => $"{h.Key}={string.Join(";", h.Value)}"))}");
                
                // Check if successful
                if (response.IsSuccessStatusCode)
                {
                    var responseString = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"[DEBUG] Login response: {responseString}");
                    try { File.AppendAllText("log.txt", $"[DEBUG] Login response: {responseString}\n"); } catch { }
                    // Parse the JSON response
                    var json = JObject.Parse(responseString);
                    var token = json["access_token"]?.ToString();
                    var userId = json["user_id"]?.ToString();
                    if (string.IsNullOrEmpty(userId))
                    {
                        Console.WriteLine($"❌ Authentication failed: No user_id in response");
                        return (false, "Authentication failed: Invalid response from server");
                    }
                    _currentToken = token;
                    _currentUserId = userId;
                    SaveAuthenticationData(); // Ensure credentials are saved after login
                    
                    Console.WriteLine("✅ Authentication successful!");
                    Console.WriteLine($"User ID: {_currentUserId}");
                    return (true, "");
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"❌ Authentication failed: {response.StatusCode}");
                    Console.WriteLine($"Error details: {errorContent}");
                    
                    // Handle specific HTTP status codes
                    switch (response.StatusCode)
                    {
                        case System.Net.HttpStatusCode.Unauthorized:
                            Console.WriteLine("❌ Unauthorized - Invalid credentials");
                            return (false, "Invalid username or password. Please try again.");
                        case System.Net.HttpStatusCode.NotFound:
                            Console.WriteLine("❌ Not Found - User not found");
                            return (false, "User not found. Please check your email address.");
                        case System.Net.HttpStatusCode.BadRequest:
                            Console.WriteLine("❌ Bad Request - Invalid input");
                            return (false, "Invalid login request. Please check your input.");
                        case System.Net.HttpStatusCode.InternalServerError:
                            Console.WriteLine("❌ Internal Server Error");
                            return (false, "Server error. Please try again later.");
                        default:
                            Console.WriteLine($"❌ Unexpected status code: {response.StatusCode}");
                            return (false, $"Login failed with status {response.StatusCode}. Please try again.");
                    }
                }
            }
            catch (HttpRequestException ex)
            {
                Console.WriteLine($"❌ HTTP request error: {ex.Message}");
                return (false, $"Failed to connect to backend server. Please ensure the backend is running on {_baseUrl}");
            }
            catch (TaskCanceledException ex)
            {
                Console.WriteLine($"❌ Request timeout: {ex.Message}");
                return (false, "Request timed out. Please check your connection and try again.");
            }
            catch (JsonException ex)
            {
                Console.WriteLine($"❌ JSON parsing error: {ex.Message}");
                return (false, "Failed to parse response from server.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"âŒ Authentication error: {ex.Message}");
                Console.WriteLine($"Stack trace: {ex.StackTrace}");
                return (false, "An unexpected error occurred. Please try again.");
            }
        }

        private string ExtractUserIdFromToken(string token)
        {
            try
            {
                // Decode JWT token to extract user ID
                var parts = token.Split('.');
                if (parts.Length >= 2)
                {
                    var payload = parts[1];
                    
                    // Handle Base64URL encoding properly
                    var paddedPayload = payload;
                    switch (payload.Length % 4)
                    {
                        case 0: break; // No padding needed
                        case 2: paddedPayload += "=="; break;
                        case 3: paddedPayload += "="; break;
                        default: throw new FormatException("Invalid Base64URL string");
                    }
                    
                    // Replace URL-safe characters
                    paddedPayload = paddedPayload.Replace('-', '+').Replace('_', '/');
                    
                    var decodedBytes = Convert.FromBase64String(paddedPayload);
                    var decodedPayload = System.Text.Encoding.UTF8.GetString(decodedBytes);
                    
                    Console.WriteLine($"Decoded JWT payload: {decodedPayload}");
                    
                    // Parse JSON to get user_id
                    var payloadObj = JsonSerializer.Deserialize<JsonElement>(decodedPayload);
                    if (payloadObj.TryGetProperty("user_id", out var userIdElement))
                    {
                        var userId = userIdElement.GetString();
                        Console.WriteLine($"Extracted user ID: {userId}");
                        return userId;
                    }
                    else
                    {
                        Console.WriteLine("user_id property not found in JWT payload");
                        // List all available properties for debugging
                        foreach (var property in payloadObj.EnumerateObject())
                        {
                            Console.WriteLine($"Available property: {property.Name} = {property.Value}");
                        }
                    }
                }
                else
                {
                    Console.WriteLine($"Invalid JWT token format. Expected 3 parts, got {parts.Length}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Warning: Could not extract user ID from token: {ex.Message}");
                Console.WriteLine($"Token (first 50 chars): {token?.Substring(0, Math.Min(50, token?.Length ?? 0))}...");
            }
            
            return null;
        }

        public string GetCurrentUserId()
        {
            return _currentUserId;
        }

        public string GetCurrentToken()
        {
            return _currentToken;
        }

        public bool IsAuthenticated()
        {
            return !string.IsNullOrEmpty(_currentToken) && !string.IsNullOrEmpty(_currentUserId);
        }

        public async Task<bool> ValidateAdminAsync(string password)
        {
            try
            {
                Console.WriteLine($"\n=== Admin Login Attempt ===");
                
                // For now, use a hardcoded admin password until backend implements admin auth
                // TODO: Replace with actual backend admin auth when available
                bool isValid = password == "admin123";
                
                if (isValid)
                {
                    Console.WriteLine("âœ… Admin authentication successful!");
                }
                else
                {
                    Console.WriteLine("âŒ Admin authentication failed: Invalid password");
                }
                
                return isValid;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"âŒ Admin authentication error: {ex.Message}");
                return false;
            }
        }

        public async Task<bool> LogoutAsync()
        {
            if (string.IsNullOrEmpty(_currentToken))
            {
                Console.WriteLine("No active session to logout");
                return false;
            }

            try
            {
                // Add the authorization header
                _httpClient.DefaultRequestHeaders.Authorization = 
                    new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _currentToken);

                // Send logout request
                var response = await _httpClient.PostAsync($"{_baseUrl}/auth/logout", null);
                
                if (response.IsSuccessStatusCode)
                {
                    Console.WriteLine("âœ… Logout successful");
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"âŒ Logout failed: {response.StatusCode}");
                    Console.WriteLine($"Error details: {errorContent}");
                }
                
                // Clear authentication data regardless of backend response
                _currentToken = null;
                _currentUserId = null;
                ClearAuthenticationData();
                
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"âŒ Logout error: {ex.Message}");
                
                // Clear authentication data even if backend call fails
                _currentToken = null;
                _currentUserId = null;
                ClearAuthenticationData();
                
                return false;
            }
        }

        // private string ExtractUserIdFromToken(string token)
        // {
        //     try
        //     {
        //         // Decode JWT token to extract user ID
        //         var parts = token.Split('.');
        //         if (parts.Length >= 2)
        //         {
        //             var payload = parts[1];
                    
        //             // Handle Base64URL encoding properly
        //             var paddedPayload = payload;
        //             switch (payload.Length % 4)
        //             {
        //                 case 0: break; // No padding needed
        //                 case 2: paddedPayload += "=="; break;
        //                 case 3: paddedPayload += "="; break;
        //                 default: throw new FormatException("Invalid Base64URL string");
        //             }
                    
        //             // Replace URL-safe characters
        //             paddedPayload = paddedPayload.Replace('-', '+').Replace('_', '/');
                    
        //             var decodedBytes = Convert.FromBase64String(paddedPayload);
        //             var decodedPayload = System.Text.Encoding.UTF8.GetString(decodedBytes);
                    
        //             Console.WriteLine($"Decoded JWT payload: {decodedPayload}");
                    
        //             // Parse JSON to get user_id
        //             var payloadObj = JsonSerializer.Deserialize<JsonElement>(decodedPayload);
        //             if (payloadObj.TryGetProperty("user_id", out var userIdElement))
        //             {
        //                 var userId = userIdElement.GetString();
        //                 Console.WriteLine($"Extracted user ID: {userId}");
        //                 return userId;
        //             }
        //             else
        //             {
        //                 Console.WriteLine("user_id property not found in JWT payload");
        //                 // List all available properties for debugging
        //                 foreach (var property in payloadObj.EnumerateObject())
        //                 {
        //                     Console.WriteLine($"Available property: {property.Name} = {property.Value}");
        //                 }
        //             }
        //         }
        //         else
        //         {
        //             Console.WriteLine($"Invalid JWT token format. Expected 3 parts, got {parts.Length}");
        //         }
        //     }
        //     catch (Exception ex)
        //     {
        //         Console.WriteLine($"Warning: Could not extract user ID from token: {ex.Message}");
        //         Console.WriteLine($"Token (first 50 chars): {token?.Substring(0, Math.Min(50, token?.Length ?? 0))}...");
        //     }
            
        //     return null;
        // }

        // public string GetCurrentUserId()
        // {
        //     return _currentUserId;
        // }

        // public string GetCurrentToken()
        // {
        //     return _currentToken;
        // }

        // public bool IsAuthenticated()
        // {
        //     return !string.IsNullOrEmpty(_currentToken) && !string.IsNullOrEmpty(_currentUserId);
        // }

        // public async Task<bool> ValidateAdminAsync(string password)
        // {
        //     try
        //     {
        //         Console.WriteLine($"\n=== Admin Login Attempt ===");
                
        //         // For now, use a hardcoded admin password until backend implements admin auth
        //         // TODO: Replace with actual backend admin auth when available
        //         bool isValid = password == "admin123";
                
        //         if (isValid)
        //         {
        //             Console.WriteLine("âœ… Admin authentication successful!");
        //         }
        //         else
        //         {
        //             Console.WriteLine("âŒ Admin authentication failed: Invalid password");
        //         }
                
        //         return isValid;
        //     }
        //     catch (Exception ex)
        //     {
        //         Console.WriteLine($"âŒ Admin authentication error: {ex.Message}");
        //         return false;
        //     }
        // }

        // public async Task<bool> LogoutAsync()
        // {
        //     if (string.IsNullOrEmpty(_currentToken))
        //     {
        //         Console.WriteLine("No active session to logout");
        //         return false;
        //     }

        //     try
        //     {
        //         // Add the authorization header
        //         _httpClient.DefaultRequestHeaders.Authorization = 
        //             new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _currentToken);

        //         // Send logout request
        //         var response = await _httpClient.PostAsync($"{_baseUrl}/auth/logout", null);
                
        //         if (response.IsSuccessStatusCode)
        //         {
        //             Console.WriteLine("âœ… Logout successful");
        //         }
        //         else
        //         {
        //             var errorContent = await response.Content.ReadAsStringAsync();
        //             Console.WriteLine($"âŒ Logout failed: {response.StatusCode}");
        //             Console.WriteLine($"Error details: {errorContent}");
        //         }
                
        //         // Clear authentication data regardless of backend response
        //         _currentToken = null;
        //         _currentUserId = null;
        //         ClearAuthenticationData();
                
        //         return true;
        //     }
        //     catch (Exception ex)
        //     {
        //         Console.WriteLine($"âŒ Logout error: {ex.Message}");
                
        //         // Clear authentication data even if backend call fails
        //         _currentToken = null;
        //         _currentUserId = null;
        //         ClearAuthenticationData();
                
        //         return false;
        //     }
        // }

        public async Task<bool> IsEmailVerifiedAsync(string email)
        {
            // This would need to be implemented in the backend
            // For now, assume all emails are verified if login was successful
            return true;
        }

        // Debug method to check user in database - no longer needed with API approach
        public async Task<bool> CheckUserInDatabase(string email)
        {
            Console.WriteLine("\nDebug: User verification is now handled by the backend API");
            return true;
        }



        public async Task<UserExamStatus> GetUserExamStatusAsync()
        {
            try
            {
                if (string.IsNullOrEmpty(_currentUserId) || string.IsNullOrEmpty(_currentToken))
                {
                    throw new InvalidOperationException("User not authenticated. Please login first.");
                }

                Console.WriteLine($"Getting exam status for user: {_currentUserId}");

                var request = new HttpRequestMessage(HttpMethod.Get, $"{_baseUrl}/auth/user/exam-status/{_currentUserId}");
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _currentToken);

                var response = await _httpClient.SendAsync(request);

                if (response.IsSuccessStatusCode)
                {
                    var responseString = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Exam status response: {responseString}");

                    var options = new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    };

                    var examStatus = JsonSerializer.Deserialize<UserExamStatus>(responseString, options);
                    return examStatus;
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Failed to get exam status: {response.StatusCode} - {errorContent}");
                    throw new Exception($"Failed to get exam status: {response.StatusCode}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error getting exam status: {ex.Message}");
                throw;
            }
        }

        public async Task<UserComprehensiveStatus> GetUserComprehensiveStatusAsync()
        {
            try
            {
                if (string.IsNullOrEmpty(_currentUserId) || string.IsNullOrEmpty(_currentToken))
                {
                    throw new InvalidOperationException("User not authenticated. Please login first.");
                }

                Console.WriteLine($"Getting comprehensive status for user: {_currentUserId}");

                var request = new HttpRequestMessage(HttpMethod.Get, $"{_baseUrl}/auth/user/comprehensive-status/{_currentUserId}");
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _currentToken);

                var response = await _httpClient.SendAsync(request);

                if (response.IsSuccessStatusCode)
                {
                    var responseString = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Comprehensive status response: {responseString}");

                    var options = new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    };

                    var comprehensiveStatus = JsonSerializer.Deserialize<UserComprehensiveStatus>(responseString, options);
                    return comprehensiveStatus;
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Failed to get comprehensive status: {response.StatusCode} - {errorContent}");
                    throw new Exception($"Failed to get comprehensive status: {response.StatusCode}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error getting comprehensive status: {ex.Message}");
                throw;
            }
        }

        public async Task<bool> ShouldRedirectToTechnicalInterviewAsync()
        {
            try
            {
                var comprehensiveStatus = await GetUserComprehensiveStatusAsync();
                
                Console.WriteLine($"=== DEBUG: Comprehensive Status ===");
                Console.WriteLine($"Current Round: {comprehensiveStatus.CurrentRound}");
                Console.WriteLine($"Current Section: {comprehensiveStatus.CurrentSection}");
                Console.WriteLine($"Next Action: {comprehensiveStatus.NextAction}");
                Console.WriteLine($"Overall Status: {comprehensiveStatus.OverallStatus}");
                
                if (comprehensiveStatus.Round1 != null)
                {
                    Console.WriteLine($"Round 1 Status: {comprehensiveStatus.Round1.Status}");
                    Console.WriteLine($"Aptitude Passed: {comprehensiveStatus.Round1.Aptitude?.Passed}");
                    Console.WriteLine($"Technical Passed: {comprehensiveStatus.Round1.Technical?.Passed}");
                    Console.WriteLine($"Coding Passed: {comprehensiveStatus.Round1.Coding?.Passed}");
                }
                
                // Check if Round 1 is completed and user should proceed to Round 2 (Technical Interview)
                bool round1Completed = comprehensiveStatus.Round1?.Status == "pass" &&
                                      comprehensiveStatus.Round1?.Aptitude?.Passed == true &&
                                      comprehensiveStatus.Round1?.Technical?.Passed == true &&
                                      comprehensiveStatus.Round1?.Coding?.Passed == true;
                
                // Check if user is in Round 2 and should start technical interview
                bool shouldStartTechnicalInterview = comprehensiveStatus.CurrentRound == 2 &&
                                                   comprehensiveStatus.NextAction == "start_technical_interview";
                
                // Check if Round 1 is completed and should redirect to technical interview
                bool round1CompletedRedirect = comprehensiveStatus.NextAction == "round1_completed_redirect_to_technical";
                
                // Additional check: if Round 1 is completed, redirect regardless of Round 2 assignment
                bool round1CompletedSimple = comprehensiveStatus.Round1?.Status == "pass";
                
                Console.WriteLine($"Round 1 completed (strict): {round1Completed}");
                Console.WriteLine($"Round 1 completed (simple): {round1CompletedSimple}");
                Console.WriteLine($"Should start technical interview: {shouldStartTechnicalInterview}");
                Console.WriteLine($"Round 1 completed redirect: {round1CompletedRedirect}");
                Console.WriteLine($"Final decision: {round1Completed || shouldStartTechnicalInterview || round1CompletedSimple || round1CompletedRedirect}");
                Console.WriteLine($"=== END DEBUG ===");
                
                return round1Completed || shouldStartTechnicalInterview || round1CompletedSimple || round1CompletedRedirect;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error checking if should redirect to technical interview: {ex.Message}");
                Console.WriteLine($"Stack trace: {ex.StackTrace}");
                return false;
            }
        }

        public async Task<int> GetUserRoundAsync()
        {
            try
            {
                var comprehensiveStatus = await GetUserComprehensiveStatusAsync();
                Console.WriteLine($"GetUserRoundAsync: User is in round {comprehensiveStatus.CurrentRound}");
                return comprehensiveStatus.CurrentRound;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error getting user round: {ex.Message}");
                Console.WriteLine($"Stack trace: {ex.StackTrace}");
                return 1; // Default to Round 1 if there's an error
            }
        }
    }

    // Class to deserialize the token response
    public class TokenResponse
    {
        public string AccessToken { get; set; }
        public string TokenType { get; set; }
        public int ExpiresIn { get; set; }
        public string RefreshToken { get; set; }
    }

    // Class to deserialize comprehensive user status
    public class UserComprehensiveStatus
    {
        [JsonPropertyName("user_id")]
        public string UserId { get; set; }
        
        [JsonPropertyName("overall_status")]
        public string OverallStatus { get; set; }
        
        [JsonPropertyName("current_round")]
        public int CurrentRound { get; set; }
        
        [JsonPropertyName("current_section")]
        public string CurrentSection { get; set; }
        
        [JsonPropertyName("next_action")]
        public string NextAction { get; set; }
        
        [JsonPropertyName("progress_percentage")]
        public int ProgressPercentage { get; set; }
        
        [JsonPropertyName("round_1")]
        public Round1ComprehensiveStatus Round1 { get; set; }
        
        [JsonPropertyName("round_2")]
        public Round2ComprehensiveStatus Round2 { get; set; }
        
        [JsonPropertyName("round_3")]
        public Round3ComprehensiveStatus Round3 { get; set; }
    }

    public class Round1ComprehensiveStatus
    {
        public string Status { get; set; }
        public SectionComprehensiveStatus Aptitude { get; set; }
        public SectionComprehensiveStatus Technical { get; set; }
        public SectionComprehensiveStatus Coding { get; set; }
    }

    public class SectionComprehensiveStatus
    {
        public string Status { get; set; }
        public bool Passed { get; set; }
        public bool Completed { get; set; }
    }

    public class Round2ComprehensiveStatus
    {
        public bool Assigned { get; set; }
        
        [JsonPropertyName("slot_id")]
        public string SlotId { get; set; }
        
        [JsonPropertyName("slot_date")]
        public string SlotDate { get; set; }
        
        [JsonPropertyName("slot_time")]
        public string SlotTime { get; set; }
        
        [JsonPropertyName("technical_interview")]
        public SectionComprehensiveStatus TechnicalInterview { get; set; }
    }

    public class Round3ComprehensiveStatus
    {
        [JsonPropertyName("hr_interview")]
        public SectionComprehensiveStatus HrInterview { get; set; }
    }
} 
