using System;
using System.Windows;
using TechnicalInterview111.Services;
using TechnicalInterview111.Config;

namespace TechnicalInterview111
{
    public partial class TestBackendConnection : Window
    {
        private readonly TechnicalInterviewService _technicalInterviewService;

        public TestBackendConnection()
        {
            InitializeComponent();
            _technicalInterviewService = new TechnicalInterviewService();
        }

        private async void TestConnection_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                resultText.Text = "Testing connection...";
                
                // Test with a sample user ID
                string testUserId = "test_user_123";
                var questions = await _technicalInterviewService.GetTechnicalQuestionsAsync(testUserId);
                
                if (questions != null && questions.Count > 0)
                {
                    resultText.Text = $"✅ Connection successful!\n\nFetched {questions.Count} questions:\n\n";
                    for (int i = 0; i < questions.Count; i++)
                    {
                        resultText.Text += $"{i + 1}. {questions[i]}\n\n";
                    }
                }
                else
                {
                    resultText.Text = "⚠️ Connection successful but no questions returned.";
                }
            }
            catch (Exception ex)
            {
                resultText.Text = $"❌ Connection failed: {ex.Message}\n\nPlease ensure:\n1. Backend is running on {BackendSettings.BaseUrl}\n2. MongoDB is connected\n3. Environment variables are set";
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }
    }
} 