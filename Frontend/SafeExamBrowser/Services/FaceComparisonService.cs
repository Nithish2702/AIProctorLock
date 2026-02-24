using System;
using System.Net.Http;
using System.Threading.Tasks;
using System.Text.Json;
using System.Text;
using System.IO;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Drawing;
using SafeExamBrowser.Config;

namespace SafeExamBrowser.Services
{
    public class FaceComparisonService
    {
        private readonly HttpClient _httpClient;
        private readonly string _baseUrl;
        private readonly AuthenticationService _authService;

        public FaceComparisonService(AuthenticationService authService = null)
        {
            _httpClient = new HttpClient();
            _baseUrl = BackendSettings.BaseUrl; // Use centralized configuration
            _httpClient.Timeout = TimeSpan.FromSeconds(BackendSettings.TimeoutSeconds);
            _authService = authService;
        }

        public class FaceComparisonResponse
        {
            public string user_id { get; set; }
            public string user_name { get; set; }
            public string user_email { get; set; }
            public FaceComparisonResult comparison_result { get; set; }
            public object settings { get; set; }
            public string message { get; set; }
        }

        public class FaceComparisonResult
        {
            public bool is_match { get; set; }
            public float similarity_percentage { get; set; }
            public float distance { get; set; }
            public float threshold { get; set; }
            public float custom_threshold { get; set; }
            public string model_used { get; set; }
            public bool deepface_verified { get; set; }
        }

        public async Task<FaceComparisonResponse> CompareFacesAsync(Bitmap capturedImage, string userId)
        {
            try
            {
                // Validate input parameters
                if (capturedImage == null)
                {
                    throw new ArgumentException("Captured image cannot be null");
                }

                if (string.IsNullOrEmpty(userId))
                {
                    throw new ArgumentException("User ID cannot be null or empty");
                }

                // Convert bitmap to byte array
                byte[] imageBytes;
                using (var ms = new MemoryStream())
                {
                    capturedImage.Save(ms, System.Drawing.Imaging.ImageFormat.Jpeg);
                    imageBytes = ms.ToArray();
                }

                // Validate image size
                if (imageBytes.Length == 0)
                {
                    throw new Exception("Image data is empty. Please try capturing the image again.");
                }

                // Create multipart form data
                using (var formData = new MultipartFormDataContent())
                {
                    // Add the image file
                    var imageContent = new ByteArrayContent(imageBytes);
                    imageContent.Headers.Add("Content-Type", "image/jpeg");
                    formData.Add(imageContent, "uploaded_image", "captured_image.jpg");

                    // Add user_id
                    formData.Add(new StringContent(userId), "user_id");

                    // Add optional parameters with default values
                    formData.Add(new StringContent("VGG-Face"), "model");
                    formData.Add(new StringContent("opencv"), "detector");
                    formData.Add(new StringContent("70.0"), "similarity_threshold");

                    // Add authorization header if available
                    if (_authService != null)
                    {
                        var token = _authService.GetCurrentToken();
                        if (!string.IsNullOrEmpty(token))
                        {
                            _httpClient.DefaultRequestHeaders.Authorization = 
                                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
                        }
                    }

                    // Make the request
                    var response = await _httpClient.PostAsync($"{_baseUrl}/face/compare-faces", formData);
                    
                    if (response.IsSuccessStatusCode)
                    {
                        var responseContent = await response.Content.ReadAsStringAsync();
                        var result = JsonSerializer.Deserialize<FaceComparisonResponse>(responseContent, new JsonSerializerOptions
                        {
                            PropertyNameCaseInsensitive = true
                        });
                        return result;
                    }
                    else
                    {
                        var errorContent = await response.Content.ReadAsStringAsync();
                        var errorMessage = $"Face comparison failed: {response.StatusCode}";
                        
                        // Provide more specific error messages for common issues
                        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                        {
                            errorMessage += " - User not found in database. Please check your credentials.";
                        }
                        else if (response.StatusCode == System.Net.HttpStatusCode.BadRequest)
                        {
                            errorMessage += " - Invalid image format or no face detected. Please ensure your face is clearly visible.";
                        }
                        else if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                        {
                            errorMessage += " - Authentication failed. Please log in again.";
                        }
                        else
                        {
                            errorMessage += $" - {errorContent}";
                        }
                        
                        throw new Exception(errorMessage);
                    }
                }
            }
            catch (HttpRequestException ex)
            {
                throw new Exception($"Network error during face comparison. Please check your internet connection and try again. Details: {ex.Message}");
            }
            catch (TaskCanceledException ex)
            {
                throw new Exception($"Face comparison timed out. Please try again. Details: {ex.Message}");
            }
            catch (Exception ex)
            {
                throw new Exception($"Error during face comparison: {ex.Message}");
            }
        }

        /// <summary>
        /// Gets retry suggestions based on the face comparison result
        /// </summary>
        /// <param name="result">The face comparison result</param>
        /// <returns>Suggestions for improving the next attempt</returns>
        public string GetRetrySuggestions(FaceComparisonResult result)
        {
            if (result == null)
            {
                return "Please ensure your face is clearly visible and well-lit.";
            }

            var suggestions = new System.Text.StringBuilder();
            
            if (result.similarity_percentage < 50)
            {
                suggestions.AppendLine("• Ensure your face is clearly visible in the camera");
                suggestions.AppendLine("• Check that lighting is adequate and even");
                suggestions.AppendLine("• Remove any glasses, hats, or accessories that might interfere");
            }
            else if (result.similarity_percentage < 70)
            {
                suggestions.AppendLine("• Try adjusting your position to match your registered photo");
                suggestions.AppendLine("• Ensure good lighting without shadows on your face");
                suggestions.AppendLine("• Look directly at the camera");
            }
            else
            {
                suggestions.AppendLine("• You're very close! Try adjusting your position slightly");
                suggestions.AppendLine("• Ensure consistent lighting conditions");
                suggestions.AppendLine("• Make sure your face is centered in the frame");
            }

            suggestions.AppendLine("• Wait a moment for the camera to focus before capturing");
            suggestions.AppendLine("• Keep your head still during capture");

            return suggestions.ToString();
        }

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);
    }
}
