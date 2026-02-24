using System;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Text.Json;
using TechnicalInterview111.Models;
using System.Security.Claims;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using TechnicalInterview111.Config;

namespace TechnicalInterview111.Services
{
    public class AuthenticationService
    {
        private readonly HttpClient _httpClient;
        private readonly string _baseUrl;
        private string _accessToken;
        private string _refreshToken;
        private string _userId; // Store user ID from JWT token

        // Static instance for sharing across the application
        public static AuthenticationService SharedInstance { get; private set; } = new AuthenticationService();

        public AuthenticationService()
        {
            _httpClient = new HttpClient();
            _baseUrl = BackendSettings.BaseUrl; // Use centralized configuration
            _httpClient.Timeout = TimeSpan.FromSeconds(BackendSettings.TimeoutSeconds);
            
            // Try to load authentication from shared file (from SafeExamBrowser)
            LoadSharedAuthentication();
        }

        public class LoginRequest
        {
            public string email { get; set; }
            public string password { get; set; }
        }

        public class LoginResponse
        {
            public string access_token { get; set; }
            public string token_type { get; set; }
            public int expires_in { get; set; }
            public string refresh_token { get; set; }
        }

        public class UserInfo
        {
            public string user_id { get; set; }
            public string email { get; set; }
            public string full_name { get; set; }
            public string role { get; set; }
        }

        private void ExtractUserIdFromToken(string token)
        {
            try
            {
                if (string.IsNullOrEmpty(token))
                    return;

                var handler = new JwtSecurityTokenHandler();
                var jsonToken = handler.ReadJwtToken(token);
                
                // Debug: Print all claims in the token
                Console.WriteLine("=== JWT Token Claims ===");
                foreach (var claim in jsonToken.Claims)
                {
                    Console.WriteLine($"Claim: {claim.Type} = {claim.Value}");
                }
                Console.WriteLine("========================");
                
                // Look for user_id claim in the token
                var userIdClaim = jsonToken.Claims.FirstOrDefault(c => c.Type == "user_id");
                if (userIdClaim != null)
                {
                    _userId = userIdClaim.Value;
                    Console.WriteLine($"Extracted user ID from token: {_userId}");
                }
                else
                {
                    Console.WriteLine("Warning: No user_id claim found in JWT token");
                    // Try alternative claim names
                    var subClaim = jsonToken.Claims.FirstOrDefault(c => c.Type == "sub");
                    if (subClaim != null)
                    {
                        Console.WriteLine($"Found 'sub' claim: {subClaim.Value}");
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error extracting user ID from token: {ex.Message}");
            }
        }

        public async Task<(bool success, string errorMessage)> ValidateUserAsync(string email, string password)
        {
            try
            {
                Console.WriteLine($"\n=== Login Attempt ===");
                Console.WriteLine($"Email: {email}");
                Console.WriteLine($"Password length: {password?.Length ?? 0}");

                var loginRequest = new LoginRequest
                {
                    email = email,
                    password = password
                };

                var json = JsonSerializer.Serialize(loginRequest);
                var content = new StringContent(json, Encoding.UTF8, "application/json");

                var url = $"{_baseUrl}/auth/login";
                Console.WriteLine($"Request URL: {url}");

                var response = await _httpClient.PostAsync(url, content);

                if (response.IsSuccessStatusCode)
                {
                    var responseContent = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"Response received: {responseContent}");

                    // Check if the response contains an error message even with 200 status
                    if (responseContent.Contains("error") || responseContent.Contains("invalid") || responseContent.Contains("failed"))
                    {
                        Console.WriteLine("❌ Response contains error indicators despite 200 status");
                        return (false, "Invalid username or password. Please try again.");
                    }

                    var loginResponse = JsonSerializer.Deserialize<LoginResponse>(responseContent, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });

                    if (loginResponse != null && !string.IsNullOrEmpty(loginResponse.access_token))
                    {
                        _accessToken = loginResponse.access_token;
                        _refreshToken = loginResponse.refresh_token;

                        // Extract user ID from the JWT token
                        ExtractUserIdFromToken(_accessToken);

                        Console.WriteLine("✅ Login successful!");
                        Console.WriteLine($"Access token received: {_accessToken?.Substring(0, Math.Min(20, _accessToken.Length))}...");
                        Console.WriteLine($"Token expires in: {loginResponse.expires_in} seconds");
                        
                        return (true, null);
                    }
                    else
                    {
                        Console.WriteLine("❌ Login response is null or missing access token");
                        return (false, "Invalid username or password. Please try again.");
                    }
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"❌ Login failed: {response.StatusCode} - {errorContent}");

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

                return (false, "Login failed. Please try again.");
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
                Console.WriteLine($"❌ Authentication error: {ex.Message}");
                Console.WriteLine($"Stack trace: {ex.StackTrace}");
                return (false, "An unexpected error occurred. Please try again.");
            }
        }

        public async Task<bool> IsEmailVerifiedAsync(string email)
        {
            try
            {
                // For now, we'll assume email is verified if login was successful
                // You can implement a separate endpoint for email verification if needed
                return !string.IsNullOrEmpty(_accessToken);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Email verification check error: {ex.Message}");
                return false;
            }
        }

        public string GetAccessToken()
        {
            return _accessToken;
        }

        public string GetRefreshToken()
        {
            return _refreshToken;
        }

        public string GetUserId()
        {
            return _userId;
        }

        public bool IsAuthenticated()
        {
            return !string.IsNullOrEmpty(_accessToken);
        }

        public void Logout()
        {
            _accessToken = null;
            _refreshToken = null;
            _userId = null;
        }

        public void SetCredentials(string email, string token)
        {
            _accessToken = token;
            ExtractUserIdFromToken(token);
            Console.WriteLine($"Credentials set for user: {email}");
        }

        public async Task<bool> ValidateStoredTokenAsync()
        {
            try
            {
                if (string.IsNullOrEmpty(_accessToken))
                {
                    Console.WriteLine("No access token available");
                    return false;
                }

                Console.WriteLine("Validating stored token...");

                var request = new HttpRequestMessage(HttpMethod.Post, $"{_baseUrl}/auth/tokens/validate");
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _accessToken);

                var response = await _httpClient.SendAsync(request);

                if (response.IsSuccessStatusCode)
                {
                    Console.WriteLine("Token validation successful");
                    return true;
                }
                else
                {
                    Console.WriteLine($"Token validation failed: {response.StatusCode}");
                    return false;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error validating token: {ex.Message}");
                return false;
            }
        }

        private void LoadSharedAuthentication()
        {
            try
            {
                string authFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ProctorLockExam", "shared_auth.json");
                
                if (File.Exists(authFile))
                {
                    string jsonContent = File.ReadAllText(authFile);
                    var authData = JsonSerializer.Deserialize<Dictionary<string, string>>(jsonContent);
                    
                    if (authData != null && authData.ContainsKey("access_token") && authData.ContainsKey("user_id"))
                    {
                        _accessToken = authData["access_token"];
                        _userId = authData["user_id"];
                        
                        // Set authorization header
                        _httpClient.DefaultRequestHeaders.Authorization = 
                            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _accessToken);
                        
                        Console.WriteLine($"Loaded shared authentication - User ID: {_userId}");
                        Console.WriteLine($"Auth service is now authenticated: {IsAuthenticated()}");
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error loading shared authentication: {ex.Message}");
            }
        }

        public void SaveSharedAuthentication()
        {
            try
            {
                if (!string.IsNullOrEmpty(_accessToken) && !string.IsNullOrEmpty(_userId))
                {
                    string appDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ProctorLockExam");
                    Directory.CreateDirectory(appDataDir);
                    
                    string authFile = Path.Combine(appDataDir, "shared_auth.json");
                    
                    var authData = new Dictionary<string, string>
                    {
                        ["access_token"] = _accessToken,
                        ["user_id"] = _userId
                    };
                    
                    string jsonContent = JsonSerializer.Serialize(authData);
                    File.WriteAllText(authFile, jsonContent);
                    
                    Console.WriteLine($"Saved shared authentication to: {authFile}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error saving shared authentication: {ex.Message}");
            }
        }

        public void Dispose()
        {
            _httpClient?.Dispose();
        }
    }
} 