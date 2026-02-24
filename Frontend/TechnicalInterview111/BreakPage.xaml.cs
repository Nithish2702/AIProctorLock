using System;
using System.Windows;
using System.Windows.Threading;
using TechnicalInterview111.Services;
using System.Threading.Tasks;

namespace TechnicalInterview111
{
    public partial class BreakPage : Window
    {
        private readonly string username;
        private readonly AuthenticationService _authService;
        private readonly TechnicalInterviewService _technicalInterviewService;
        private DispatcherTimer countdownTimer;
        private int remainingSeconds = 15; // 15 seconds break
        private bool evaluationCompleted = false;

        public BreakPage(string username, AuthenticationService authService = null)
        {
            InitializeComponent();
            this.username = username;
            this._authService = authService ?? AuthenticationService.SharedInstance;
            this._technicalInterviewService = new TechnicalInterviewService(_authService);
            
            // Set up countdown timer
            countdownTimer = new DispatcherTimer();
            countdownTimer.Interval = TimeSpan.FromSeconds(1);
            countdownTimer.Tick += CountdownTimer_Tick;
            
            // Start the break process
            StartBreakProcess();
        }

        private async void StartBreakProcess()
        {
            try
            {
                // Start countdown timer
                countdownTimer.Start();
                
                // Call evaluation in background
                await CallEvaluationAsync();
                
                // Wait for countdown to complete
                // The timer will handle navigation to HR interview
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in break process: {ex.Message}");
                // Continue with countdown even if evaluation fails
            }
        }

        private async Task CallEvaluationAsync()
        {
            try
            {
                Console.WriteLine("Starting technical interview evaluation...");
                
                // Get user ID for evaluation
                var userId = await GetUserIdFromUsername(username);
                if (!string.IsNullOrEmpty(userId))
                {
                    // Call evaluation
                    var evaluationResult = await _technicalInterviewService.EvaluateAnswersAsync(userId);
                    Console.WriteLine($"Technical interview evaluation completed. Average score: {evaluationResult?.average_score}");
                    evaluationCompleted = true;
                }
                else
                {
                    Console.WriteLine("Failed to get user ID for evaluation");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error during evaluation: {ex.Message}");
                // Don't throw - let the break continue
            }
        }

        private async Task<string> GetUserIdFromUsername(string username)
        {
            try
            {
                // This is a simplified version - you might need to implement this based on your backend
                // For now, we'll use the username as the user ID
                return username;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error getting user ID: {ex.Message}");
                return null;
            }
        }

        private void CountdownTimer_Tick(object sender, EventArgs e)
        {
            remainingSeconds--;
            
            // Update timer display
            var minutes = remainingSeconds / 60;
            var seconds = remainingSeconds % 60;
            TimerText.Text = $"{minutes:D2}:{seconds:D2}";
            
            if (remainingSeconds <= 0)
            {
                countdownTimer.Stop();
                NavigateToHRInterview();
            }
        }

        private async void NavigateToHRInterview()
        {
            try
            {
                // Prepare HR interview
                string userId = await GetUserIdFromUsername(username);
                HRInterview.Services.AuthenticationService hrAuthService = null;
                HRInterview.Services.HRInterviewService hrInterviewService = null;
                
                // Use the shared authentication service for HR interview
                hrAuthService = HRInterview.Services.AuthenticationService.SharedInstance;
                
                // Copy tokens from technical interview to HR interview shared instance
                hrAuthService.SetAccessToken(_authService.GetAccessToken());
                hrAuthService.SetRefreshToken(_authService.GetRefreshToken());
                
                if (!string.IsNullOrEmpty(userId))
                {
                    // Create HR interview service with authenticated service
                    hrInterviewService = new HRInterview.Services.HRInterviewService(hrAuthService);
                    bool assigned = await hrInterviewService.AssignHRQuestionsAsync(userId);
                    if (assigned)
                    {
                        Console.WriteLine("HR questions assigned successfully");
                    }
                    else
                    {
                        Console.WriteLine("Failed to assign HR questions, but continuing...");
                    }
                }

                // Launch HR interview instruction page with authenticated service
                if (hrAuthService != null)
                {
                    var hrInstructionPage = new HRInterview.InstructionPage(username);
                    hrInstructionPage.Show();
                }

                // Close the break page
                this.Close();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error transitioning to HR interview: {ex.Message}");
                MessageBox.Show("Error preparing HR interview. Please contact support.", 
                              "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                this.Close();
            }
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            // Stop timer if window is closing
            if (countdownTimer != null)
            {
                countdownTimer.Stop();
            }
            base.OnClosing(e);
        }
    }
} 