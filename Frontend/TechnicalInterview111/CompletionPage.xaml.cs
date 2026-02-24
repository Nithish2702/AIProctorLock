using System;
using System.Windows;
using System.Windows.Threading;
using System.Threading.Tasks;
using TechnicalInterview111.Services;

namespace TechnicalInterview111
{
    public partial class CompletionPage : Window
    {
        private readonly string username;
        private readonly AuthenticationService _authService;
        private readonly HRInterviewService _hrInterviewService;
        private DispatcherTimer countdownTimer;
        private int remainingSeconds = 15; // 15 seconds before closing

        public CompletionPage(string username, AuthenticationService authService = null)
        {
            InitializeComponent();
            this.username = username;
            this._authService = authService ?? AuthenticationService.SharedInstance;
            this._hrInterviewService = new HRInterviewService(_authService);
            
            // Set up countdown timer
            countdownTimer = new DispatcherTimer();
            countdownTimer.Interval = TimeSpan.FromSeconds(1);
            countdownTimer.Tick += CountdownTimer_Tick;
            
            // Start the completion process
            StartCompletionProcess();
        }

        private async void StartCompletionProcess()
        {
            try
            {
                // Start countdown timer
                countdownTimer.Start();
                
                // Call HR interview evaluation in background
                await CallHREvaluationAsync();
                
                // Wait for countdown to complete
                // The timer will handle application closure
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in completion process: {ex.Message}");
                // Continue with countdown even if evaluation fails
            }
        }

        private async Task CallHREvaluationAsync()
        {
            try
            {
                Console.WriteLine("Starting HR interview evaluation...");
                
                // Get user ID for evaluation
                var userId = await GetUserIdFromUsername(username);
                if (!string.IsNullOrEmpty(userId))
                {
                    // Call HR interview evaluation
                    var evaluationResult = await _hrInterviewService.EvaluateAnswersAsync(userId);
                    Console.WriteLine($"HR interview evaluation completed. Average score: {evaluationResult?.average_score}");
                }
                else
                {
                    Console.WriteLine("Failed to get user ID for HR evaluation");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error during HR evaluation: {ex.Message}");
                // Don't throw - let the completion continue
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
                CloseApplication();
            }
        }

        private void CloseApplication()
        {
            try
            {
                Console.WriteLine("Closing application...");
                
                // Close all windows and exit application
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error closing application: {ex.Message}");
                // Force close if normal shutdown fails
                Environment.Exit(0);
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