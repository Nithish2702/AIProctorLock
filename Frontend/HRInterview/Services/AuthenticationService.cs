using System;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using System.Text.Json;
using HRInterview.Models;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using HRInterview.Config;

namespace HRInterview.Services
{
    public class AuthenticationService
    {
        private readonly HttpClient _httpClient;
        private readonly string _baseUrl;
        private string _accessToken;
        private string _refreshToken;
        private string _userId;

        // Static instance for sharing across the application
        public static AuthenticationService SharedInstance { get; private set; } = new AuthenticationService();

        public AuthenticationService()
        {
            _httpClient = new HttpClient();
            _baseUrl = BackendSettings.BaseUrl; // Use centralized configuration
            _httpClient.Timeout = TimeSpan.FromSeconds(BackendSettings.TimeoutSeconds);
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

        public async Task<bool> ValidateUserAsync(string email, string password)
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

                    var loginResponse = JsonSerializer.Deserialize<LoginResponse>(responseContent, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });

                    if (loginResponse != null)
                    {
                        _accessToken = loginResponse.access_token;
                        _refreshToken = loginResponse.refresh_token;

                        // Extract user ID from JWT token
                        ExtractUserIdFromToken(_accessToken);

                        Console.WriteLine("✅ Login successful!");
                        Console.WriteLine($"Access token received: {_accessToken?.Substring(0, Math.Min(20, _accessToken.Length))}...");
                        Console.WriteLine($"Token expires in: {loginResponse.expires_in} seconds");
                        
                        return true;
                    }
                }
                else
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    Console.WriteLine($"❌ Login failed: {response.StatusCode} - {errorContent}");
                }

                return false;
            }
            catch (HttpRequestException ex)
            {
                Console.WriteLine($"❌ HTTP request error: {ex.Message}");
                return false;
            }
            catch (TaskCanceledException ex)
            {
                Console.WriteLine($"❌ Request timeout: {ex.Message}");
                return false;
            }
            catch (JsonException ex)
            {
                Console.WriteLine($"❌ JSON parsing error: {ex.Message}");
                return false;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Unexpected error: {ex.Message}");
                return false;
            }
        }

        public async Task<bool> IsEmailVerifiedAsync(string email)
        {
            // For now, return true since we're using backend authentication
            // This can be enhanced later if needed
            return true;
        }

        public string GetAccessToken()
        {
            return _accessToken;
        }

        public string GetRefreshToken()
        {
            return _refreshToken;
        }

        public void SetAccessToken(string token)
        {
            _accessToken = token;
            // Extract user ID from the token when it's set
            if (!string.IsNullOrEmpty(token))
            {
                ExtractUserIdFromToken(token);
            }
        }

        public void SetRefreshToken(string token)
        {
            _refreshToken = token;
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

        public string GetUserId()
        {
            return _userId;
        }

        public void SetUserId(string userId)
        {
            _userId = userId;
        }

        private void ExtractUserIdFromToken(string token)
        {
            try
            {
                if (string.IsNullOrEmpty(token))
                    return;

                var handler = new JwtSecurityTokenHandler();
                var jsonToken = handler.ReadJwtToken(token);

                var userIdClaim = jsonToken.Claims.FirstOrDefault(claim => claim.Type == "user_id");
                if (userIdClaim != null)
                {
                    _userId = userIdClaim.Value;
                    Console.WriteLine($"Extracted user ID from token: {_userId}");
                }
                else
                {
                    Console.WriteLine("No user_id claim found in token");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error extracting user ID from token: {ex.Message}");
            }
        }

        public void Dispose()
        {
            _httpClient?.Dispose();
        }
    }
} 