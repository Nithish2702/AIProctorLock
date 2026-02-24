using System;
using System.Net.Http;
using System.Threading.Tasks;
using System.Diagnostics;

namespace SafeExamBrowser
{
    public static class TestConnection
    {
        public static async Task<bool> TestBackendHealth()
        {
            using (var client = new HttpClient())
            {
                try
                {
                    client.Timeout = TimeSpan.FromSeconds(10);
                    var response = await client.GetAsync("http://127.0.0.1:8000/health");
                    var content = await response.Content.ReadAsStringAsync();
                    
                    Debug.WriteLine($"Health check status: {response.StatusCode}");
                    Debug.WriteLine($"Health check response: {content}");
                    
                    return response.IsSuccessStatusCode;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Health check failed: {ex.Message}");
                    return false;
                }
            }
        }

        public static async Task<bool> TestLoginEndpoint()
        {
            using (var client = new HttpClient())
            {
                try
                {
                    client.Timeout = TimeSpan.FromSeconds(10);
                    
                    // Test with invalid credentials to see if endpoint responds
                    var payload = new { email = "test@test.com", password = "wrongpassword" };
                    var content = new System.Net.Http.StringContent(
                        Newtonsoft.Json.JsonConvert.SerializeObject(payload), 
                        System.Text.Encoding.UTF8, 
                        "application/json"
                    );
                    
                    var response = await client.PostAsync("http://127.0.0.1:8000/auth/login", content);
                    var responseString = await response.Content.ReadAsStringAsync();
                    
                    Debug.WriteLine($"Login endpoint test status: {response.StatusCode}");
                    Debug.WriteLine($"Login endpoint test response: {responseString}");
                    
                    // We expect 401 for wrong credentials, which means the endpoint is working
                    return response.StatusCode == System.Net.HttpStatusCode.Unauthorized;
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Login endpoint test failed: {ex.Message}");
                    return false;
                }
            }
        }
    }
} 
