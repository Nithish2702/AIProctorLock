#nullable enable
using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using AForge.Video.DirectShow;
using System.Windows.Media.Imaging;
using System.Drawing;
using WpfImage = System.Windows.Controls.Image;
using System.Windows.Interop;
using System.Runtime.InteropServices;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Media;
using System.Globalization;
using System.Windows.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SafeExamBrowser.Services;
using System.IO;
using SafeExamBrowser.Models;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using SafeExamBrowser.Services;
using System.IO;
using SafeExamBrowser.Models;
using SafeExamBrowser.Config;

namespace SafeExamBrowser
{
    public partial class ExamPage : Window, INotifyPropertyChanged
    {
        private DispatcherTimer examTimer;
        private TimeSpan remainingTime;
        private int currentQuestionIndex = 0;
        private VideoCaptureDevice videoSource;
        private FilterInfoCollection videoDevices;
        private Bitmap latestFrame;
        private bool isCameraInitialized = false;
        public ObservableCollection<SectionSummary> Sections { get; set; }
        private int currentSection = 1; // Track current section (1: Aptitude, 2: Technical, 3: Coding)
        private bool _isSubmitting = false;
        private object _submitLock = new object(); // Lock object for thread safety
        private bool _isBreakTransition = false; // Flag to prevent closing during break transitions
        private bool _isExiting = false; // Flag to allow closing when user is intentionally exiting
        private AptitudeService _aptitudeService; // HTTP client for aptitude questions
        private TechnicalService _technicalService; // HTTP client for technical questions
        private CodingService _codingService; // HTTP client for coding questions

        // Separate question lists to prevent mixing
        private List<McqQuestion> aptitudeQuestions;
        private List<McqQuestion> technicalQuestions;
        private List<CodingQuestion> codingQuestions;
        private List<int> aptitudeUserAnswers;
        private List<int> technicalUserAnswers;
        private List<int> codingUserAnswers;
        private HashSet<int> visitedCodingQuestions = new HashSet<int>(); // Track visited coding questions

        // Add static AuthenticationService instance
        private static AuthenticationService _authService;

        // Add a property for the sidebar header
        public string SidebarHeader { get; set; }

        // WebSocket related fields
        private ClientWebSocket webSocket;
        private CancellationTokenSource webSocketCancellationToken;
        private bool isWebSocketConnected = false;
        private string currentUserId;
        private const int MAX_VIOLATIONS = 555;
        private int currentViolationCount = 0;
        
        // Frame sending timing control
        private DateTime lastFrameSentTime = DateTime.MinValue;
        private readonly TimeSpan frameSendInterval = TimeSpan.FromSeconds(5);

        // Static method to set AuthenticationService instance
        public static void SetAuthenticationService(AuthenticationService authService)
        {
            Console.WriteLine($"ExamPage.SetAuthenticationService: Called with authService: {(authService != null ? "NOT NULL" : "NULL")}");
            if (authService != null)
            {
                var userId = authService.GetCurrentUserId();
                var token = authService.GetCurrentToken();
                Console.WriteLine($"ExamPage.SetAuthenticationService: authService has UserId: {userId}, Token: {(token != null ? "Present" : "NULL")}");
            }
            _authService = authService;
            Console.WriteLine($"ExamPage.SetAuthenticationService: _authService set to: {(_authService != null ? "NOT NULL" : "NULL")}");
            // Update all services with the latest credentials
            UpdateServiceCredentialsFromAuthStatic();
        }

        // Static helper to update credentials for all ExamPage instances (if needed)
        private static void UpdateServiceCredentialsFromAuthStatic()
        {
            // This is a static context, so we can't access instance fields directly.
            // If you have a singleton or global instance, update it here.
            // Otherwise, rely on the instance method in the constructor.
        }

        // Instance method to update all services with the latest credentials
        private void UpdateServiceCredentialsFromAuth()
        {
            if (_authService != null)
            {
                var userId = _authService.GetCurrentUserId();
                var token = _authService.GetCurrentToken();
                Console.WriteLine($"ExamPage.UpdateServiceCredentialsFromAuth: Setting credentials for all services. UserId: {userId}, Token: {(token != null ? "Present" : "NULL")}");
                _aptitudeService?.SetUserCredentials(userId, token);
                _technicalService?.SetUserCredentials(userId, token);
                _codingService?.SetUserCredentials(userId, token);
            }
            else
            {
                Console.WriteLine("ExamPage.UpdateServiceCredentialsFromAuth: _authService is null!");
            }
        }

        // WebSocket connection methods
        private async Task InitializeWebSocketConnection()
        {
            try
            {
                if (_authService == null)
                {
                    Console.WriteLine("WebSocket: Authentication service is null, cannot connect");
                    return;
                }

                currentUserId = _authService.GetCurrentUserId();
                if (string.IsNullOrEmpty(currentUserId))
                {
                    Console.WriteLine("WebSocket: User ID is null or empty, cannot connect");
                    return;
                }

                webSocket = new ClientWebSocket();
                webSocketCancellationToken = new CancellationTokenSource();

                var baseUrl = BackendSettings.BaseUrl.Replace("http://", "ws://").Replace("https://", "wss://");
                var uri = new Uri($"{baseUrl}/ws/proctor/{currentUserId}");
                Console.WriteLine($"WebSocket: Attempting to connect to {uri}");

                await webSocket.ConnectAsync(uri, webSocketCancellationToken.Token);
                isWebSocketConnected = true;
                Console.WriteLine("WebSocket: Connected successfully");

                // Start listening for messages
                _ = Task.Run(ReceiveWebSocketMessages, webSocketCancellationToken.Token);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"WebSocket: Connection failed: {ex.Message}");
                isWebSocketConnected = false;
            }
        }

        private async Task ReceiveWebSocketMessages()
        {
            var buffer = new byte[4096];
            try
            {
                while (webSocket.State == WebSocketState.Open && !webSocketCancellationToken.Token.IsCancellationRequested)
                {
                    var result = await webSocket.ReceiveAsync(new ArraySegment<byte>(buffer), webSocketCancellationToken.Token);
                    if (result.MessageType == WebSocketMessageType.Text)
                    {
                        var message = Encoding.UTF8.GetString(buffer, 0, result.Count);
                        await HandleWebSocketMessage(message);
                    }
                    else if (result.MessageType == WebSocketMessageType.Close)
                    {
                        Console.WriteLine("WebSocket: Received close message");
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"WebSocket: Error receiving messages: {ex.Message}");
            }
            finally
            {
                isWebSocketConnected = false;
            }
        }

        private async Task HandleWebSocketMessage(string message)
        {
            try
            {
                Console.WriteLine($"SafeExamBrowser WebSocket: Processing message: {message}");
                var jsonDoc = JsonDocument.Parse(message);
                var root = jsonDoc.RootElement;

                if (root.TryGetProperty("violation", out var violationElement))
                {
                    if (violationElement.ValueKind != JsonValueKind.Null)
                    {
                        var violation = violationElement.GetString();
                        currentViolationCount = root.GetProperty("count").GetInt32();
                        var round = root.GetProperty("round").GetString();
                        var totalViolations = root.GetProperty("total_violations").GetInt32();
                        
                        Console.WriteLine($"SafeExamBrowser WebSocket: Violation detected: {violation}, count: {currentViolationCount}, round: {round}, total: {totalViolations}");
                        
                        await Dispatcher.InvokeAsync(() =>
                        {
                            ShowViolationWarning(violation, currentViolationCount, round, totalViolations);
                        });

                        if (currentViolationCount >= MAX_VIOLATIONS)
                        {
                            Console.WriteLine($"SafeExamBrowser WebSocket: Maximum violations reached ({currentViolationCount})");
                            await Dispatcher.InvokeAsync(() =>
                            {
                                ShowTerminationWarning();
                                TerminateExam();
                            });
                        }
                    }
                    else
                    {
                        var count = root.GetProperty("count").GetInt32();
                        var round = root.GetProperty("round").GetString();
                        var totalViolations = root.GetProperty("total_violations").GetInt32();
                        Console.WriteLine($"SafeExamBrowser WebSocket: No violation, count: {count}, round: {round}, total: {totalViolations}");
                    }
                }
                else if (root.TryGetProperty("termination", out var terminationElement))
                {
                    var terminationMessage = terminationElement.GetString();
                    var round = root.GetProperty("round").GetString();
                    var count = root.GetProperty("count").GetInt32();
                    Console.WriteLine($"SafeExamBrowser WebSocket: Termination message: {terminationMessage}, round: {round}, count: {count}");
                    await Dispatcher.InvokeAsync(() =>
                    {
                        ShowTerminationWarning(terminationMessage);
                        TerminateExam();
                    });
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"SafeExamBrowser WebSocket: Error handling message: {ex.Message}");
            }
        }

        private void ShowViolationWarning(string violation, int count, string round, int totalViolations)
        {
            var message = $"Proctoring Violation Detected!\n\nViolation: {violation}\nRound: {round}\nRound Count: {count}/{MAX_VIOLATIONS}\nTotal Violations: {totalViolations}\n\nPlease return to proper exam position.";
            MessageBox.Show(message, "Proctoring Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void ShowTerminationWarning(string message = null)
        {
            var terminationMessage = message ?? "Maximum violations reached. Exam terminated.";
            MessageBox.Show(terminationMessage, "Exam Terminated", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        private void TerminateExam()
        {
            try
            {
                // Stop the exam timer
                if (examTimer != null && examTimer.IsEnabled)
                {
                    examTimer.Stop();
                }

                // Stop the camera
                StopCamera();

                // Close websocket connection
                CloseWebSocketConnection();

                // Disable all controls
                DisableAllControls();

                // Show final message
                MessageBox.Show("Your exam has been terminated due to multiple proctoring violations. Please contact your administrator.", 
                    "Exam Terminated", MessageBoxButton.OK, MessageBoxImage.Error);

                // Close the application
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error terminating exam: {ex.Message}");
                Application.Current.Shutdown();
            }
        }

        private async void CloseWebSocketConnection()
        {
            try
            {
                if (webSocket != null && webSocket.State == WebSocketState.Open)
                {
                    await webSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Exam terminated", CancellationToken.None);
                }
                webSocketCancellationToken?.Cancel();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error closing WebSocket connection: {ex.Message}");
            }
        }

        private async Task SendFrameToWebSocket(Bitmap frame)
        {
            if (!isWebSocketConnected || webSocket?.State != WebSocketState.Open)
            {
                return;
            }

            try
            {
                // Convert bitmap to base64 string
                using (var ms = new MemoryStream())
                {
                    frame.Save(ms, System.Drawing.Imaging.ImageFormat.Jpeg);
                    var imageBytes = ms.ToArray();
                    var base64String = Convert.ToBase64String(imageBytes);

                    var message = new { 
                        frame = base64String,
                        round = "round_1"  // SafeExamBrowser is Round 1
                    };
                    var jsonMessage = JsonSerializer.Serialize(message);
                    var messageBytes = Encoding.UTF8.GetBytes(jsonMessage);

                    await webSocket.SendAsync(new ArraySegment<byte>(messageBytes), WebSocketMessageType.Text, true, webSocketCancellationToken.Token);
                    Console.WriteLine("SafeExamBrowser: Frame sent successfully for round_1");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error sending frame to WebSocket: {ex.Message}");
            }
        }
        


        public ExamPage()
        {
            InitializeComponent();
            DataContext = this;
            LogDebug("ExamPage constructor called");
            
            // Force full screen mode immediately
            this.WindowState = WindowState.Maximized;
            this.WindowStyle = WindowStyle.None;
            this.ResizeMode = ResizeMode.NoResize;
            this.Topmost = true;
            this.ShowInTaskbar = false;
            
            try
            {
                _aptitudeService = new AptitudeService();
                _technicalService = new TechnicalService();
                _codingService = new CodingService();
            }
            catch (Exception ex)
            {
                LogDebug($"Failed to initialize services: {ex.Message}");
                MessageBox.Show($"Failed to initialize connection to question server: {ex.Message}\n\nPlease check your internet connection and try again.",
                    "Connection Error", MessageBoxButton.OK, MessageBoxImage.Error);
                Application.Current.Shutdown();
                return;
            }
            UpdateServiceCredentialsFromAuth();
            LogDebug("ExamPage: Updated service credentials from auth");
            this.Loaded += ExamPage_Loaded;
            this.PreviewKeyDown += ExamPage_PreviewKeyDown;
            this.StateChanged += Window_StateChanged;
            this.Closing += ExamPage_Closing; // Add window closing event
            
            // Ensure the window starts with full opacity
            this.Opacity = 1.0;
        }

        private void Window_StateChanged(object sender, EventArgs e)
        {
            // Prevent window from being minimized or showing controls
            if (this.WindowState != WindowState.Maximized)
            {
                this.WindowState = WindowState.Maximized;
            }
            
            // Ensure window style remains None
            if (this.WindowStyle != WindowStyle.None)
            {
                this.WindowStyle = WindowStyle.None;
            }
        }

        private void ExamPage_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            // If not intentionally exiting, force exit
            if (!_isExiting)
            {
                Console.WriteLine("DEBUG: ExamPage_Closing - Window closing without exit flag, forcing exit");
                StopAllBackgroundProcesses();
                Environment.Exit(0);
            }
        }

        private void CheckEmergencyExit()
        {
            try
            {
                // Check if exit button is accessible and working
                if (sectionExitButton != null && sectionExitButton.IsEnabled && sectionExitButton.Visibility == Visibility.Visible)
                {
                    // Button appears to be working, no action needed
                    return;
                }
                
                // If button is not working, show emergency exit option
                Console.WriteLine("DEBUG: CheckEmergencyExit - Exit button may not be working, showing emergency exit");
                
                var result = MessageBox.Show(
                    "The exit button may not be responding. Would you like to force exit the exam?",
                    "Emergency Exit",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                
                if (result == MessageBoxResult.Yes)
                {
                    Console.WriteLine("DEBUG: CheckEmergencyExit - User chose emergency exit");
                    _isExiting = true;
                    StopAllBackgroundProcesses();
                    Environment.Exit(0);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"DEBUG: CheckEmergencyExit - Error: {ex.Message}");
            }
        }

        private async void ExamPage_Loaded(object sender, RoutedEventArgs e)
        {
            InitializeCamera();
            InitializeExam();
            ForceRefreshSubmitButton(); // Ensure submit button is in correct state
            
            // Test backend connectivity
            TestBackendConnectivity();

            // Initialize WebSocket connection
            await InitializeWebSocketConnection();
            
            // Ensure Exit Exam button is always accessible
            EnsureExitExamButtonAccessible();
            
            // Set up periodic timer to ensure Exit Exam button accessibility
            var buttonCheckTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(5) // Check every 5 seconds
            };
            buttonCheckTimer.Tick += (s, args) => EnsureExitExamButtonAccessible();
            buttonCheckTimer.Start();
            
            // Set up emergency exit timer - if button doesn't work, provide alternative
            var emergencyExitTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(30) // Check every 30 seconds
            };
            emergencyExitTimer.Tick += (s, args) => CheckEmergencyExit();
            emergencyExitTimer.Start();
        }

        private async void TestBackendConnectivity()
        {
            try
            {
                Console.WriteLine("🔍 Testing backend connectivity on ExamPage load...");
                if (_aptitudeService != null)
                {
                    var isConnected = await _aptitudeService.TestBackendConnectionAsync();
                    Console.WriteLine($"   Backend connectivity test result: {isConnected}");
                }
                else
                {
                    Console.WriteLine("❌ AptitudeService is null - cannot test connectivity");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ Backend connectivity test error: {ex.Message}");
            }
        }

        private async void TestSaveAnswerManually()
        {
            try
            {
                // Get the correct question list based on current section
                List<McqQuestion> currentQuestions = null;
                if (currentSection == 1) currentQuestions = aptitudeQuestions;
                else if (currentSection == 2) currentQuestions = technicalQuestions;
                else if (currentSection == 3) 
                {
                    // For coding section, we need to handle it differently since it uses CodingQuestion type
                    // Just save the current answer and navigate
                    await SaveCurrentAnswer();
                    
                    // Navigate to next coding question if not the last one
                    if (currentQuestionIndex < codingQuestions.Count - 1)
                    {
                        Console.WriteLine($"TestSaveAnswerManually: Navigating to next coding question (from {currentQuestionIndex + 1} to {currentQuestionIndex + 2})");
                        currentQuestionIndex++;
                        await DisplayCurrentQuestionAsync();
                        
                        // MessageBox.Show($"Successfully saved answer for question {currentQuestionIndex} and moved to question {currentQuestionIndex + 1}", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    else
                    {
                        // This is the last coding question - don't navigate, just save
                        MessageBox.Show($"Successfully saved answer for the last coding question ({currentQuestionIndex + 1}). Use 'Submit Section' to complete this section.", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    return;
                }
                
                if (currentQuestions == null || currentQuestions.Count == 0)
                {
                    MessageBox.Show("No questions loaded for current section.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                
                if (currentQuestionIndex >= currentQuestions.Count)
                {
                    MessageBox.Show($"Question index {currentQuestionIndex} is out of range. Total questions: {currentQuestions.Count}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                
                var currentQuestion = currentQuestions[currentQuestionIndex];
                Console.WriteLine($"TestSaveAnswerManually: Testing save for question {currentQuestionIndex + 1}");
                Console.WriteLine($"   Question ID: {currentQuestion.BackendQuestionId}");
                Console.WriteLine($"   Question Text: {currentQuestion.Text}");
                Console.WriteLine($"   Current Section: {currentSection}");

                // Get the actual user selection from the answer arrays
                int userAnswer = -1;
                string selectedOption = "No Answer";
                
                if (currentSection == 1 && currentQuestionIndex < aptitudeUserAnswers.Count)
                {
                    userAnswer = aptitudeUserAnswers[currentQuestionIndex];
                }
                else if (currentSection == 2 && currentQuestionIndex < technicalUserAnswers.Count)
                {
                    userAnswer = technicalUserAnswers[currentQuestionIndex];
                }
                else
                {
                    MessageBox.Show("No answer selected for this question. Please select an option first.", "No Answer", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // Convert answer index to option letter (0=A, 1=B, 2=C, 3=D)
                switch (userAnswer)
                {
                    case 0: selectedOption = "A"; break;
                    case 1: selectedOption = "B"; break;
                    case 2: selectedOption = "C"; break;
                    case 3: selectedOption = "D"; break;
                    default: selectedOption = "No Answer"; break;
                }

                Console.WriteLine($"TestSaveAnswerManually: User selected option {selectedOption} (index: {userAnswer})");

                // Save the actual user selection
                bool success = false;
                if (currentSection == 1)
                {
                    success = await _aptitudeService.SaveAnswerAsync(currentQuestion.BackendQuestionId, selectedOption);
                }
                else if (currentSection == 2)
                {
                    success = await _technicalService.SaveAnswerAsync(currentQuestion.BackendQuestionId, selectedOption);
                }
                
                if (success)
                {
                    Console.WriteLine($"TestSaveAnswerManually: Successfully saved answer '{selectedOption}' for question {currentQuestionIndex + 1} in section {currentSection}");
                    
                    // Update sidebar status for current question before navigating
                    Console.WriteLine($"🔵 TestSaveAnswerManually: Updating sidebar status for current question {currentQuestionIndex + 1}");
                    bool isAnswered = false;
                    if (currentSection == 1 && currentQuestionIndex < aptitudeUserAnswers.Count)
                    {
                        isAnswered = aptitudeUserAnswers[currentQuestionIndex] != -1;
                        Console.WriteLine($"   Aptitude question {currentQuestionIndex + 1}: answer value = {aptitudeUserAnswers[currentQuestionIndex]}, isAnswered = {isAnswered}");
                    }
                    else if (currentSection == 2 && currentQuestionIndex < technicalUserAnswers.Count)
                    {
                        isAnswered = technicalUserAnswers[currentQuestionIndex] != -1;
                        Console.WriteLine($"   Technical question {currentQuestionIndex + 1}: answer value = {technicalUserAnswers[currentQuestionIndex]}, isAnswered = {isAnswered}");
                    }
                    
                    QuestionStatus status = isAnswered ? QuestionStatus.Answered : QuestionStatus.NotAnswered;
                    // Use section-relative question number (1-based)
                    int sectionQuestionNumber = currentQuestionIndex + 1;
                    Console.WriteLine($"   Final status for question {sectionQuestionNumber}: {status}");
                    
                    // Get the current flag state to preserve it
                    bool preserveFlagState = false;
                    if (Sections != null && Sections.Count >= currentSection)
                    {
                        var section = Sections[currentSection - 1];
                        if (section.Questions != null && currentQuestionIndex < section.Questions.Count)
                        {
                            preserveFlagState = section.Questions[currentQuestionIndex].IsMarkedForReview;
                            Console.WriteLine($"   Preserving flag state: {preserveFlagState}");
                        }
                    }
                    
                    UpdateSidebarQuestionStatus(sectionQuestionNumber, status, preserveFlagState);
                    Console.WriteLine($"🔵 TestSaveAnswerManually: Updated question {sectionQuestionNumber} status to {status}, flag preserved: {preserveFlagState}");
                    
                    // Navigate to next question after successful save
                    if (currentQuestionIndex < currentQuestions.Count - 1)
                    {
                        Console.WriteLine($"TestSaveAnswerManually: Navigating to next question (from {currentQuestionIndex + 1} to {currentQuestionIndex + 2})");
                        currentQuestionIndex++;
                        await DisplayCurrentQuestionAsync();
                        
                        // MessageBox.Show($"Successfully saved answer '{selectedOption}' for question {currentQuestionIndex} and moved to question {currentQuestionIndex + 1}", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    else
                    {
                        // This is the last question in the section - don't navigate, just save
                        // MessageBox.Show($"Successfully saved answer '{selectedOption}' for the last question ({currentQuestionIndex + 1}) in section {currentSection}. Use 'Submit Section' to complete this section.", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
                else
                {
                    MessageBox.Show($"Failed to save answer for question {currentQuestionIndex + 1} in section {currentSection}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in TestSaveAnswerManually: {ex.Message}");
                MessageBox.Show($"Error: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void TestSaveButton_Click(object sender, RoutedEventArgs e)
        {
            Console.WriteLine("🔘 TestSaveButton_Click: Save and Next / Submit Section button clicked!");
            
            // Check if this is the last question of the current section
            bool isLastQuestion = false;
            
            if (currentSection == 1 && currentQuestionIndex == aptitudeQuestions?.Count - 1)
            {
                isLastQuestion = true;
            }
            else if (currentSection == 2 && currentQuestionIndex == technicalQuestions?.Count - 1)
            {
                isLastQuestion = true;
            }
            else if (currentSection == 3 && currentQuestionIndex == codingQuestions?.Count - 1)
            {
                isLastQuestion = true;
            }
            
            if (isLastQuestion)
            {
                Console.WriteLine("🔘 TestSaveButton_Click: Last question - calling SubmitButton_Click logic");
                
                // For coding section, handle it like other sections (call verification and show break page)
                if (currentSection == 3)
                {
                    Console.WriteLine("🔘 TestSaveButton_Click: CODING SECTION - Calling verification and showing break page");
                    
                    // Show break page immediately (like Aptitude and Technical sections)
                    // The break page will handle the verification internally
                    var breakPage = new BreakTimePage("coding", null); // Pass null to let break page handle verification
                    breakPage.ShowDialog();
                    
                    // If passed, the exam is complete
                    if (breakPage.DialogResult == true)
                    {
                        // User qualified - exam is complete
                        if (examTimer != null && examTimer.IsEnabled) examTimer.Stop();
                        StopCamera();
                        Environment.Exit(0);
                    }
                    else
                    {
                        // User did not qualify, exit
                        if (examTimer != null && examTimer.IsEnabled) examTimer.Stop();
                        StopCamera();
                        Environment.Exit(0);
                    }
                }
                else
                {
                    // Call the submit logic for Aptitude and Technical sections
                    SubmitButton_Click(sender, e);
                }
            }
            else
            {
                Console.WriteLine("🔘 TestSaveButton_Click: Not last question - calling TestSaveAnswerManually");
                // Call the save and next logic
                TestSaveAnswerManually();
            }
        }



        private void InitializeCamera()
        {
            try
            {
                if (isCameraInitialized) return;

                videoDevices = new FilterInfoCollection(FilterCategory.VideoInputDevice);
                if (videoDevices.Count > 0)
                {
                    videoSource = new VideoCaptureDevice(videoDevices[0].MonikerString);
                    videoSource.NewFrame += VideoSource_NewFrame;
                    videoSource.Start();
                    isCameraInitialized = true;
                    Console.WriteLine("Camera started successfully");
                }
                else
                {
                    MessageBox.Show("No camera devices found.", "Camera Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error initializing camera: {ex.Message}", "Camera Error", MessageBoxButton.OK, MessageBoxImage.Error);
                Console.WriteLine($"Camera initialization error: {ex}");
            }
        }

        private async void VideoSource_NewFrame(object sender, AForge.Video.NewFrameEventArgs eventArgs)
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1))
            {
                return; // Skip camera processing on unsupported platforms
            }

            try
            {
                if (latestFrame != null)
                {
                    latestFrame.Dispose();
                }

                latestFrame = (Bitmap)eventArgs.Frame.Clone();
                
                // Send frame to WebSocket for proctoring analysis (every 5 seconds)
                if (isWebSocketConnected && latestFrame != null)
                {
                    var now = DateTime.Now;
                    if (now - lastFrameSentTime >= frameSendInterval)
                    {
                        lastFrameSentTime = now;
                        _ = Task.Run(async () => await SendFrameToWebSocket(latestFrame));
                    }
                }

                Dispatcher.Invoke(() =>
                {
                    try
                    {
#if NET6_0_OR_GREATER
                        if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1))
                        {
                            Console.WriteLine("Camera preview is only supported on Windows 6.1 and later.");
                            return;
                        }
#endif
                        IntPtr hBitmap = latestFrame.GetHbitmap();
                        var bmpSource = Imaging.CreateBitmapSourceFromHBitmap(
                            hBitmap,
                            IntPtr.Zero,
                            Int32Rect.Empty,
                            BitmapSizeOptions.FromEmptyOptions());
                        cameraPreview.Source = bmpSource;
                        DeleteObject(hBitmap);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Error updating camera preview: {ex}");
                    }
                });
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in NewFrame event: {ex}");
            }
        }

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        // Public method to signal readiness for application shutdown without showing closing popup
        public void PrepareForApplicationShutdown()
        {
            lock (_submitLock)
            {
                _isSubmitting = true;
                Console.WriteLine("PrepareForApplicationShutdown: _isSubmitting set to true");
            }
        }

        // Centralized method to handle application shutdown
        private void ShutdownApplication()
        {
            try
            {
                Console.WriteLine("DEBUG: ShutdownApplication - START");
                Console.WriteLine($"DEBUG: ShutdownApplication - _isExiting = {_isExiting}");
                Console.WriteLine($"DEBUG: ShutdownApplication - _isSubmitting = {_isSubmitting}");
                
                // Stop the exam timer
                if (examTimer != null && examTimer.IsEnabled)
                {
                    examTimer.Stop();
                    Console.WriteLine("DEBUG: ShutdownApplication - Exam timer stopped");
                }

                // Stop the camera
                StopCamera();
                Console.WriteLine("DEBUG: ShutdownApplication - Camera stopped");

                // Set submitting flag to prevent any interference
                lock (_submitLock)
                {
                    _isSubmitting = true;
                }

                // Force immediate shutdown without any delays
                Console.WriteLine("DEBUG: ShutdownApplication - Immediate shutdown");
                        
                // Set shutdown mode to prevent window closing events from blocking
                Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                        
                // Set MainWindow to null to prevent it from showing
                Application.Current.MainWindow = null;
                
                // Close all existing windows first
                foreach (Window window in Application.Current.Windows)
                        {
                            try
                            {
                        Console.WriteLine($"DEBUG: ShutdownApplication - Closing window: {window.GetType().Name}");
                        window.Close();
                            }
                            catch (Exception ex)
                            {
                        Console.WriteLine($"DEBUG: Error closing window {window.GetType().Name}: {ex.Message}");
                    }
                }
                
                // Force application shutdown immediately
                Console.WriteLine("DEBUG: ShutdownApplication - Calling Application.Current.Shutdown()");
                Application.Current.Shutdown();
                
                // If Application.Current.Shutdown() doesn't work, force exit
                Console.WriteLine("DEBUG: ShutdownApplication - Calling Environment.Exit(0)");
                        Environment.Exit(0);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"DEBUG: ShutdownApplication - Error: {ex.Message}");
                Console.WriteLine($"DEBUG: ShutdownApplication - Stack trace: {ex.StackTrace}");
                // Final fallback - force exit
                Environment.Exit(0);
            }
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            Console.WriteLine($"OnClosing: _isSubmitting = {_isSubmitting}, _isBreakTransition = {_isBreakTransition}, _isExiting = {_isExiting}");
            
            // Allow closing during break transitions, submission, or intentional exit
            if (_isBreakTransition || _isSubmitting || _isExiting)
            {
                Console.WriteLine("OnClosing: Allowing close - break transition, submitting, or intentional exit");
                try
                {
                    StopCamera();
                    if (examTimer != null && examTimer.IsEnabled)
                    {
                        examTimer.Stop();
                    }
                    Console.WriteLine("OnClosing: Cleanup completed successfully");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error during cleanup: {ex}");
                }
                return;
            }
            
            // Prevent closing during exam unless submitting, break transition, or intentional exit
            Console.WriteLine("OnClosing: Cancelling close - exam in progress");
            e.Cancel = true;
            MessageBox.Show("You cannot close the window during the exam.", 
                          "Warning", 
                          MessageBoxButton.OK, 
                          MessageBoxImage.Warning);
        }

        private void StopCamera()
        {
            try
            {
                if (videoSource != null && videoSource.IsRunning)
                {
                    videoSource.SignalToStop();
                    videoSource.WaitForStop();
                    videoSource = null;
                }
                if (latestFrame != null && OperatingSystem.IsWindowsVersionAtLeast(6, 1))
                {
                    latestFrame.Dispose();
                    latestFrame = null;
                }
                isCameraInitialized = false;

                // Dispose HTTP clients
                _aptitudeService?.Dispose();
                _technicalService?.Dispose();

                // Close WebSocket connection
                CloseWebSocketConnection();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error stopping camera: {ex}");
            }
        }

        private void InitializeExam()
        {
            // Initialize timer for first section (Aptitude)
            remainingTime = TimeSpan.FromMinutes(30);
            examTimer = new DispatcherTimer();
            examTimer.Interval = TimeSpan.FromSeconds(1);
            examTimer.Tick += ExamTimer_Tick;
            examTimer.Start();

            // Initialize questions asynchronously
            _ = LoadQuestionsAsync();
            
            // Initialize sidebar immediately for aptitude section
            Console.WriteLine("DEBUG: InitializeExam - Initializing sidebar for aptitude section");
            currentSection = 1; // Ensure we start with aptitude section
            UpdateSidebarVisibility();
            
            // Also ensure sidebar is properly set up after UI is ready
            Dispatcher.BeginInvoke(new Action(() =>
            {
                Console.WriteLine("DEBUG: InitializeExam - Calling UpdateSidebarVisibility after UI is ready");
                UpdateSidebarVisibility();
            }), DispatcherPriority.Loaded);
        }

        private async Task LoadQuestionsAsync()
        {
            Console.WriteLine("LoadQuestionsAsync: Starting...");
            
            // First, check user's exam status to determine which section they should be in
            UserExamStatus examStatus = null;
            try
            {
                if (_authService != null)
                {
                    examStatus = await _authService.GetUserExamStatusAsync();
                    Console.WriteLine($"LoadQuestionsAsync: User exam status - Started: {examStatus.exam_started}, Current Section: {examStatus.current_section}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"LoadQuestionsAsync: Error getting exam status: {ex.Message}");
                // Continue with default behavior if status check fails
            }
            
            // Create sections
            var sections = new List<SectionViewModel>
            {
                new SectionViewModel 
                { 
                    SectionName = "Aptitude Questions",
                    SectionIndex = 1,
                    Questions = Enumerable.Range(1, 25).Select(i => new QuestionViewModel 
                    { 
                        Number = i,
                        Status = QuestionStatus.NotVisited,
                        SectionIndex = 1
                    }).ToList()
                },
                new SectionViewModel 
                { 
                    SectionName = "Technical Questions",
                    SectionIndex = 2,
                    Questions = Enumerable.Range(1, 25).Select(i => new QuestionViewModel 
                    { 
                        Number = i,
                        Status = QuestionStatus.NotVisited,
                        SectionIndex = 2
                    }).ToList()
                },
                new SectionViewModel 
                { 
                    SectionName = "Coding Questions",
                    SectionIndex = 3,
                    Questions = Enumerable.Range(1, 2).Select(i => new QuestionViewModel 
                    { 
                        Number = i,
                        Status = QuestionStatus.NotVisited,
                        SectionIndex = 3
                    }).ToList()
                }
            };

            // Don't set ItemsSource here - let UpdateSidebarVisibility handle it
            // This prevents the initial data binding from overriding our section-specific visibility
            Console.WriteLine("DEBUG: LoadQuestions - Skipping initial ItemsSource binding");

            // Initialize separate question lists
            aptitudeQuestions = new List<McqQuestion>();
            technicalQuestions = new List<McqQuestion>();
            codingQuestions = new List<CodingQuestion>();
            aptitudeUserAnswers = new List<int>();
            technicalUserAnswers = new List<int>();
            codingUserAnswers = new List<int>();
            
            Console.WriteLine("LoadQuestionsAsync: Separate question lists initialized");
            
            // Clear any cached questions to ensure fresh data
            if (_aptitudeService != null)
            {
                _aptitudeService.ClearCache();
            }
            if (_technicalService != null)
            {
                _technicalService.ClearCache();
            }
            if (_codingService != null)
            {
                _codingService.ClearCache();
            }
            
            // Determine which section to start with based on exam status
            int startingSection = 1; // Default to aptitude
            if (examStatus != null)
            {
                startingSection = examStatus.current_section;
                currentSection = startingSection;
                Console.WriteLine($"LoadQuestionsAsync: Setting starting section to {startingSection} based on exam status");
            }
            await Dispatcher.Invoke(async () =>
{
    switch (currentSection)
    {
        case 1:
            sectionHeaderText.Text = "Aptitude Section";
            break;
        case 2:
            sectionHeaderText.Text = "Technical Section";
            break;
        case 3:
            sectionHeaderText.Text = "Coding Section";
            break;
        default:
            sectionHeaderText.Text = "Aptitude Section";
            break;
    }
});

            // Fetch questions based on starting section
            if (startingSection == 1)
            {
                // User should start with aptitude section
                Console.WriteLine("LoadQuestionsAsync: Fetching aptitude questions...");
                await LoadAptitudeQuestionsFromBackend();
                
                // Show first question after questions are loaded
                await Dispatcher.Invoke(async () =>
                {
                    await DisplayCurrentQuestionAsync();
                });
            }
            else if (startingSection == 2)
            {
                // User should start with technical section (aptitude already passed)
                Console.WriteLine("LoadQuestionsAsync: User passed aptitude, fetching technical questions...");
                await LoadTechnicalQuestionsFromBackend();
                
                // Set current section to technical
                currentSection = 2;
                currentQuestionIndex = 0;
                
                // Show first technical question
                await Dispatcher.Invoke(async () =>
                {
                    await DisplayCurrentQuestionAsync();
                });
            }
            else if (startingSection == 3)
            {
                // User should start with coding section (aptitude and technical already passed)
                Console.WriteLine("LoadQuestionsAsync: User passed aptitude and technical, fetching coding questions...");
                await LoadCodingQuestionsFromBackend();
                
                // Set current section to coding
                currentSection = 3;
                currentQuestionIndex = 0;
                
                // Show first coding question
                await Dispatcher.Invoke(async () =>
                {
                    await DisplayCurrentQuestionAsync();
                });
            }

            // Initialize Sections for the sidebar
            Sections = new ObservableCollection<SectionSummary>
            {
                new SectionSummary
                {
                    SectionName = "Aptitude",
                    Questions = new ObservableCollection<QuestionSummary>()
                },
                new SectionSummary
                {
                    SectionName = "Technical",
                    Questions = new ObservableCollection<QuestionSummary>()
                },
                new SectionSummary
                {
                    SectionName = "Coding",
                    Questions = new ObservableCollection<QuestionSummary>()
                }
            };

            // Update sidebar with loaded questions
            Console.WriteLine("LoadQuestionsAsync: Updating sidebar with loaded questions");
            UpdateSidebarVisibility();
            
            // Force refresh the sidebar to show actual question counts
            Dispatcher.BeginInvoke(new Action(() =>
            {
                Console.WriteLine("LoadQuestionsAsync: Force refreshing sidebar after questions loaded");
                UpdateSidebarVisibility();
            }), DispatcherPriority.Loaded);
        }

        private void LogDebug(string message)
        {
            string logLine = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}";
            Console.WriteLine(logLine);
            try
            {
                File.AppendAllText("log.txt", logLine + "\n");
            }
            catch { /* Ignore file write errors */ }
        }

        private async Task LoadAptitudeQuestionsFromBackend()
        {
            LogDebug($"LoadAptitudeQuestionsFromBackend: _authService is null: {_authService == null}");
            if (_authService != null)
            {
                var userId = _authService.GetCurrentUserId();
                var token = _authService.GetCurrentToken();
                LogDebug($"LoadAptitudeQuestionsFromBackend: Retrieved credentials - UserId: {userId}, Token: {(token != null ? "Present" : "NULL")}");
            }
            else
            {
                LogDebug("LoadAptitudeQuestionsFromBackend: _authService is NULL");
            }
            try
            {
                Console.WriteLine("LoadAptitudeQuestionsFromBackend: Starting...");
                
                if (_aptitudeService == null)
                {
                    Console.WriteLine("LoadAptitudeQuestionsFromBackend: Creating new AptitudeService");
                    _aptitudeService = new AptitudeService();
                }

                // Use the static AuthenticationService instance
                if (_authService == null)
                {
                    Console.WriteLine("LoadAptitudeQuestionsFromBackend: ERROR - _authService is null!");
                    Console.WriteLine("LoadAptitudeQuestionsFromBackend: This means SetAuthenticationService was not called properly");
                    throw new InvalidOperationException("AuthenticationService not initialized. Please login first. _authService is null.");
                }

                var userId = _authService.GetCurrentUserId();
                var token = _authService.GetCurrentToken();
                
                Console.WriteLine($"LoadAptitudeQuestionsFromBackend: Retrieved credentials - UserId: {userId}, Token: {(token != null ? "Present" : "NULL")}");
                
                if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(token))
                {
                    Console.WriteLine($"LoadAptitudeQuestionsFromBackend: ERROR - Missing credentials - UserId: '{userId}', Token: {(token != null ? "Present" : "NULL")}");
                    throw new InvalidOperationException("User not authenticated. Please login first. Missing userId or token.");
                }

                _aptitudeService.SetUserCredentials(userId, token);
                Console.WriteLine($"LoadAptitudeQuestionsFromBackend: Set credentials for user {userId}");

                // Get questions from backend with retry mechanism
                Console.WriteLine("LoadAptitudeQuestionsFromBackend: Calling GetAptitudeQuestionsAsync...");
                var backendQuestions = await _aptitudeService.GetAptitudeQuestionsAsync();
                
                if (backendQuestions == null || !backendQuestions.Any())
                {
                    Console.WriteLine("LoadAptitudeQuestionsFromBackend: ERROR - No questions received from backend");
                    throw new Exception("No questions received from backend");
                }

                Console.WriteLine($"LoadAptitudeQuestionsFromBackend: Received {backendQuestions.Count} questions from backend");

                // Convert backend questions to MCQ format
                Console.WriteLine($"LoadAptitudeQuestionsFromBackend: Converting {backendQuestions.Count} aptitude questions");
                
                aptitudeQuestions.Clear();
                aptitudeUserAnswers.Clear();
                
                foreach (var bq in backendQuestions)
                {
                    var mcq = new McqQuestion
                    {
                        Text = bq.Question,
                        QuestionImg = bq.QuestionImg,
                        Options = new List<string>(),
                        OptionImages = new List<string>(),
                        MainTopic = "", // Backend doesn't send this for security
                        SubTopic = "", // Backend doesn't send this for security
                        BackendQuestionId = bq.Id
                    };

                    // Add options in order A, B, C, D
                    foreach (var optionKey in new[] { "A", "B", "C", "D" })
                    {
                        if (bq.Options.TryGetValue(optionKey, out var optionData))
                        {
                            mcq.Options.Add(optionData.Text);
                            mcq.OptionImages.Add(optionData.ImgUrl);
                        }
                        else
                        {
                            // Add empty option if missing
                            mcq.Options.Add("");
                            mcq.OptionImages.Add(null);
                        }
                    }

                    // Set correct answer index (0-based) - backend doesn't send correct answer for security
                    mcq.CorrectAnswer = 0; // Default to first option since we don't have correct answer

                    aptitudeQuestions.Add(mcq);
                }
                
                aptitudeUserAnswers = Enumerable.Repeat(-1, aptitudeQuestions.Count).ToList();
                
                Console.WriteLine($"LoadAptitudeQuestionsFromBackend: Successfully added {aptitudeQuestions.Count} aptitude questions");

                // Restore saved answers from backend
                await RestoreSavedAptitudeAnswers();

                // Update UI
                currentQuestionIndex = 0;
                currentSection = 1; // Set to Aptitude section
                UpdateQuestionNumberText();
                await DisplayCurrentQuestionAsync();

                // Sections will be initialized in LoadQuestionsAsync after all questions are loaded
            }
            catch (Exception ex)
            {
                Console.WriteLine($"LoadAptitudeQuestionsFromBackend: Error loading aptitude questions: {ex.Message}");
                Console.WriteLine($"LoadAptitudeQuestionsFromBackend: Stack trace: {ex.StackTrace}");
                Console.WriteLine($"LoadAptitudeQuestionsFromBackend: _authService is null: {_authService == null}");
                
                MessageBox.Show(
                    $"Failed to load aptitude questions: {ex.Message}\n\nPlease check your internet connection and try again.",
                    "Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error
                );
                
                // Don't retry recursively - this causes duplicate requests
                // Instead, just log the error and continue
                Console.WriteLine($"LoadAptitudeQuestionsFromBackend: Skipping retry to avoid duplicate requests");
            }
        }

        private async Task RestoreSavedAptitudeAnswers()
        {
            try
            {
                Console.WriteLine("RestoreSavedAptitudeAnswers: Starting to restore saved answers...");
                
                if (_aptitudeService == null)
                {
                    Console.WriteLine("RestoreSavedAptitudeAnswers: ERROR - _aptitudeService is null!");
                    return;
                }

                var userAnswers = await _aptitudeService.GetUserAnswersAsync();
                
                if (userAnswers?.Questions == null || !userAnswers.Questions.Any())
                {
                    Console.WriteLine("RestoreSavedAptitudeAnswers: No saved answers found");
                    return;
                }

                Console.WriteLine($"RestoreSavedAptitudeAnswers: Found {userAnswers.Questions.Count} saved answers");

                // Create a dictionary for quick lookup
                var savedAnswers = userAnswers.Questions.ToDictionary(q => q.QuestionId, q => q.SelectedOption);
                
                int restoredCount = 0;
                for (int i = 0; i < aptitudeQuestions.Count; i++)
                {
                    var question = aptitudeQuestions[i];
                    if (savedAnswers.TryGetValue(question.BackendQuestionId, out var selectedOption))
                    {
                        // Convert option letter (A, B, C, D) to index (0, 1, 2, 3)
                        int answerIndex = selectedOption switch
                        {
                            "A" => 0,
                            "B" => 1,
                            "C" => 2,
                            "D" => 3,
                            _ => -1
                        };

                        if (answerIndex >= 0 && answerIndex < question.Options.Count)
                        {
                            aptitudeUserAnswers[i] = answerIndex;
                            restoredCount++;
                            Console.WriteLine($"RestoreSavedAptitudeAnswers: Restored answer for question {i + 1} - {selectedOption}");
                        }
                    }
                }

                Console.WriteLine($"RestoreSavedAptitudeAnswers: Successfully restored {restoredCount} answers out of {aptitudeQuestions.Count} questions");
                
                // Update sidebar to reflect restored answers
                UpdateSidebarForRestoredAnswers(1, aptitudeUserAnswers);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"RestoreSavedAptitudeAnswers: Error restoring saved answers: {ex.Message}");
                // Don't throw - this is not critical for exam functionality
            }
        }

        private async Task LoadTechnicalQuestionsFromBackend()
        {
            LogDebug($"LoadTechnicalQuestionsFromBackend: _authService is null: {_authService == null}");
            if (_authService != null)
            {
                var userId = _authService.GetCurrentUserId();
                var token = _authService.GetCurrentToken();
                LogDebug($"LoadTechnicalQuestionsFromBackend: Retrieved credentials - UserId: {userId}, Token: {(token != null ? "Present" : "NULL")}");
            }
            else
            {
                LogDebug("LoadTechnicalQuestionsFromBackend: _authService is NULL");
            }
            try
            {
                if (_technicalService == null)
                {
                    Console.WriteLine("LoadTechnicalQuestionsFromBackend: Creating new TechnicalService");
                    _technicalService = new TechnicalService();
                }

                // Use the static AuthenticationService instance
                if (_authService == null)
                {
                    Console.WriteLine("LoadTechnicalQuestionsFromBackend: ERROR - _authService is null!");
                    Console.WriteLine("LoadTechnicalQuestionsFromBackend: This means SetAuthenticationService was not called properly");
                    throw new InvalidOperationException("AuthenticationService not initialized. Please login first. _authService is null.");
                }

                var userId = _authService.GetCurrentUserId();
                var token = _authService.GetCurrentToken();
                
                Console.WriteLine($"LoadTechnicalQuestionsFromBackend: Retrieved credentials - UserId: {userId}, Token: {(token != null ? "Present" : "NULL")}");
                
                if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(token))
                {
                    Console.WriteLine($"LoadTechnicalQuestionsFromBackend: ERROR - Missing credentials - UserId: '{userId}', Token: {(token != null ? "Present" : "NULL")}");
                    throw new InvalidOperationException("User not authenticated. Please login first. Missing userId or token.");
                }

                _technicalService.SetUserCredentials(userId, token);
                Console.WriteLine($"LoadTechnicalQuestionsFromBackend: Set credentials for user {userId}");

                Console.WriteLine($"LoadTechnicalQuestionsFromBackend: Starting to fetch technical questions...");
                Console.WriteLine($"LoadTechnicalQuestionsFromBackend: Current aptitude questions count: {aptitudeQuestions.Count}");

                // Get questions from backend with retry mechanism
                var backendQuestions = await _technicalService.GetTechnicalQuestionsAsync();
                
                if (backendQuestions == null || !backendQuestions.Any())
                {
                    throw new Exception("No technical questions received from backend");
                }

                Console.WriteLine($"LoadTechnicalQuestionsFromBackend: Received {backendQuestions.Count} questions from backend");

                // Convert backend questions to MCQ format and add to technical questions list
                technicalQuestions.Clear();
                technicalUserAnswers.Clear();
                
                int addedCount = 0;
                foreach (var bq in backendQuestions)
                {
                    var mcq = new McqQuestion
                    {
                        Text = bq.Question,
                        QuestionImg = bq.QuestionImg,
                        Options = new List<string>(),
                        OptionImages = new List<string>(),
                        MainTopic = bq.MainTopic ?? "",
                        SubTopic = "", // Technical questions don't have subtopics
                        BackendQuestionId = bq.Id
                    };

                    // Add options in order A, B, C, D
                    foreach (var optionKey in new[] { "A", "B", "C", "D" })
                    {
                        if (bq.Options.TryGetValue(optionKey, out var optionData))
                        {
                            mcq.Options.Add(optionData.Text);
                            mcq.OptionImages.Add(optionData.ImgUrl);
                        }
                        else
                        {
                            // Add empty option if missing
                            mcq.Options.Add("");
                            mcq.OptionImages.Add(null);
                        }
                    }

                    // Set correct answer index (0-based), default to 0 if missing
                    if (!string.IsNullOrEmpty(bq.CorrectAnswer) && bq.CorrectAnswer.Length == 1)
                        mcq.CorrectAnswer = bq.CorrectAnswer[0] - 'A';
                    else
                        mcq.CorrectAnswer = 0;

                    technicalQuestions.Add(mcq);
                    addedCount++;
                }

                technicalUserAnswers = Enumerable.Repeat(-1, technicalQuestions.Count).ToList();

                Console.WriteLine($"LoadTechnicalQuestionsFromBackend: Successfully added {addedCount} technical questions");
                Console.WriteLine($"LoadTechnicalQuestionsFromBackend: Total technical questions: {technicalQuestions.Count}");
                
                // Log main topics distribution
                var topicGroups = backendQuestions.GroupBy(q => q.MainTopic).Select(g => new { Topic = g.Key, Count = g.Count() });
                Console.WriteLine($"LoadTechnicalQuestionsFromBackend: Topic distribution: {string.Join(", ", topicGroups.Select(t => $"{t.Topic}: {t.Count}"))}");

                // Restore saved answers from backend
                await RestoreSavedTechnicalAnswers();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"LoadTechnicalQuestionsFromBackend: Error loading technical questions: {ex.Message}");
                Console.WriteLine($"LoadTechnicalQuestionsFromBackend: Stack trace: {ex.StackTrace}");
                
                MessageBox.Show(
                    "Failed to load technical questions from backend. Using fallback questions.",
                    "Warning",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning
                );
                
                // Continue with hardcoded questions as fallback
            }
        }

        private async Task RestoreSavedTechnicalAnswers()
        {
            try
            {
                Console.WriteLine("RestoreSavedTechnicalAnswers: Starting to restore saved answers...");
                
                if (_technicalService == null)
                {
                    Console.WriteLine("RestoreSavedTechnicalAnswers: ERROR - _technicalService is null!");
                    return;
                }

                var userAnswers = await _technicalService.GetUserAnswersAsync();
                
                if (userAnswers?.Questions == null || !userAnswers.Questions.Any())
                {
                    Console.WriteLine("RestoreSavedTechnicalAnswers: No saved answers found");
                    return;
                }

                Console.WriteLine($"RestoreSavedTechnicalAnswers: Found {userAnswers.Questions.Count} saved answers");

                // Create a dictionary for quick lookup
                var savedAnswers = userAnswers.Questions.ToDictionary(q => q.QuestionId, q => q.SelectedOption);
                
                int restoredCount = 0;
                for (int i = 0; i < technicalQuestions.Count; i++)
                {
                    var question = technicalQuestions[i];
                    if (savedAnswers.TryGetValue(question.BackendQuestionId, out var selectedOption))
                    {
                        // Convert option letter (A, B, C, D) to index (0, 1, 2, 3)
                        int answerIndex = selectedOption switch
                        {
                            "A" => 0,
                            "B" => 1,
                            "C" => 2,
                            "D" => 3,
                            _ => -1
                        };

                        if (answerIndex >= 0 && answerIndex < question.Options.Count)
                        {
                            technicalUserAnswers[i] = answerIndex;
                            restoredCount++;
                            Console.WriteLine($"RestoreSavedTechnicalAnswers: Restored answer for question {i + 1} - {selectedOption}");
                        }
                    }
                }

                Console.WriteLine($"RestoreSavedTechnicalAnswers: Successfully restored {restoredCount} answers out of {technicalQuestions.Count} questions");
                
                // Update sidebar to reflect restored answers
                UpdateSidebarForRestoredAnswers(2, technicalUserAnswers);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"RestoreSavedTechnicalAnswers: Error restoring saved answers: {ex.Message}");
                // Don't throw - this is not critical for exam functionality
            }
        }

        private async Task LoadCodingQuestionsFromBackend()
        {
            try
            {
                if (_codingService == null)
                {
                    _codingService = new CodingService();
                }

                // Get authentication credentials
                if (_authService == null)
                {
                    throw new InvalidOperationException("Authentication service not initialized. Please login first.");
                }

                var userId = _authService.GetCurrentUserId();
                var token = _authService.GetCurrentToken();

                Console.WriteLine($"LoadCodingQuestionsFromBackend: Retrieved credentials - UserId: {userId}, Token: {(token != null ? "Present" : "NULL")}");

                if (string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(token))
                {
                    Console.WriteLine($"LoadCodingQuestionsFromBackend: ERROR - Missing credentials - UserId: '{userId}', Token: {(token != null ? "Present" : "NULL")}");
                    throw new InvalidOperationException("User not authenticated. Please login first. Missing userId or token.");
                }

                _codingService.SetUserCredentials(userId, token);
                Console.WriteLine($"LoadCodingQuestionsFromBackend: Set credentials for user {userId}");

                Console.WriteLine($"LoadCodingQuestionsFromBackend: Starting to fetch coding questions...");
                Console.WriteLine($"LoadCodingQuestionsFromBackend: Current aptitude questions: {aptitudeQuestions.Count}, technical questions: {technicalQuestions.Count}");

                // Get questions from backend with retry mechanism
                var backendQuestions = await _codingService.GetCodingQuestionsAsync();
                
                Console.WriteLine($"LoadCodingQuestionsFromBackend: Raw backend response - {backendQuestions?.Count ?? 0} questions");
                if (backendQuestions != null)
                {
                    foreach (var bq in backendQuestions)
                    {
                        Console.WriteLine($"  Backend question: {bq.Title} (ID: {bq.Id})");
                        Console.WriteLine($"    Description: {bq.Description?.Substring(0, Math.Min(100, bq.Description?.Length ?? 0))}...");
                        Console.WriteLine($"    Level: {bq.Level}");
                        Console.WriteLine($"    Input Format: {bq.InputFormat?.Substring(0, Math.Min(50, bq.InputFormat?.Length ?? 0))}...");
                    }
                }
                
                if (backendQuestions == null || !backendQuestions.Any())
                {
                    throw new Exception("No coding questions received from backend");
                }

                Console.WriteLine($"LoadCodingQuestionsFromBackend: Received {backendQuestions.Count} questions from backend");

                // Convert backend questions to CodingQuestion format and add to coding questions list
                codingQuestions.Clear();
                codingUserAnswers.Clear();
                
                int addedCount = 0;
                foreach (var bq in backendQuestions)
                {
                    Console.WriteLine($"LoadCodingQuestionsFromBackend: Processing question: {bq.Title}");
                    Console.WriteLine($"LoadCodingQuestionsFromBackend: Backend ID: '{bq.Id}' (Length: {bq.Id?.Length ?? 0})");
                    Console.WriteLine($"LoadCodingQuestionsFromBackend: QuestionId: {bq.QuestionId}");
                    Console.WriteLine($"LoadCodingQuestionsFromBackend: Description: {bq.Description?.Substring(0, Math.Min(100, bq.Description?.Length ?? 0))}...");
                    
                    var codingQuestion = new CodingQuestion
                    {
                        BackendId = bq.Id, // This is the MongoDB _id from backend
                        QuestionId = bq.QuestionId,
                        Title = bq.Title,
                        ProblemDescription = bq.Description,
                        InputSpecification = bq.InputFormat,
                        OutputSpecification = bq.OutputFormat,
                        Level = bq.Level,
                        CoreConcept = bq.CoreConcept ?? "",
                        MainLogic = bq.MainLogic ?? "",
                        CreatedAt = bq.CreatedAt,
                        UpdatedAt = bq.UpdatedAt,
                        Examples = new List<CodingExample>(),
                        TestCases = new List<CodingTestCase>(),
                        InitialCode = GetInitialCodeForLanguage(bq.Level) // Generate initial code based on level
                    };

                    // Convert test cases (backend now only returns sample test cases for security)
                    Console.WriteLine($"LoadCodingQuestionsFromBackend: Converting {bq.TestCases?.Count ?? 0} test cases");
                    foreach (var tc in bq.TestCases)
                    {
                        // Since backend only returns sample test cases now, all are examples
                        codingQuestion.Examples.Add(new CodingExample
                        {
                            Input = tc.Input,
                            Output = tc.ExpectedOutput
                        });
                        
                        // Add to test cases (these are all sample test cases)
                        codingQuestion.TestCases.Add(new CodingTestCase
                        {
                            Id = tc.Id,
                            Input = tc.Input,
                            ExpectedOutput = tc.ExpectedOutput,
                            IsSample = true, // All test cases from backend are now sample cases
                            TestCaseNumber = tc.TestCaseNumber
                        });
                    }

                    codingQuestions.Add(codingQuestion);
                    addedCount++;
                    
                    Console.WriteLine($"LoadCodingQuestionsFromBackend: Added coding question {addedCount}: {codingQuestion.Title} (Backend ID: {codingQuestion.BackendId})");
                    Console.WriteLine($"LoadCodingQuestionsFromBackend: Description length: {codingQuestion.ProblemDescription?.Length ?? 0}");
                    Console.WriteLine($"LoadCodingQuestionsFromBackend: Input spec length: {codingQuestion.InputSpecification?.Length ?? 0}");
                    Console.WriteLine($"LoadCodingQuestionsFromBackend: Output spec length: {codingQuestion.OutputSpecification?.Length ?? 0}");
                    Console.WriteLine($"LoadCodingQuestionsFromBackend: Examples count: {codingQuestion.Examples?.Count ?? 0}");
                    Console.WriteLine($"LoadCodingQuestionsFromBackend: Test cases count: {codingQuestion.TestCases?.Count ?? 0}");
                    Console.WriteLine($"LoadCodingQuestionsFromBackend: Backend Description: '{bq.Description}'");
                    Console.WriteLine($"LoadCodingQuestionsFromBackend: Backend InputFormat: '{bq.InputFormat}'");
                    Console.WriteLine($"LoadCodingQuestionsFromBackend: Backend OutputFormat: '{bq.OutputFormat}'");
                }

                codingUserAnswers = Enumerable.Repeat(-1, codingQuestions.Count).ToList();

                Console.WriteLine($"LoadCodingQuestionsFromBackend: Successfully added {addedCount} coding questions");
                Console.WriteLine($"LoadCodingQuestionsFromBackend: Total coding questions: {codingQuestions.Count}");
                
                // Log level distribution
                var levelGroups = backendQuestions.GroupBy(q => q.Level).Select(g => new { Level = g.Key, Count = g.Count() });
                Console.WriteLine($"LoadCodingQuestionsFromBackend: Level distribution: {string.Join(", ", levelGroups.Select(l => $"{l.Level}: {l.Count}"))}");
                
                // Verify that coding questions were added correctly
                Console.WriteLine($"LoadCodingQuestionsFromBackend: Verification - Found {codingQuestions.Count} CodingQuestion objects in coding questions list");
                foreach (var cq in codingQuestions)
                {
                    Console.WriteLine($"  - {cq.Title} (Backend ID: {cq.BackendId})");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"LoadCodingQuestionsFromBackend: Error loading coding questions: {ex.Message}");
                Console.WriteLine($"LoadCodingQuestionsFromBackend: Stack trace: {ex.StackTrace}");
                
                MessageBox.Show(
                    "Failed to load coding questions from backend. Coding section will be unavailable.\n\nPlease ensure:\n1. Backend server is running\n2. You have passed the technical section\n3. Coding questions exist in the database",
                    "Backend Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error
                );
                
                Console.WriteLine($"LoadCodingQuestionsFromBackend: No fallback questions added - coding section unavailable");
            }
            
            // Ensure we have at least 2 coding questions from backend
            if (codingQuestions.Count < 2)
            {
                Console.WriteLine("LoadCodingQuestionsFromBackend: Not enough coding questions from backend. Coding section will be unavailable.");
            }
        }

        private string GetInitialCodeForLanguage(string level)
        {
            // Generate initial code based on level and common patterns
            switch (level.ToLower())
            {
                case "easy":
                    return "def solution():\n    # Write your code here\n    pass";
                case "medium":
                    return "def solution():\n    # Write your code here\n    pass";
                case "hard":
                    return "def solution():\n    # Write your code here\n    pass";
                default:
                    return "def solution():\n    # Write your code here\n    pass";
            }
        }

        // Fallback coding questions method removed - only backend questions are supported

        private void UpdateSectionsForDynamicQuestions()
        {
            Console.WriteLine("UpdateSectionsForDynamicQuestions: Updating sections based on loaded questions");
            
            // Clear existing questions in all sections
                    Sections[0].Questions.Clear();
                    Sections[1].Questions.Clear();
                    Sections[2].Questions.Clear();

            // Add aptitude questions to section 1
            for (int i = 0; i < aptitudeQuestions.Count; i++)
                    {
                        Sections[0].Questions.Add(new QuestionSummary { Number = i + 1, Status = QuestionStatus.NotVisited });
                    }

            // Add technical questions to section 2
            for (int i = 0; i < technicalQuestions.Count; i++)
                    {
                        Sections[1].Questions.Add(new QuestionSummary { Number = i + 1, Status = QuestionStatus.NotVisited });
                    }

            // Add coding questions to section 3
            for (int i = 0; i < codingQuestions.Count; i++)
                    {
                        Sections[2].Questions.Add(new QuestionSummary { Number = i + 1, Status = QuestionStatus.NotVisited });
                    }

            Console.WriteLine($"UpdateSectionsForDynamicQuestions: Updated sections - Aptitude: {aptitudeQuestions.Count}, Technical: {technicalQuestions.Count}, Coding: {codingQuestions.Count}");
        }

        private void UpdateTimerForSection(int section)
        {
            if (examTimer != null && examTimer.IsEnabled)
            {
                examTimer.Stop();
            }

            switch (section)
            {
                case 1: // Aptitude
                    remainingTime = TimeSpan.FromMinutes(30); // Changed to 30 minutes
                    break;
                case 2: // Technical MCQs
                    remainingTime = TimeSpan.FromMinutes(30); // Changed to 30 minutes
                    break;
                case 3: // Coding Questions
                    remainingTime = TimeSpan.FromHours(1); // 1 hour for coding section
                    break;
            }

            examTimer.Start();
            // Format time to always show hours, even if zero
            timerText.Text = string.Format("{0:D2}:{1:D2}:{2:D2}", 
                (int)remainingTime.TotalHours,
                remainingTime.Minutes,
                remainingTime.Seconds);
        }

        private async Task AutoSubmitSection()
        {
            try
            {
                Console.WriteLine($"DEBUG: AutoSubmitSection - Starting auto-submission for section {currentSection}");
                
                // Set submitting flag to prevent unwanted message boxes
                lock (_submitLock)
                {
                    _isSubmitting = true;
                }
                
                // Save current answer before auto-submitting
                await SaveCurrentAnswer();
                
                if (currentSection == 1) // Aptitude section
                {
                    Console.WriteLine($"DEBUG: AutoSubmitSection - ENTERING APTITUDE SECTION LOGIC");
                    
                    // Call aptitude verify endpoint and get real result
                    bool passed = false;
                    try
                    {
                        var verificationResult = await _aptitudeService.VerifyAnswersAsync();
                        passed = (verificationResult?.Status?.ToLower() == "pass");
                        Console.WriteLine($"Aptitude verify result: {verificationResult?.Status}");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Aptitude verify error: {ex.Message}");
                        // Continue with default status if verification fails
                        passed = false;
                    }
                    
                    // Show break page with real result
                    var breakPage = new BreakTimePage("aptitude", passed);
                    Console.WriteLine($"AutoSubmitSection: Creating break page with passed={passed}");
                    
                    // Hide the exam window and show break page as dialog
                    this.Hide();
                    var result = breakPage.ShowDialog();
                    Console.WriteLine($"AutoSubmitSection: Break page result = {result}");
                    
                    // Handle the result directly
                    if (result == true) // User qualified - proceed to next section
                            {
                                try
                                {
                                    _isBreakTransition = true; // Set flag to allow window operations
                                    
                                    // Update section and timer
                                    currentSection = 2;
                                    sectionHeaderText.Text = "Technical Section"; // Update header for technical section
                                    UpdateTimerForSection(currentSection);
                                    currentQuestionIndex = 0; // Reset to first question of technical section
                                    
                                    // Re-enable controls
                                    testSaveButton.IsEnabled = true;
                                    previousButton.IsEnabled = true;
                                    clearResponseButton.IsEnabled = true;
                                    markForReviewButton.IsEnabled = true;
                                     
                                    // Update sidebar visibility to show only current section
                                    UpdateSidebarVisibility();
                                    
                                    // Then update the question display
                                    await DisplayCurrentQuestionAsync();
                                    
                                    // Finally scroll to the technical section
                                    Console.WriteLine("DEBUG: Transitioning to Technical section from Aptitude");
                                    ScrollSidebarToCurrentSection();
                                    
                                    Console.WriteLine("Showing exam window");
                                    // Show the exam window and bring it to front
                                    this.Show();
                                    this.Activate();
                                    this.Focus();
                                    
                                    Console.WriteLine("Setting up reset timer");
                                    // Reset the flag after a short delay
                                    var resetTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2000) };
                                    resetTimer.Tick += (timerSender, timerArgs) =>
                                    {
                                        Console.WriteLine("Resetting _isBreakTransition to false");
                                        resetTimer.Stop();
                                        _isBreakTransition = false;
                                    };
                                    resetTimer.Start();
                                    
                                    Console.WriteLine("Break page transition completed successfully");
                                }
                                catch (Exception ex)
                                {
                                    Console.WriteLine($"Error during break page transition: {ex.Message}");
                                    Console.WriteLine($"Stack trace: {ex.StackTrace}");
                                    MessageBox.Show("There was an error transitioning to the next section. Please contact the administrator.",
                                        "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                                    _isBreakTransition = false; // Reset flag on error
                                }
                        }
                    else if (result == false) // User not qualified - end exam
                        {
                            Console.WriteLine("User not qualified - ending exam session");
                            // Don't force shutdown - let BreakTimePage handle it with exit button
                            // The user will see the exit button in the break page
                        }
                        else
                        {
                            Console.WriteLine("Break page did not complete normally");
                        // Default to shutdown if result is null
                        _isExiting = true;
                        ShutdownApplication();
                    }
                }
                else if (currentSection == 2) // Technical section
                {
                    Console.WriteLine($"DEBUG: AutoSubmitSection - ENTERING TECHNICAL SECTION LOGIC");
                    
                    // Call technical verify endpoint and get real result
                    bool passed = false;
                    try
                    {
                        var verificationResult = await _technicalService.VerifyAnswersAsync();
                        passed = (verificationResult?.Status?.ToLower() == "pass");
                        Console.WriteLine($"Technical verify result: {verificationResult?.Status}");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Technical verify error: {ex.Message}");
                        // Continue with default status if verification fails
                        passed = false;
                    }
                    
                    // Show break page with real result
                    var breakPage = new BreakTimePage("technical", passed);
                    
                    // Hide the exam window and show break page as dialog
                    this.Hide();
                    var result = breakPage.ShowDialog();
                    
                    // Handle the result directly
                    if (result == true) // User qualified - proceed to next section
                            {
                                try
                                {
                                    _isBreakTransition = true; // Set flag to allow window operations
                                    
                                    // Update section and timer
                                    currentSection = 3;
                                    sectionHeaderText.Text = "Coding Section"; // Update header for coding section
                                    UpdateTimerForSection(currentSection);
                                    currentQuestionIndex = 0; // Reset to first question of coding section
                                    
                                    // Re-enable controls
                                    testSaveButton.IsEnabled = true;
                                    previousButton.IsEnabled = true;
                                    clearResponseButton.IsEnabled = true;
                                    markForReviewButton.IsEnabled = true;
                                    
                                    // For coding section, we don't need to update sidebar visibility
                                    // as the sidebar will be hidden by DisplayCurrentQuestion()
                                    // Debug the coding questions status
                                    DebugCodingQuestions();
                                    
                                    // Just update the question display directly
                                    await DisplayCurrentQuestionAsync();
                                    
                                    // Finally scroll to the coding section
                                    Console.WriteLine("DEBUG: Transitioning to Coding section from Technical");
                                    ScrollSidebarToCurrentSection();
                                    
                                    // Show the exam window again with fade-in effect
                                    ShowExamWindowWithFadeIn();
                                }
                                catch (Exception ex)
                                {
                                    Console.WriteLine($"Error during break page transition: {ex.Message}");
                                    MessageBox.Show("There was an error transitioning to the next section. Please contact the administrator.",
                                        "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                                    _isBreakTransition = false; // Reset flag on error
                                }
                        }
                    else if (result == false) // User not qualified - end exam
                        {
                            Console.WriteLine("User not qualified - ending exam session");
                            // Don't force shutdown - let BreakTimePage handle it with exit button
                            // The user will see the exit button in the break page
                        }
                        else
                        {
                        Console.WriteLine("Break page did not complete normally");
                        // Default to shutdown if result is null
                        _isExiting = true;
                        ShutdownApplication();
                    }
                }
                else if (currentSection == 3) // Coding section
                {
                    Console.WriteLine($"DEBUG: AutoSubmitSection - ENTERING CODING SECTION LOGIC");
                    
                    // Verify coding answers and get actual result from backend
                    string codingStatus = "fail"; // Default to fail
                    try
                    {
                        Console.WriteLine($"DEBUG: AutoSubmitSection - Calling coding verification endpoint");
                        var verificationResult = await _codingService.VerifyAnswersAsync();
                        
                        if (verificationResult?.Round1?.CodingStatus != null)
                        {
                            codingStatus = verificationResult.Round1.CodingStatus;
                            Console.WriteLine($"DEBUG: AutoSubmitSection - Verification result: {codingStatus}");
                        }
                        else
                        {
                            Console.WriteLine($"DEBUG: AutoSubmitSection - No verification result, using default status");
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"DEBUG: AutoSubmitSection - Error during verification: {ex.Message}");
                        Console.WriteLine($"DEBUG: AutoSubmitSection - Stack trace: {ex.StackTrace}");
                        // Continue with default status if verification fails
                    }
                    
                    Console.WriteLine($"DEBUG: AutoSubmitSection - About to show break page with status: {codingStatus}");
                    // Show break page with actual result from backend
                    var breakPage = new BreakTimePage("coding", codingStatus == "pass");
                    Console.WriteLine($"DEBUG: AutoSubmitSection - Break page created, about to show dialog");
                    breakPage.Closed += (s, args) =>
                    {
                        Console.WriteLine($"DEBUG: AutoSubmitSection - Break page closed with result: {breakPage.DialogResult}");
                        
                        // If DialogResult is null, it means the application was exited from the break page
                        if (breakPage.DialogResult == null)
                        {
                            Console.WriteLine("Break page closed with null DialogResult - application was exited from break page");
                            return; // Application is already shutting down
                        }
                        else if (breakPage.DialogResult == true) // User passed - end exam
                        {
                            Dispatcher.BeginInvoke(new Action(() =>
                            {
                                // Show completion message
                                MessageBox.Show(
                                    "Congratulations! You have successfully completed all sections of the exam.",
                                    "Exam Complete",
                                    MessageBoxButton.OK,
                                    MessageBoxImage.Information);
                                
                                // Stop timer and camera
                                if (examTimer != null && examTimer.IsEnabled)
                                {
                                    examTimer.Stop();
                                }
                                StopCamera();
                                
                                // Force application shutdown
                                Application.Current.Shutdown();
                            }), DispatcherPriority.Normal);
                        }
                        else if (breakPage.DialogResult == false) // User failed - end exam
                        {
                            Console.WriteLine("User not qualified - ending exam session");
                            // Don't force shutdown - let BreakTimePage handle it with exit button
                            // The user will see the exit button in the break page
                        }
                    };
                    
                    Console.WriteLine($"DEBUG: AutoSubmitSection - Showing break page dialog");
                    breakPage.ShowDialog();
                    Console.WriteLine($"DEBUG: AutoSubmitSection - Break page dialog completed");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"DEBUG: AutoSubmitSection - Error: {ex.Message}");
                Console.WriteLine($"DEBUG: AutoSubmitSection - Stack trace: {ex.StackTrace}");
                
                // Show error message to user
                MessageBox.Show(
                    "An error occurred during auto-submission. Please contact the administrator.",
                    "Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                
                // Reset submitting flag
                lock (_submitLock)
                {
                    _isSubmitting = false;
                }
            }
        }

        private void ExamTimer_Tick(object sender, EventArgs e)
        {
            remainingTime = remainingTime.Subtract(TimeSpan.FromSeconds(1));
            // Format time to always show hours, even if zero
            timerText.Text = string.Format("{0:D2}:{1:D2}:{2:D2}", 
                (int)remainingTime.TotalHours,
                remainingTime.Minutes,
                remainingTime.Seconds);

            if (remainingTime.TotalSeconds <= 0)
            {
                examTimer.Stop();
                Console.WriteLine($"DEBUG: ExamTimer_Tick - Time expired for section {currentSection}, calling AutoSubmitSection");
                
                // Call the auto-submission method that handles all sections properly
                _ = AutoSubmitSection();
            }
        }

        private void ScrollSidebarToCurrentSection()
        {
            // Use Dispatcher to ensure UI is updated
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                     // Force layout update first
                    questionSidebar.UpdateLayout();

                    // With the new dynamic sidebar, we just need to ensure the section is visible
                    // The sectionExpander should already be expanded and showing the current section
                    if (sectionExpander != null && sectionExpander.Visibility == Visibility.Visible)
                    {
                        Console.WriteLine($"DEBUG: Attempting to scroll to current section {currentSection}");
                        sectionExpander.BringIntoView();
                        Console.WriteLine($"DEBUG: BringIntoView called for current section");
                    }
                    else
                    {
                        Console.WriteLine($"DEBUG: Section expander is not visible, skipping scroll");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"DEBUG: Error in ScrollSidebarToCurrentSection - {ex.Message}");
                }
            }), DispatcherPriority.Loaded);
        }

        // Helper method to find a child of a specific type
        private static T FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                
                var result = (child as T) ?? FindVisualChild<T>(child);
                if (result != null) return result;
            }
            return null;
        }

        private void ForceRefreshSubmitButton()
        {
            // Comprehensive button management for all sections
            bool shouldShowSubmit = false;
            bool shouldShowSectionExit = false;
            bool shouldEnableSubmit = true;
            bool shouldEnableSectionExit = true;
            
            // Determine current section based on question index
            if (currentQuestionIndex < 25) // Aptitude section (questions 0-24)
            {
                shouldShowSubmit = false;
                shouldShowSectionExit = true;
                Console.WriteLine($"DEBUG: ForceRefreshSubmitButton - Section exit button should be visible for Aptitude question {currentQuestionIndex}");
            }
            else if (currentQuestionIndex < 50) // Technical section (questions 25-49)
            {
                shouldShowSubmit = false;
                shouldShowSectionExit = true;
                Console.WriteLine($"DEBUG: ForceRefreshSubmitButton - Section exit button should be visible for Technical question {currentQuestionIndex}");
            }
            else if (currentQuestionIndex == 51) // Coding section - only show submit at the end
            {
                shouldShowSubmit = true;
                shouldShowSectionExit = false;
                Console.WriteLine($"DEBUG: ForceRefreshSubmitButton - Submit button should be visible for coding question {currentQuestionIndex}");
            }
            else // Coding section (question 50) - no special buttons
            {
                shouldShowSubmit = false;
                shouldShowSectionExit = false;
                Console.WriteLine($"DEBUG: ForceRefreshSubmitButton - No special buttons for coding question {currentQuestionIndex}");
            }
            
            // Apply the states
            submitButton.Visibility = shouldShowSubmit ? Visibility.Visible : Visibility.Collapsed;
            submitButton.IsEnabled = shouldEnableSubmit;
            
            sectionExitButton.Visibility = shouldShowSectionExit ? Visibility.Visible : Visibility.Collapsed;
            sectionExitButton.IsEnabled = shouldEnableSectionExit;
            
            Console.WriteLine($"DEBUG: ForceRefreshSubmitButton - Submit button visibility: {submitButton.Visibility}, enabled: {submitButton.IsEnabled}");
            Console.WriteLine($"DEBUG: ForceRefreshSubmitButton - Section exit button visibility: {sectionExitButton.Visibility}, enabled: {sectionExitButton.IsEnabled}");
        }

        private async Task DisplayCurrentQuestionAsync()
        {
            try
            {
                if (currentSection == 1 && aptitudeQuestions != null && aptitudeQuestions.Count > 0 && currentQuestionIndex < aptitudeQuestions.Count)
                {
                    // Display aptitude question
                    var question = aptitudeQuestions[currentQuestionIndex];
                    Console.WriteLine($"DisplayCurrentQuestionAsync: Displaying aptitude question {currentQuestionIndex + 1} of {aptitudeQuestions.Count}");
                    
                    // Show MCQ content, hide coding content
                    mcqQuestionContent.Visibility = Visibility.Visible;
                    codingSectionContainer.Visibility = Visibility.Collapsed;
                    
                    // Show sidebar for aptitude section
                    questionSidebar.Visibility = Visibility.Visible;
                    sidebarToggleButton.Visibility = Visibility.Visible;
                    
                    // Update question text
                    questionText.Text = question.Text;
                    
                    // Load question image if available
                    await LoadQuestionImageAsync(question.QuestionImg);
                    
                    // Update options
                    if (question.Options.Count >= 4)
                    {
                        optionAText.Text = question.Options[0];
                        optionBText.Text = question.Options[1];
                        optionCText.Text = question.Options[2];
                        optionDText.Text = question.Options[3];
                        
                        // Load option images if available
                        await LoadOptionImagesAsync(question.OptionImages);
                    }
                    
                    // Update question number
                    UpdateQuestionNumberText();
                    
                    // Set selected answer if user has answered
                    if (aptitudeUserAnswers[currentQuestionIndex] != -1)
                    {
                        var selectedIndex = aptitudeUserAnswers[currentQuestionIndex];
                        switch (selectedIndex)
                        {
                            case 0: optionA.IsChecked = true; break;
                            case 1: optionB.IsChecked = true; break;
                            case 2: optionC.IsChecked = true; break;
                            case 3: optionD.IsChecked = true; break;
                        }
                    }
                    else
                    {
                        // Clear all options
                        optionA.IsChecked = false;
                        optionB.IsChecked = false;
                        optionC.IsChecked = false;
                        optionD.IsChecked = false;
                    }
                }
                else if (currentSection == 2 && technicalQuestions != null && technicalQuestions.Count > 0 && currentQuestionIndex < technicalQuestions.Count)
                {
                    // Display technical question
                    var question = technicalQuestions[currentQuestionIndex];
                    Console.WriteLine($"DisplayCurrentQuestionAsync: Displaying technical question {currentQuestionIndex + 1} of {technicalQuestions.Count}");

                    // Show MCQ content, hide coding content
                    mcqQuestionContent.Visibility = Visibility.Visible;
                    codingSectionContainer.Visibility = Visibility.Collapsed;
                    
                    // Show sidebar for technical section
                    questionSidebar.Visibility = Visibility.Visible;
                    sidebarToggleButton.Visibility = Visibility.Visible;
                    
                    // Update question text
                    questionText.Text = question.Text;
                    
                    // Load question image if available
                    await LoadQuestionImageAsync(question.QuestionImg);

                    // Update options
                    if (question.Options.Count >= 4)
                    {
                        optionAText.Text = question.Options[0];
                        optionBText.Text = question.Options[1];
                        optionCText.Text = question.Options[2];
                        optionDText.Text = question.Options[3];
                        
                        // Load option images if available
                        await LoadOptionImagesAsync(question.OptionImages);
                    }

                    // Update question number
                    UpdateQuestionNumberText();
                    
                    // Set selected answer if user has answered
                    if (technicalUserAnswers[currentQuestionIndex] != -1)
                    {
                        var selectedIndex = technicalUserAnswers[currentQuestionIndex];
                        switch (selectedIndex)
                        {
                            case 0: optionA.IsChecked = true; break;
                            case 1: optionB.IsChecked = true; break;
                            case 2: optionC.IsChecked = true; break;
                            case 3: optionD.IsChecked = true; break;
                        }
                    }
                    else
                    {
                        // Clear all options
                        optionA.IsChecked = false;
                        optionB.IsChecked = false;
                        optionC.IsChecked = false;
                        optionD.IsChecked = false;
                    }
                }
                else if (currentSection == 3 && codingQuestions != null && codingQuestions.Count > 0 && currentQuestionIndex < codingQuestions.Count)
                {
                    // Display coding question
                    var question = codingQuestions[currentQuestionIndex];
                    Console.WriteLine($"DisplayCurrentQuestionAsync: Displaying coding question {currentQuestionIndex + 1} of {codingQuestions.Count}");
                    
                    // Hide MCQ content, show coding content
                    mcqQuestionContent.Visibility = Visibility.Collapsed;
                    codingSectionContainer.Visibility = Visibility.Visible;
                    
                    // Hide sidebar for coding section
                    questionSidebar.Visibility = Visibility.Collapsed;
                    sidebarToggleButton.Visibility = Visibility.Collapsed;
                    
                    // Update question number
                    UpdateQuestionNumberText();
                    
                    // Load the question into the CodingQuestionUserControl
                    // Preserve code only if this question has been visited before
                    bool preserveCode = visitedCodingQuestions.Contains(currentQuestionIndex);
                    await codingQuestionContent.LoadQuestion(question, preserveCode: preserveCode, 
                        questionIndex: currentQuestionIndex, totalQuestions: codingQuestions.Count);
                    
                    // Mark this question as visited
                    visitedCodingQuestions.Add(currentQuestionIndex);
                    
                    Console.WriteLine($"DisplayCurrentQuestionAsync: Coding question '{question.Title}' loaded successfully");
                }
                else
                {
                    Console.WriteLine($"DisplayCurrentQuestionAsync: No questions available for section {currentSection}, index {currentQuestionIndex}");
                }

                // Update current question highlighting only (don't change status immediately)
                UpdateCurrentQuestionHighlighting();
                
                // Update flag button state based on current question's marked status
                UpdateFlagButtonState();
                
                // Update the next button state
                UpdateNextButtonState();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"DisplayCurrentQuestionAsync: Error displaying question: {ex.Message}");
                Console.WriteLine($"Stack trace: {ex.StackTrace}");
            }
        }

        private async Task LoadQuestionImageAsync(string? imageUrl)
        {
            try
            {
                if (string.IsNullOrEmpty(imageUrl))
                {
                    // Hide question image if no URL
                    questionImage.Visibility = Visibility.Collapsed;
                    return;
                }

                // Show question image
                questionImage.Visibility = Visibility.Visible;
                
                // Load image from URL
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(imageUrl);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                
                questionImage.Source = bitmap;
                Console.WriteLine($"LoadQuestionImageAsync: Successfully loaded question image from {imageUrl}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"LoadQuestionImageAsync: Error loading question image from {imageUrl}: {ex.Message}");
                // Hide image on error
                questionImage.Visibility = Visibility.Collapsed;
            }
        }

        private async Task LoadOptionImagesAsync(List<string?> optionImageUrls)
        {
            try
            {
                if (optionImageUrls == null || optionImageUrls.Count < 4)
                {
                    // Hide all option images if no URLs
                    optionAImage.Visibility = Visibility.Collapsed;
                    optionBImage.Visibility = Visibility.Collapsed;
                    optionCImage.Visibility = Visibility.Collapsed;
                    optionDImage.Visibility = Visibility.Collapsed;
                    return;
                }

                // Load option A image
                await LoadOptionImageAsync(optionAImage, optionImageUrls[0], "A");
                
                // Load option B image
                await LoadOptionImageAsync(optionBImage, optionImageUrls[1], "B");
                
                // Load option C image
                await LoadOptionImageAsync(optionCImage, optionImageUrls[2], "C");
                
                // Load option D image
                await LoadOptionImageAsync(optionDImage, optionImageUrls[3], "D");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"LoadOptionImagesAsync: Error loading option images: {ex.Message}");
                // Hide all images on error
                optionAImage.Visibility = Visibility.Collapsed;
                optionBImage.Visibility = Visibility.Collapsed;
                optionCImage.Visibility = Visibility.Collapsed;
                optionDImage.Visibility = Visibility.Collapsed;
            }
        }

        private async Task LoadOptionImageAsync(WpfImage imageControl, string? imageUrl, string optionName)
        {
            try
            {
                if (string.IsNullOrEmpty(imageUrl))
                {
                    // Hide option image if no URL
                    imageControl.Visibility = Visibility.Collapsed;
                    return;
                }

                // Show option image
                imageControl.Visibility = Visibility.Visible;
                
                // Load image from URL
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(imageUrl);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                
                imageControl.Source = bitmap;
                Console.WriteLine($"LoadOptionImageAsync: Successfully loaded option {optionName} image from {imageUrl}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"LoadOptionImageAsync: Error loading option {optionName} image from {imageUrl}: {ex.Message}");
                // Hide image on error
                imageControl.Visibility = Visibility.Collapsed;
            }
        }

        private async Task SaveCurrentAnswer()
        {
            Console.WriteLine($"🔍 SaveCurrentAnswer: Method called");
            Console.WriteLine($"   Current Section: {currentSection}");
            Console.WriteLine($"   Current Question Index: {currentQuestionIndex}");
            
            try
            {
                if (currentSection == 1 && currentQuestionIndex < aptitudeQuestions.Count)
                {
                    var currentQuestion = aptitudeQuestions[currentQuestionIndex];
                    var userAnswerValue = aptitudeUserAnswers[currentQuestionIndex];
                    var selectedOption = userAnswerValue != -1 ? ((char)('A' + userAnswerValue)).ToString() : null;
                    
                    Console.WriteLine($"   Aptitude question: {currentQuestion.Text?.Substring(0, Math.Min(50, currentQuestion.Text?.Length ?? 0))}...");
                    Console.WriteLine($"   BackendQuestionId: {currentQuestion.BackendQuestionId}");
                    Console.WriteLine($"   User answer value: {userAnswerValue}");
                    Console.WriteLine($"   Selected option: {selectedOption}");
                    
                    if (!string.IsNullOrEmpty(currentQuestion.BackendQuestionId) && selectedOption != null)
                    {
                        Console.WriteLine($"🚀 SaveCurrentAnswer: Calling AptitudeService.SaveAnswerAsync");
                        var success = await _aptitudeService.SaveAnswerAsync(currentQuestion.BackendQuestionId, selectedOption);
                        if (success)
                        {
                            Console.WriteLine($"✅ SaveCurrentAnswer: Answer saved successfully for aptitude question {currentQuestion.BackendQuestionId}: {selectedOption}");
                        }
                        else
                        {
                            Console.WriteLine($"❌ SaveCurrentAnswer: Failed to save answer for aptitude question {currentQuestion.BackendQuestionId}");
                        }
                    }
                    else
                    {
                        Console.WriteLine($"⚠️ SaveCurrentAnswer: Skipping save - no backend ID or selected option for aptitude question");
                    }
                }
                else if (currentSection == 2 && currentQuestionIndex < technicalQuestions.Count)
                {
                    var currentQuestion = technicalQuestions[currentQuestionIndex];
                    var userAnswerValue = technicalUserAnswers[currentQuestionIndex];
                    var selectedOption = userAnswerValue != -1 ? ((char)('A' + userAnswerValue)).ToString() : null;
                    
                    Console.WriteLine($"   Technical question: {currentQuestion.Text?.Substring(0, Math.Min(50, currentQuestion.Text?.Length ?? 0))}...");
                    Console.WriteLine($"   BackendQuestionId: {currentQuestion.BackendQuestionId}");
                    Console.WriteLine($"   User answer value: {userAnswerValue}");
                    Console.WriteLine($"   Selected option: {selectedOption}");
                    
                    if (!string.IsNullOrEmpty(currentQuestion.BackendQuestionId) && selectedOption != null)
                    {
                        Console.WriteLine($"🚀 SaveCurrentAnswer: Calling TechnicalService.SaveAnswerAsync");
                        var success = await _technicalService.SaveAnswerAsync(currentQuestion.BackendQuestionId, selectedOption);
                        if (success)
                        {
                            Console.WriteLine($"✅ SaveCurrentAnswer: Answer saved successfully for technical question {currentQuestion.BackendQuestionId}: {selectedOption}");
                        }
                        else
                        {
                            Console.WriteLine($"❌ SaveCurrentAnswer: Failed to save answer for technical question {currentQuestion.BackendQuestionId}");
                        }
                    }
                    else
                    {
                        Console.WriteLine($"⚠️ SaveCurrentAnswer: Skipping save - no backend ID or selected option for technical question");
                    }
                }
                else if (currentSection == 3 && currentQuestionIndex < codingQuestions.Count)
                {
                    // Save coding answer logic (same pattern as aptitude/technical)
                    var currentQuestion = codingQuestions[currentQuestionIndex];
                    Console.WriteLine($"   Coding question: {currentQuestion.Title}");
                    Console.WriteLine($"   BackendId: {currentQuestion.BackendId}");
                    
                    // Get the current code from the coding control
                    var currentCode = "";
                    if (OperatingSystem.IsWindowsVersionAtLeast(7))
                    {
                        currentCode = codingQuestionContent?.GetCurrentCode() ?? "";
                    }
                    var currentLanguage = "python"; // Default language
                    
                    Console.WriteLine($"   Current code length: {currentCode.Length} characters");
                    Console.WriteLine($"   Language: {currentLanguage}");
                    
                    // Autosave functionality disabled for coding section
                    // Code will only be saved when user explicitly compiles/runs or submits
                    Console.WriteLine($"⚠️ SaveCurrentAnswer: Skipping autosave for coding question - autosave disabled");
                }
                else
                {
                    Console.WriteLine($"❌ SaveCurrentAnswer: Invalid section or question index - Section: {currentSection}, Index: {currentQuestionIndex}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ SaveCurrentAnswer: Error saving answer: {ex.Message}");
                Console.WriteLine($"   Stack trace: {ex.StackTrace}");
            }
        }

        private void MarkForReviewButton_Click(object sender, RoutedEventArgs e)
        {
            // Use section-relative question number (1-based)
            int sectionQuestionNumber = currentQuestionIndex + 1;
            bool isMarked = markForReviewButton.IsChecked == true;
            
            Console.WriteLine($"🔵 MarkForReviewButton_Click: Toggling flag for question {sectionQuestionNumber}, isMarked = {isMarked}");
            
            // Determine the appropriate status based on whether the question is answered
            bool isAnswered = false;
            if (currentSection == 1 && currentQuestionIndex < aptitudeUserAnswers.Count)
            {
                isAnswered = aptitudeUserAnswers[currentQuestionIndex] != -1;
            }
            else if (currentSection == 2 && currentQuestionIndex < technicalUserAnswers.Count)
            {
                isAnswered = technicalUserAnswers[currentQuestionIndex] != -1;
            }
            else if (currentSection == 3 && currentQuestionIndex < codingUserAnswers.Count)
            {
                isAnswered = codingUserAnswers[currentQuestionIndex] != -1;
            }
            
            // Keep the original status (Answered/NotAnswered) and only toggle the flag
            QuestionStatus status = isAnswered ? QuestionStatus.Answered : QuestionStatus.NotAnswered;
            
            // Update the sidebar question status with the flag toggle
            UpdateSidebarQuestionStatus(sectionQuestionNumber, status, isMarked);
            Console.WriteLine($"🔵 MarkForReviewButton_Click: Updated question {sectionQuestionNumber} status to {status}, isMarked = {isMarked}");
            
            // Force UI refresh to ensure immediate visual update
            Dispatcher.BeginInvoke(new Action(() =>
            {
                // Force refresh the sidebar display
                if (sectionPanel.ItemsSource is ObservableCollection<SectionSummary> currentSections && 
                    currentSections.Count > 0 && currentSection <= currentSections.Count)
                {
                    var section = Sections[currentSection - 1];
                    currentSections[0].Questions = new ObservableCollection<QuestionSummary>(section.Questions);
                }
            }), System.Windows.Threading.DispatcherPriority.Render);
        }

        private async void PreviousButton_Click(object sender, RoutedEventArgs e)
        {
            if (currentQuestionIndex > 0)
            {
                await SaveCurrentAnswer(); // Save answer regardless of question type
                Console.WriteLine($"DEBUG: PreviousButton_Click - currentQuestionIndex = {currentQuestionIndex}, currentSection = {currentSection}");

                // Update sidebar status for current question based on whether it was answered
                Console.WriteLine($"🔵 PreviousButton_Click: Updating sidebar status for current question {currentQuestionIndex + 1}");
                bool isAnswered = false;
                QuestionStatus status;
                
                if (currentSection == 1 && currentQuestionIndex < aptitudeUserAnswers.Count)
                {
                    isAnswered = aptitudeUserAnswers[currentQuestionIndex] != -1;
                    status = isAnswered ? QuestionStatus.Answered : QuestionStatus.NotAnswered;
                }
                else if (currentSection == 2 && currentQuestionIndex < technicalUserAnswers.Count)
                {
                    isAnswered = technicalUserAnswers[currentQuestionIndex] != -1;
                    status = isAnswered ? QuestionStatus.Answered : QuestionStatus.NotAnswered;
                }
                else if (currentSection == 3)
                {
                    // For coding questions, mark as visited when navigated to
                    status = QuestionStatus.NotAnswered; // Will be updated to Answered when submitted
                }
                else
                {
                    status = QuestionStatus.NotAnswered;
                }
                
                // Use section-relative question number (1-based)
                int sectionQuestionNumber = currentQuestionIndex + 1;
                
                // Get the current flag state to preserve it
                bool preserveFlagState = false;
                if (Sections != null && Sections.Count >= currentSection)
                {
                    var section = Sections[currentSection - 1];
                    if (section.Questions != null && currentQuestionIndex < section.Questions.Count)
                    {
                        preserveFlagState = section.Questions[currentQuestionIndex].IsMarkedForReview;
                        Console.WriteLine($"   Preserving flag state: {preserveFlagState}");
                    }
                }
                
                UpdateSidebarQuestionStatus(sectionQuestionNumber, status, preserveFlagState);
                Console.WriteLine($"🔵 PreviousButton_Click: Updated question {sectionQuestionNumber} status to {status}, flag preserved: {preserveFlagState}");

                // Prevent navigation back to aptitude section if in technical section
                if (currentSection == 2 && currentQuestionIndex <= 0)
                {
                    MessageBox.Show(
                        "You cannot go back to the Aptitude section once you have entered the Technical section.",
                        "Navigation Restricted",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                // Prevent navigation back to technical section if in coding section
                if (currentSection == 3 && currentQuestionIndex <= 0)
                {
                    MessageBox.Show(
                        "You cannot go back to the Technical section once you have entered the Coding section.",
                        "Navigation Restricted",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                currentQuestionIndex--;
                await DisplayCurrentQuestionAsync();
                UpdateNextButtonState();
            }
            else
            {
                // At first question of current section
                if (currentSection == 1)
                {
                    MessageBox.Show(
                        "You are at the first question of the Aptitude section.",
                        "Navigation Restricted",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
                else if (currentSection == 2)
                {
                    MessageBox.Show(
                        "You are at the first question of the Technical section.",
                        "Navigation Restricted",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
                else if (currentSection == 3)
                {
                    MessageBox.Show(
                        "You are at the first question of the Coding section.",
                        "Navigation Restricted",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
            }
        }

        private async void HandleCodingNavigation()
        {
            Console.WriteLine($"DEBUG: HandleCodingNavigation - currentQuestionIndex = {currentQuestionIndex}");
            
            // When in coding section, just display the current question
            await DisplayCurrentQuestionAsync();
            
            // Only show completion message at the end of second coding question
            if (currentQuestionIndex == 51) // Second coding question
            {
                // Disable all controls before showing break page
                testSaveButton.IsEnabled = false;
                previousButton.IsEnabled = false;
                clearResponseButton.IsEnabled = false;
                markForReviewButton.IsEnabled = false;

                // Verify coding answers before proceeding
                string codingStatus = "pass";
                try
                {
                    Console.WriteLine("Coding section completed. Verifying answers...");
                    var verificationResult = await _codingService.VerifyAnswersAsync();
                                            Console.WriteLine($"Coding verification result: CodingStatus={verificationResult.Round1.CodingStatus}");
                    
                    // Check if all test cases for both questions are passed
                    // The backend should return "pass" if all test cases are cleared, "fail" otherwise
                    codingStatus = verificationResult.Round1.CodingStatus; // "pass" or "fail"
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error verifying coding answers: {ex.Message}");
                    MessageBox.Show(
                        "There was an error verifying your coding answers. Please try again.",
                        "Verification Error",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error
                    );
                    // Re-enable controls
                    testSaveButton.IsEnabled = true;
                    previousButton.IsEnabled = true;
                    clearResponseButton.IsEnabled = true;
                    markForReviewButton.IsEnabled = true;
                    return;
                }

                // Show break page with coding result
                var breakPage = new BreakTimePage("coding", codingStatus == "pass");
                breakPage.Closed += (s, args) =>
                {
                    if (breakPage.DialogResult == true) // User qualified - proceed to next round or complete exam
                    {
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            try
                            {
                                // Show congratulations message
                                MessageBox.Show(
                                    "Congratulations! You have successfully completed the first round and qualified for the next round.",
                                    "Round 1 Complete",
                                    MessageBoxButton.OK,
                                    MessageBoxImage.Information);
                                
                                // Signal that we're ready for application shutdown
                                this.PrepareForApplicationShutdown();
                                
                                // Use timer-based shutdown for consistency
                                var shutdownTimer = new DispatcherTimer();
                                shutdownTimer.Interval = TimeSpan.FromMilliseconds(100);
                                shutdownTimer.Tick += (timerSender, timerArgs) =>
                                {
                                    shutdownTimer.Stop();
                                    try
                                    {
                                        // Stop timer and camera
                                        if (examTimer != null && examTimer.IsEnabled)
                                        {
                                            examTimer.Stop();
                                        }
                                        StopCamera();
                                        
                                        // Force application shutdown
                                        Application.Current.Shutdown();
                                        
                                        // If that doesn't work, force exit
                                        Environment.Exit(0);
                                    }
                                    catch (Exception ex)
                                    {
                                        Console.WriteLine($"DEBUG: Timer-based shutdown failed: {ex.Message}");
                                        Environment.Exit(0);
                                    }
                                };
                                shutdownTimer.Start();
                            }
                            catch (Exception ex)
                            {
                                Console.WriteLine($"Error during exam completion: {ex.Message}");
                                Environment.Exit(0);
                            }
                        }), DispatcherPriority.Normal);
                    }
                    else if (breakPage.DialogResult == false) // User not qualified - end exam
                    {
                        Console.WriteLine("User not qualified - ending exam session");
                        // Don't force shutdown - let BreakTimePage handle it with exit button
                        // The user will see the exit button in the break page
                    }
                    else
                    {
                        Console.WriteLine("Break page did not complete normally");
                    }
                };

                Console.WriteLine("Hiding exam window and showing break page");
                // Hide the exam window
                this.Hide();
                
                // Show break page
                breakPage.Show();
                breakPage.Activate();
                breakPage.Focus();
            }
        }

        private async void NextButton_Click(object sender, RoutedEventArgs e)
        {
            Console.WriteLine("🎯 NextButton_Click: METHOD CALLED - Button was clicked!");
            
            try
            {
                Console.WriteLine($"🔵 NextButton_Click: START - currentQuestionIndex = {currentQuestionIndex}, currentSection = {currentSection}");
                
                // Get the correct question count based on current section
                int totalQuestions = 0;
                if (currentSection == 1) totalQuestions = aptitudeQuestions?.Count ?? 0;
                else if (currentSection == 2) totalQuestions = technicalQuestions?.Count ?? 0;
                else if (currentSection == 3) totalQuestions = codingQuestions?.Count ?? 0;
                
                Console.WriteLine($"   Total questions in current section: {totalQuestions}");
                Console.WriteLine($"   AptitudeService null: {_aptitudeService == null}");

                // Save current answer before moving to next question
                Console.WriteLine($"🔵 NextButton_Click: Calling SaveCurrentAnswer()");
                await SaveCurrentAnswer();
                Console.WriteLine($"🔵 NextButton_Click: SaveCurrentAnswer() completed");

                // Update sidebar status for current question based on whether it was answered
                Console.WriteLine($"🔵 NextButton_Click: Updating sidebar status for current question {currentQuestionIndex + 1}");
                Console.WriteLine($"   Current question index: {currentQuestionIndex}, Section: {currentSection}");
                
                bool isAnswered = false;
                QuestionStatus status;
                
                if (currentSection == 1 && currentQuestionIndex < aptitudeUserAnswers.Count)
                {
                    isAnswered = aptitudeUserAnswers[currentQuestionIndex] != -1;
                    status = isAnswered ? QuestionStatus.Answered : QuestionStatus.NotAnswered;
                    Console.WriteLine($"   Aptitude question {currentQuestionIndex + 1}: answer value = {aptitudeUserAnswers[currentQuestionIndex]}, isAnswered = {isAnswered}");
                }
                else if (currentSection == 2 && currentQuestionIndex < technicalUserAnswers.Count)
                {
                    isAnswered = technicalUserAnswers[currentQuestionIndex] != -1;
                    status = isAnswered ? QuestionStatus.Answered : QuestionStatus.NotAnswered;
                    Console.WriteLine($"   Technical question {currentQuestionIndex + 1}: answer value = {technicalUserAnswers[currentQuestionIndex]}, isAnswered = {isAnswered}");
                }
                else if (currentSection == 3)
                {
                    // For coding questions, mark as visited when navigated to
                    status = QuestionStatus.NotAnswered; // Will be updated to Answered when submitted
                    Console.WriteLine($"   Coding question {currentQuestionIndex + 1}: marking as visited");
                }
                else
                {
                    status = QuestionStatus.NotAnswered;
                    Console.WriteLine($"   ❌ Error: Invalid section {currentSection} or question index {currentQuestionIndex} out of range");
                }
                
                // Use section-relative question number (1-based)
                int sectionQuestionNumber = currentQuestionIndex + 1;
                Console.WriteLine($"   Final status for question {sectionQuestionNumber}: {status}");
                
                // Get the current flag state to preserve it
                bool preserveFlagState = false;
                if (Sections != null && Sections.Count >= currentSection)
                {
                    var section = Sections[currentSection - 1];
                    if (section.Questions != null && currentQuestionIndex < section.Questions.Count)
                    {
                        preserveFlagState = section.Questions[currentQuestionIndex].IsMarkedForReview;
                        Console.WriteLine($"   Preserving flag state: {preserveFlagState}");
                    }
                }
                
                UpdateSidebarQuestionStatus(sectionQuestionNumber, status, preserveFlagState);
                Console.WriteLine($"🔵 NextButton_Click: Updated question {sectionQuestionNumber} status to {status}, flag preserved: {preserveFlagState}");

                // Handle navigation based on current section
                if (currentSection == 1) // Aptitude section
                {
                    Console.WriteLine($"🔵 NextButton_Click: In Aptitude section (currentQuestionIndex = {currentQuestionIndex})");
                    if (currentQuestionIndex < aptitudeQuestions.Count - 1) // Not at last aptitude question
                    {
                        Console.WriteLine($"🔵 NextButton_Click: Moving to next aptitude question");
                        currentQuestionIndex++;
                        await DisplayCurrentQuestionAsync();
                    }
                    else // At last aptitude question - show break page
                    {
                        Console.WriteLine($"🔵 NextButton_Click: At last aptitude question, showing break page");
                        // Disable all controls before showing break page
                        testSaveButton.IsEnabled = false;
                        previousButton.IsEnabled = false;
                        clearResponseButton.IsEnabled = false;
                        markForReviewButton.IsEnabled = false;

                        // Verify aptitude answers before proceeding
                        string aptitudeStatus = "pass";
                        try
                        {
                            Console.WriteLine("Aptitude section completed. Verifying answers...");
                            var verificationResult = await _aptitudeService.VerifyAnswersAsync();
                            Console.WriteLine($"Aptitude verification result: Status={verificationResult.Status}, Round1={verificationResult.Round1Status}");
                            aptitudeStatus = verificationResult.Status; // "pass" or "fail"
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"Error verifying aptitude answers: {ex.Message}");
                            MessageBox.Show(
                                "There was an error verifying your aptitude answers. Please try again.",
                                "Verification Error",
                                MessageBoxButton.OK,
                                MessageBoxImage.Error
                            );
                            // Re-enable controls
                            testSaveButton.IsEnabled = true;
                            previousButton.IsEnabled = true;
                            clearResponseButton.IsEnabled = true;
                            markForReviewButton.IsEnabled = true;
                            return;
                        }

                        // Always show break page, pass result as parameter
                        var breakPage = new BreakTimePage("aptitude", aptitudeStatus == "pass");
                        breakPage.Closed += (s, args) =>
                        {
                            if (breakPage.DialogResult == true) // User qualified - proceed to next section
                            {
                                Dispatcher.BeginInvoke(new Func<Task>(async () =>
                                {
                                    try
                                    {
                                        _isBreakTransition = true; // Set flag to allow window operations
                                        // Update section and timer
                                        currentSection = 2;
                                        currentQuestionIndex = 0; // Start from first technical question
                                        sectionHeaderText.Text = "Technical Section"; // Update header for technical section
                                        UpdateTimerForSection(currentSection);
                                        submitButton.IsEnabled = true;
                                        UpdateSidebarVisibility();
                                        await DisplayCurrentQuestionAsync();
                                        ScrollSidebarToCurrentSection();
                                    }
                                    catch (Exception ex)
                                    {
                                        Console.WriteLine($"Error during break page transition: {ex.Message}");
                                        Console.WriteLine($"Stack trace: {ex.StackTrace}");
                                        MessageBox.Show("There was an error transitioning to the next section. Please contact the administrator.",
                                            "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                                        _isBreakTransition = false; // Reset flag on error
                                    }
                                }), DispatcherPriority.Normal);
                            }
                            else if (breakPage.DialogResult == false) // User not qualified - end exam
                            {
                                Console.WriteLine("User not qualified - ending exam session");
                                // Force immediate shutdown without any delays
                                _isExiting = true; // Set exit flag to allow closing
                                Dispatcher.BeginInvoke(new Action(() =>
                                {
                                    Console.WriteLine("DEBUG: Shutting down application due to user failure");
                                    ShutdownApplication();
                                }), DispatcherPriority.Send); // Use Send priority for immediate execution
                            }
                            else
                            {
                                Console.WriteLine("Break page did not complete normally");
                            }
                        };

                        Console.WriteLine("Hiding exam window and showing break page");
                        // Hide the exam window
                        this.Hide();
                        // Show break page as dialog to properly handle result
                        var result = breakPage.ShowDialog();
                        
                        // Handle the result directly
                        if (result == true) // User qualified - proceed to next section
                        {
                            try
                            {
                                _isBreakTransition = true; // Set flag to allow window operations
                                // Update section and timer
                                currentSection = 2;
                                currentQuestionIndex = 0; // Start from first technical question
                                sectionHeaderText.Text = "Technical Section"; // Update header for technical section
                                UpdateTimerForSection(currentSection);
                                submitButton.IsEnabled = true;
                                UpdateSidebarVisibility();
                                await DisplayCurrentQuestionAsync();
                                ScrollSidebarToCurrentSection();
                            }
                            catch (Exception ex)
                            {
                                Console.WriteLine($"Error during break page transition: {ex.Message}");
                                Console.WriteLine($"Stack trace: {ex.StackTrace}");
                                MessageBox.Show("There was an error transitioning to the next section. Please contact the administrator.",
                                    "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                                _isBreakTransition = false; // Reset flag on error
                            }
                        }
                        else if (result == false) // User not qualified - end exam
                        {
                            Console.WriteLine("User not qualified - ending exam session");
                            // Don't force shutdown - let BreakTimePage handle it with exit button
                            // The user will see the exit button in the break page
                        }
                        else
                        {
                            Console.WriteLine("Break page did not complete normally");
                            // Default to shutdown if result is null
                            _isExiting = true;
                            ShutdownApplication();
                        }
                        return;
                    }
                }
                else if (currentSection == 2) // Technical section
                {
                    if (currentQuestionIndex < technicalQuestions.Count - 1) // Not at last technical question
                    {
                        currentQuestionIndex++;
                        await DisplayCurrentQuestionAsync();
                    }
                    else // At last technical question - show break page
                    {
                        // Disable all controls before showing break page
                        testSaveButton.IsEnabled = false;
                        previousButton.IsEnabled = false;
                        clearResponseButton.IsEnabled = false;
                        markForReviewButton.IsEnabled = false;

                        // Verify technical answers before proceeding
                        string technicalStatus = "pass";
                        try
                        {
                            Console.WriteLine("Technical section completed. Verifying answers...");
                            var verificationResult = await _technicalService.VerifyAnswersAsync();
                            Console.WriteLine($"Technical verification result: Status={verificationResult.Status}, Round2={verificationResult.Round2Status}");
                            technicalStatus = verificationResult.Status; // "pass" or "fail"
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"Error verifying technical answers: {ex.Message}");
                            MessageBox.Show(
                                "There was an error verifying your technical answers. Please try again.",
                                "Verification Error",
                                MessageBoxButton.OK,
                                MessageBoxImage.Error
                            );
                            // Re-enable controls
                            testSaveButton.IsEnabled = true;
                            previousButton.IsEnabled = true;
                            clearResponseButton.IsEnabled = true;
                            markForReviewButton.IsEnabled = true;
                            return;
                        }

                        // Always show break page, pass result as parameter
                        var breakPage = new BreakTimePage("technical", technicalStatus == "pass");
                        breakPage.Closed += (s, args) =>
                        {
                            if (breakPage.DialogResult == true) // User qualified - proceed to next section
                            {
                                Dispatcher.BeginInvoke(new Func<Task>(async () =>
                                {
                                    try
                                    {
                                        _isBreakTransition = true; // Set flag to allow window operations
                                        // Update section and timer
                                        currentSection = 3;
                                        UpdateTimerForSection(currentSection);
                                        currentQuestionIndex = 0; // Reset to first question of coding section
                                        // Re-enable controls
                                        testSaveButton.IsEnabled = true;
                                        previousButton.IsEnabled = true;
                                        clearResponseButton.IsEnabled = true;
                                        markForReviewButton.IsEnabled = true;
                                        // Update sidebar visibility to show only current section
                                        UpdateSidebarVisibility();
                                        // Then update the question display
                                        await DisplayCurrentQuestionAsync();
                                        // Finally scroll to the coding section
                                        Console.WriteLine("DEBUG: Transitioning to Coding section from Technical");
                                        ScrollSidebarToCurrentSection();
                                        Console.WriteLine("Showing exam window");
                                        // Show the exam window and bring it to front
                                        this.Show();
                                        this.Activate();
                                        this.Focus();
                                        Console.WriteLine("Setting up reset timer");
                                        // Reset the flag after a short delay
                                        var resetTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2000) };
                                        resetTimer.Tick += (timerSender, timerArgs) =>
                                        {
                                            Console.WriteLine("Resetting _isBreakTransition to false");
                                            resetTimer.Stop();
                                            _isBreakTransition = false;
                                        };
                                        resetTimer.Start();
                                        Console.WriteLine("Break page transition completed successfully");
                                    }
                                    catch (Exception ex)
                                    {
                                        Console.WriteLine($"Error during break page transition: {ex.Message}");
                                        Console.WriteLine($"Stack trace: {ex.StackTrace}");
                                        MessageBox.Show("There was an error transitioning to the next section. Please contact the administrator.",
                                            "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                                        _isBreakTransition = false; // Reset flag on error
                                    }
                                }), DispatcherPriority.Normal);
                            }
                            else if (breakPage.DialogResult == false) // User not qualified - end exam
                            {
                                Console.WriteLine("User not qualified - ending exam session");
                                // Don't force shutdown - let BreakTimePage handle it with exit button
                                // The user will see the exit button in the break page
                            }
                        };
                        breakPage.ShowDialog();
                    }
                }
                else // Coding section
                {
                    if (currentQuestionIndex < codingQuestions.Count - 1) // Not at last coding question
                    {
                        currentQuestionIndex++;
                        await DisplayCurrentQuestionAsync();
                    }
                    else // At last coding question - this should not happen as button should be Submit
                    {
                        Console.WriteLine("ERROR: NextButton_Click called on last coding question - this should not happen");
                        // No pop-up needed - just log the error
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"❌ NextButton_Click: Error: {ex.Message}");
                Console.WriteLine($"   Stack trace: {ex.StackTrace}");
                MessageBox.Show($"An error occurred while navigating: {ex.Message}", "Navigation Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void DisableAllControls()
        {
            submitButton.IsEnabled = false;
            testSaveButton.IsEnabled = false;
            previousButton.IsEnabled = false;
            markForReviewButton.IsEnabled = false;
            clearResponseButton.IsEnabled = false;
            
            // Disable all question navigation buttons
            foreach (var section in Sections)
            {
                foreach (var question in section.Questions)
                {
                    question.IsEnabled = false;
                }
            }
        }

        private void ResetSubmitState()
        {
            lock (_submitLock)
            {
                _isSubmitting = false;
            }
            
            submitButton.IsEnabled = true;
            testSaveButton.IsEnabled = true;
            previousButton.IsEnabled = true;
            markForReviewButton.IsEnabled = true;
            clearResponseButton.IsEnabled = true;
            
            // Re-enable all question navigation buttons
            foreach (var section in Sections)
            {
                foreach (var question in section.Questions)
                {
                    question.IsEnabled = true;
                }
            }
        }

        private async void SubmitButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Console.WriteLine($"DEBUG: SubmitButton_Click - START - Question {currentQuestionIndex}, Section {currentSection}");
                Console.WriteLine($"DEBUG: SubmitButton_Click - Coding questions count: {codingQuestions?.Count ?? 0}");
                Console.WriteLine($"DEBUG: SubmitButton_Click - Is coding section: {currentSection == 3}");
                Console.WriteLine($"DEBUG: SubmitButton_Click - Is last coding question: {currentSection == 3 && currentQuestionIndex == codingQuestions.Count - 1}");
                Console.WriteLine($"DEBUG: SubmitButton_Click - All conditions check:");
                Console.WriteLine($"  - currentSection == 3: {currentSection == 3}");
                Console.WriteLine($"  - currentQuestionIndex == codingQuestions.Count - 1: {currentQuestionIndex == codingQuestions.Count - 1}");
                Console.WriteLine($"  - Combined condition: {currentSection == 3 && currentQuestionIndex == codingQuestions.Count - 1}");
                
                // Disable the submit button immediately to prevent double-clicks
                submitButton.IsEnabled = false;
                
                string confirmationMessage = "";
                string completionMessage = "";
                
                // Determine the appropriate messages based on current section
                if (currentSection == 1 && currentQuestionIndex == 24) // End of Aptitude section
                {
                    confirmationMessage = "You have completed the Aptitude section. Are you sure you want to submit this section and proceed to the next section?\n\n" +
                                        "IMPORTANT: Once you submit, you cannot return to the Aptitude section.";
                    completionMessage = "Aptitude section completed successfully!";
                }
                else if (currentSection == 2 && currentQuestionIndex == technicalQuestions.Count - 1) // End of Technical section
                {
                    confirmationMessage = "You have completed the Technical section. Are you sure you want to submit this section and proceed to the next section?\n\n" +
                                        "IMPORTANT: Once you submit, you cannot return to the Technical section.";
                    completionMessage = "Technical section completed successfully!";
                }
                else if (currentSection == 3 && currentQuestionIndex == codingQuestions.Count - 1) // End of coding section
                {
                    confirmationMessage = "You have completed all sections of the exam. Are you sure you want to submit your final answers?\n\n" +
                                        "Note: Once you submit, you cannot return to any section.";
                    completionMessage = "Congratulations! You have successfully completed the entire exam.";
                }
                else
                {
                    confirmationMessage = "Are you sure you want to submit your exam? You cannot go back once submitted.";
                    completionMessage = "Congratulations! You have completed the exam.";
                }
                
                // Show confirmation dialog
                var result = MessageBox.Show(
                    confirmationMessage,
                    "Confirm Submission",
                    MessageBoxButton.OKCancel,
                    MessageBoxImage.Question);

                if (result == MessageBoxResult.OK)
                {
                    Console.WriteLine($"DEBUG: SubmitButton_Click - User confirmed submission for question {currentQuestionIndex}");
                    
                    // Set submitting flag to prevent unwanted message boxes
                    lock (_submitLock)
                    {
                        _isSubmitting = true;
                    }
                
                                    // Show completion message only for sections that don't have break pages
                // (Aptitude, Technical, and Coding sections have break pages, so no MessageBox for them)
                    
                    Console.WriteLine($"DEBUG: SubmitButton_Click - About to handle submission for question {currentQuestionIndex}");
                    Console.WriteLine($"DEBUG: SubmitButton_Click - Current section: {currentSection}");
                    Console.WriteLine($"DEBUG: SubmitButton_Click - Is coding section: {currentSection == 3}");
                    Console.WriteLine($"DEBUG: SubmitButton_Click - Is last coding question: {currentSection == 3 && currentQuestionIndex == codingQuestions.Count - 1}");
                
                                        // Handle different submission scenarios
                    Console.WriteLine($"DEBUG: SubmitButton_Click - Checking conditions:");
                    Console.WriteLine($"  - currentSection: {currentSection}");
                    Console.WriteLine($"  - currentQuestionIndex: {currentQuestionIndex}");
                    Console.WriteLine($"  - technicalQuestions.Count: {technicalQuestions?.Count ?? 0}");
                    Console.WriteLine($"  - currentSection == 1 && currentQuestionIndex == 24: {currentSection == 1 && currentQuestionIndex == 24}");
                    Console.WriteLine($"  - currentSection == 2 && currentQuestionIndex == technicalQuestions.Count - 1: {currentSection == 2 && currentQuestionIndex == (technicalQuestions?.Count - 1 ?? -1)}");
                    Console.WriteLine($"  - currentSection == 3 && currentQuestionIndex == codingQuestions.Count - 1: {currentSection == 3 && currentQuestionIndex == codingQuestions.Count - 1}");
                    
                    if (currentSection == 1 && currentQuestionIndex == 24) // End of Aptitude - proceed to Technical
                    {
                        Console.WriteLine($"DEBUG: SubmitButton_Click - ENTERING APTITUDE SECTION LOGIC");
                        // Call aptitude verify endpoint and get real result
                        bool passed = false;
                        try
                        {
                            var verificationResult = await _aptitudeService.VerifyAnswersAsync();
                            passed = (verificationResult?.Status?.ToLower() == "pass");
                            Console.WriteLine($"Aptitude verify result: {verificationResult?.Status}");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"Aptitude verify error: {ex.Message}");
                            MessageBox.Show("Could not verify your answers. Please try again.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                            submitButton.IsEnabled = true;
                            return;
                        }
                        // Show break page with real result
                        var breakPage = new BreakTimePage("aptitude", passed);
                        breakPage.ShowDialog();
                        // If passed, proceed to technical
                        if (breakPage.DialogResult == true)
                        {
                            // Fetch technical questions now that user has passed aptitude
                            Console.WriteLine("SubmitButton_Click: User passed aptitude, fetching technical questions...");
                            await LoadTechnicalQuestionsFromBackend();
                            
                            currentSection = 2;
                            currentQuestionIndex = 0; // Start from first technical question
                            sectionHeaderText.Text = "Technical Section"; // Update header for technical section
                            UpdateTimerForSection(currentSection);
                            submitButton.IsEnabled = true;
                            UpdateSidebarVisibility();
                            await DisplayCurrentQuestionAsync();
                            ScrollSidebarToCurrentSection();
                        }
                        else
                        {
                            // User did not qualify, exit
                            if (examTimer != null && examTimer.IsEnabled) examTimer.Stop();
                            StopCamera();
                            Environment.Exit(0);
                        }
                    }
                    else if (currentSection == 2 && currentQuestionIndex == technicalQuestions.Count - 1) // End of Technical - proceed to Coding
                    {
                        Console.WriteLine($"DEBUG: SubmitButton_Click - ENTERING TECHNICAL SECTION LOGIC");
                        Console.WriteLine($"DEBUG: SubmitButton_Click - About to call _technicalService.VerifyAnswersAsync()");
                        // Call technical verify endpoint and get real result
                        bool passed = false;
                        try
                        {
                            var verificationResult = await _technicalService.VerifyAnswersAsync();
                            passed = (verificationResult?.Status?.ToLower() == "pass");
                            Console.WriteLine($"Technical verify result: {verificationResult?.Status}");
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"Technical verify error: {ex.Message}");
                            MessageBox.Show("Could not verify your answers. Please try again.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                            submitButton.IsEnabled = true;
                            return;
                        }
                        // Show break page with real result
                        var breakPage = new BreakTimePage("technical", passed);
                        breakPage.ShowDialog();
                        // If passed, proceed to coding
                        if (breakPage.DialogResult == true)
                        {
                            // Fetch coding questions now that user has passed technical
                            Console.WriteLine("SubmitButton_Click: User passed technical, fetching coding questions...");
                            await LoadCodingQuestionsFromBackend();
                            
                            currentSection = 3;
                            currentQuestionIndex = 0;
                            sectionHeaderText.Text = "Coding Section"; // Update header for coding section
                            UpdateTimerForSection(currentSection);
                            submitButton.IsEnabled = true;
                            UpdateSidebarVisibility();
                            await DisplayCurrentQuestionAsync();
                            ScrollSidebarToCurrentSection();
                        }
                        else
                        {
                            // User did not qualify, exit
                            if (examTimer != null && examTimer.IsEnabled) examTimer.Stop();
                            StopCamera();
                            Environment.Exit(0);
                        }
                    }
                                        else if (currentSection == 3 && currentQuestionIndex == codingQuestions.Count - 1) // Last coding question - just save and continue
                    {
                        Console.WriteLine($"DEBUG: SubmitButton_Click - CODING SECTION LAST QUESTION - SAVING ONLY");
                        Console.WriteLine($"DEBUG: SubmitButton_Click - Current section: {currentSection}, Question index: {currentQuestionIndex}");
                        Console.WriteLine($"DEBUG: SubmitButton_Click - Coding questions count: {codingQuestions?.Count ?? 0}");
                        Console.WriteLine($"DEBUG: SubmitButton_Click - Is last coding question: {currentQuestionIndex == codingQuestions.Count - 1}");
                        
                        // Save current answer
                        await SaveCurrentAnswer();
                        
                        // Update sidebar status for coding question - mark as answered
                        Console.WriteLine($"🔵 SubmitButton_Click: Updating sidebar status for coding question {currentQuestionIndex + 1}");
                        int sectionQuestionNumber = currentQuestionIndex + 1;
                        
                        // Get the current flag state to preserve it
                        bool preserveFlagState = false;
                        if (Sections != null && Sections.Count >= currentSection)
                        {
                            var section = Sections[currentSection - 1];
                            if (section.Questions != null && currentQuestionIndex < section.Questions.Count)
                            {
                                preserveFlagState = section.Questions[currentQuestionIndex].IsMarkedForReview;
                                Console.WriteLine($"   Preserving flag state: {preserveFlagState}");
                            }
                        }
                        
                        // For coding questions, mark as answered when submitted
                        UpdateSidebarQuestionStatus(sectionQuestionNumber, QuestionStatus.Answered, preserveFlagState);
                        Console.WriteLine($"🔵 SubmitButton_Click: Updated coding question {sectionQuestionNumber} status to Answered");
                        
                        Console.WriteLine($"DEBUG: SubmitButton_Click - Answer saved for last coding question");
                        Console.WriteLine($"DEBUG: SubmitButton_Click - No break page - user should use Submit Exam button for final submission");
                        
                        // Show message that they should use Submit Exam button
                        MessageBox.Show(
                            "You have completed the coding section. Please use the 'Submit Exam' button to submit your final answers and see your results.",
                            "Coding Section Complete",
                            MessageBoxButton.OK,
                            MessageBoxImage.Information);
                    }
                    else
                    {
                        Console.WriteLine($"DEBUG: SubmitButton_Click - ENTERING FALLBACK LOGIC!");
                        Console.WriteLine($"DEBUG: SubmitButton_Click - Fallback - currentSection: {currentSection}, currentQuestionIndex: {currentQuestionIndex}");
                        Console.WriteLine($"DEBUG: SubmitButton_Click - This means none of the section conditions were met!");
                        
                        // Show completion message for fallback cases
                        MessageBox.Show(
                            completionMessage,
                            "Section/Exam Completed",
                            MessageBoxButton.OK,
                            MessageBoxImage.Information);
                        
                        // Fallback for any other case
                        if (examTimer != null && examTimer.IsEnabled)
                        {
                            examTimer.Stop();
                        }
                        StopCamera();
                        Environment.Exit(0);
                    }
                }
                else
                {
                    // Re-enable the submit button if user cancels
                    submitButton.IsEnabled = true;
                    Console.WriteLine($"DEBUG: SubmitButton_Click - User cancelled submission for question {currentQuestionIndex}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"DEBUG: SubmitButton_Click - Error: {ex.Message}");
                // Re-enable the submit button in case of error
                submitButton.IsEnabled = true;
                
                // Show error message to user
                MessageBox.Show(
                    "An error occurred while submitting the exam. Please try again.",
                    "Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }





        private void ClearResponseButton_Click(object sender, RoutedEventArgs e)
        {
            // Clear the user's answer based on current section
            if (currentSection == 1 && currentQuestionIndex < aptitudeUserAnswers.Count)
            {
                aptitudeUserAnswers[currentQuestionIndex] = -1;
            }
            else if (currentSection == 2 && currentQuestionIndex < technicalUserAnswers.Count)
            {
                technicalUserAnswers[currentQuestionIndex] = -1;
            }
            else if (currentSection == 3)
            {
                // Coding questions don't have multiple choice answers to clear
                Console.WriteLine($"   Coding question - no multiple choice answers to clear");
            }

            // Uncheck all options (for MCQ sections only)
    if (currentSection == 1 || currentSection == 2)
    {
        optionA.IsChecked = false;
        optionB.IsChecked = false;
        optionC.IsChecked = false;
        optionD.IsChecked = false;
    }

            
            // Update sidebar status for current question to NotAnswered
            Console.WriteLine($"🔵 ClearResponseButton_Click: Updating sidebar status for current question {currentQuestionIndex + 1} to NotAnswered");
            // Use section-relative question number (1-based)
            int sectionQuestionNumber = currentQuestionIndex + 1;
            UpdateSidebarQuestionStatus(sectionQuestionNumber, QuestionStatus.NotAnswered);
        }

        // Radio button event handlers
        private void OptionA_Checked(object sender, RoutedEventArgs e)
        {
            Console.WriteLine($"🔘 OptionA_Checked: Method called");
            Console.WriteLine($"   Current Section: {currentSection}");
            Console.WriteLine($"   Current Question Index: {currentQuestionIndex}");
            
            if (currentSection == 1 && currentQuestionIndex < aptitudeUserAnswers.Count)
            {
                Console.WriteLine($"   Before: aptitudeUserAnswers[{currentQuestionIndex}] = {aptitudeUserAnswers[currentQuestionIndex]}");
                aptitudeUserAnswers[currentQuestionIndex] = 0;
                Console.WriteLine($"   After: aptitudeUserAnswers[{currentQuestionIndex}] = {aptitudeUserAnswers[currentQuestionIndex]}");
                Console.WriteLine($"   Set aptitudeUserAnswers[{currentQuestionIndex}] = 0 (Option A)");
                // Removed immediate sidebar update - will be updated when navigating to next question
                // Removed automatic save - user must manually save or use navigation buttons
            }
            else if (currentSection == 2 && currentQuestionIndex < technicalUserAnswers.Count)
            {
                Console.WriteLine($"   Before: technicalUserAnswers[{currentQuestionIndex}] = {technicalUserAnswers[currentQuestionIndex]}");
                technicalUserAnswers[currentQuestionIndex] = 0;
                Console.WriteLine($"   After: technicalUserAnswers[{currentQuestionIndex}] = {technicalUserAnswers[currentQuestionIndex]}");
                Console.WriteLine($"   Set technicalUserAnswers[{currentQuestionIndex}] = 0 (Option A)");
                // Removed immediate sidebar update - will be updated when navigating to next question
                // Removed automatic save - user must manually save or use navigation buttons
            }
            else if (currentSection == 3)
            {
                // Coding questions don't have multiple choice options
                Console.WriteLine($"   Coding question - no multiple choice options to handle");
            }
            else
            {
                Console.WriteLine($"   ❌ OptionA_Checked: Invalid section or index - Section: {currentSection}, Index: {currentQuestionIndex}");
                Console.WriteLine($"   aptitudeUserAnswers.Count: {aptitudeUserAnswers?.Count ?? 0}");
                Console.WriteLine($"   technicalUserAnswers.Count: {technicalUserAnswers?.Count ?? 0}");
                Console.WriteLine($"   codingUserAnswers.Count: {codingUserAnswers?.Count ?? 0}");
            }
        }

        private void OptionB_Checked(object sender, RoutedEventArgs e)
        {
            Console.WriteLine($"🔘 OptionB_Checked: Method called");
            Console.WriteLine($"   Current Section: {currentSection}");
            Console.WriteLine($"   Current Question Index: {currentQuestionIndex}");
            
            if (currentSection == 1 && currentQuestionIndex < aptitudeUserAnswers.Count)
            {
                Console.WriteLine($"   Before: aptitudeUserAnswers[{currentQuestionIndex}] = {aptitudeUserAnswers[currentQuestionIndex]}");
                aptitudeUserAnswers[currentQuestionIndex] = 1;
                Console.WriteLine($"   After: aptitudeUserAnswers[{currentQuestionIndex}] = {aptitudeUserAnswers[currentQuestionIndex]}");
                Console.WriteLine($"   Set aptitudeUserAnswers[{currentQuestionIndex}] = 1 (Option B)");
                // Removed immediate sidebar update - will be updated when navigating to next question
                // Removed automatic save - user must manually save or use navigation buttons
            }
            else if (currentSection == 2 && currentQuestionIndex < technicalUserAnswers.Count)
            {
                Console.WriteLine($"   Before: technicalUserAnswers[{currentQuestionIndex}] = {technicalUserAnswers[currentQuestionIndex]}");
                technicalUserAnswers[currentQuestionIndex] = 1;
                Console.WriteLine($"   After: technicalUserAnswers[{currentQuestionIndex}] = {technicalUserAnswers[currentQuestionIndex]}");
                Console.WriteLine($"   Set technicalUserAnswers[{currentQuestionIndex}] = 1 (Option B)");
                // Removed immediate sidebar update - will be updated when navigating to next question
                // Removed automatic save - user must manually save or use navigation buttons
            }
            else if (currentSection == 3)
            {
                // Coding questions don't have multiple choice options
                Console.WriteLine($"   Coding question - no multiple choice options to handle");
            }
            else
            {
                Console.WriteLine($"   ❌ OptionB_Checked: Invalid section or index - Section: {currentSection}, Index: {currentQuestionIndex}");
                Console.WriteLine($"   aptitudeUserAnswers.Count: {aptitudeUserAnswers?.Count ?? 0}");
                Console.WriteLine($"   technicalUserAnswers.Count: {technicalUserAnswers?.Count ?? 0}");
                Console.WriteLine($"   codingUserAnswers.Count: {codingUserAnswers?.Count ?? 0}");
            }
        }

        private void OptionC_Checked(object sender, RoutedEventArgs e)
        {
            Console.WriteLine($"🔘 OptionC_Checked: Method called");
            Console.WriteLine($"   Current Section: {currentSection}");
            Console.WriteLine($"   Current Question Index: {currentQuestionIndex}");
            
            if (currentSection == 1 && currentQuestionIndex < aptitudeUserAnswers.Count)
            {
                Console.WriteLine($"   Before: aptitudeUserAnswers[{currentQuestionIndex}] = {aptitudeUserAnswers[currentQuestionIndex]}");
                aptitudeUserAnswers[currentQuestionIndex] = 2;
                Console.WriteLine($"   After: aptitudeUserAnswers[{currentQuestionIndex}] = {aptitudeUserAnswers[currentQuestionIndex]}");
                Console.WriteLine($"   Set aptitudeUserAnswers[{currentQuestionIndex}] = 2 (Option C)");
                // Removed immediate sidebar update - will be updated when navigating to next question
                // Removed automatic save - user must manually save or use navigation buttons
            }
            else if (currentSection == 2 && currentQuestionIndex < technicalUserAnswers.Count)
            {
                Console.WriteLine($"   Before: technicalUserAnswers[{currentQuestionIndex}] = {technicalUserAnswers[currentQuestionIndex]}");
                technicalUserAnswers[currentQuestionIndex] = 2;
                Console.WriteLine($"   After: technicalUserAnswers[{currentQuestionIndex}] = {technicalUserAnswers[currentQuestionIndex]}");
                Console.WriteLine($"   Set technicalUserAnswers[{currentQuestionIndex}] = 2 (Option C)");
                UpdateSidebarQuestionStatus(currentQuestionIndex + 1, QuestionStatus.Answered);
                // Removed automatic save - user must manually save or use navigation buttons
            }
            else if (currentSection == 3)
            {
                // Coding questions don't have multiple choice options
                Console.WriteLine($"   Coding question - no multiple choice options to handle");
            }
            else
            {
                Console.WriteLine($"   ❌ OptionC_Checked: Invalid section or index - Section: {currentSection}, Index: {currentQuestionIndex}");
                Console.WriteLine($"   aptitudeUserAnswers.Count: {aptitudeUserAnswers?.Count ?? 0}");
                Console.WriteLine($"   technicalUserAnswers.Count: {technicalUserAnswers?.Count ?? 0}");
                Console.WriteLine($"   codingUserAnswers.Count: {codingUserAnswers?.Count ?? 0}");
            }
        }

        private void OptionD_Checked(object sender, RoutedEventArgs e)
        {
            Console.WriteLine($"🔘 OptionD_Checked: Method called");
            Console.WriteLine($"   Current Section: {currentSection}");
            Console.WriteLine($"   Current Question Index: {currentQuestionIndex}");
            
            if (currentSection == 1 && currentQuestionIndex < aptitudeUserAnswers.Count)
            {
                Console.WriteLine($"   Before: aptitudeUserAnswers[{currentQuestionIndex}] = {aptitudeUserAnswers[currentQuestionIndex]}");
                aptitudeUserAnswers[currentQuestionIndex] = 3;
                Console.WriteLine($"   After: aptitudeUserAnswers[{currentQuestionIndex}] = {aptitudeUserAnswers[currentQuestionIndex]}");
                Console.WriteLine($"   Set aptitudeUserAnswers[{currentQuestionIndex}] = 3 (Option D)");
                // Removed immediate sidebar update - will be updated when navigating to next question
                // Removed automatic save - user must manually save or use navigation buttons
            }
            else if (currentSection == 2 && currentQuestionIndex < technicalUserAnswers.Count)
            {
                Console.WriteLine($"   Before: technicalUserAnswers[{currentQuestionIndex}] = {technicalUserAnswers[currentQuestionIndex]}");
                technicalUserAnswers[currentQuestionIndex] = 3;
                Console.WriteLine($"   After: technicalUserAnswers[{currentQuestionIndex}] = {technicalUserAnswers[currentQuestionIndex]}");
                Console.WriteLine($"   Set technicalUserAnswers[{currentQuestionIndex}] = 3 (Option D)");
                // Removed immediate sidebar update - will be updated when navigating to next question
                // Removed automatic save - user must manually save or use navigation buttons
            }
            else if (currentSection == 3)
            {
                // Coding questions don't have multiple choice options
                Console.WriteLine($"   Coding question - no multiple choice options to handle");
            }
            else
            {
                Console.WriteLine($"   ❌ OptionD_Checked: Invalid section or index - Section: {currentSection}, Index: {currentQuestionIndex}");
                Console.WriteLine($"   aptitudeUserAnswers.Count: {aptitudeUserAnswers?.Count ?? 0}");
                Console.WriteLine($"   technicalUserAnswers.Count: {technicalUserAnswers?.Count ?? 0}");
                Console.WriteLine($"   codingUserAnswers.Count: {codingUserAnswers?.Count ?? 0}");
            }
        }

        private void ExamPage_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Skip keyboard handling during break transitions
            if (_isBreakTransition)
            {
                return;
            }



            // Emergency exit shortcut: Ctrl+Alt+X
            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control && 
                (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt && e.Key == Key.X)
            {
                Console.WriteLine("Emergency exit shortcut (Ctrl+Alt+X) pressed");
                _isExiting = true;
                StopAllBackgroundProcesses();
                Environment.Exit(0);
                e.Handled = true;
                return;
            }

            // Allow Win+V for clipboard access (paste)
            if ((Keyboard.Modifiers & ModifierKeys.Windows) == ModifierKeys.Windows && e.Key == Key.V)
            {
                // Allow Win+V to pass through for clipboard access
                e.Handled = false;
                return;
            }

            // Allow Ctrl+V for paste
            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control && e.Key == Key.V)
            {
                // Allow Ctrl+V to pass through for clipboard access
                e.Handled = false;
                return;
            }

            // Allow Win+Down for minimize
            if ((Keyboard.Modifiers & ModifierKeys.Windows) == ModifierKeys.Windows && e.Key == Key.Down)
            {
                // Allow Win+Down to pass through for minimize
                e.Handled = false;
                return;
            }

            // Block other Windows key combinations (except the ones we allow above)
            if ((Keyboard.Modifiers & ModifierKeys.Windows) == ModifierKeys.Windows)
            {
                e.Handled = true;
            }

            // Block Control shortcuts (except Ctrl+V and Ctrl+Alt+X which we allow above)
            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control && e.Key != Key.V && e.Key != Key.X)
            {
                e.Handled = true;
            }

            // Block Alt shortcuts
            if ((Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt)
            {
                e.Handled = true;
            }

            // Block specific keys
            if (e.Key == Key.System || e.Key == Key.LeftAlt || e.Key == Key.RightAlt ||
                e.Key == Key.LeftCtrl || e.Key == Key.RightCtrl ||
                e.Key == Key.LWin || e.Key == Key.RWin)
            {
                e.Handled = true;
            }
        }

        // Add this static method to stop any running camera
        public static void StopAnyCamera()
        {
            foreach (Window win in Application.Current.Windows)
            {
                if (win is ExamPage ep && ep.videoSource != null && ep.videoSource.IsRunning)
                {
                    ep.videoSource.SignalToStop();
                    ep.videoSource.WaitForStop();
                    ep.videoSource = null;
                }
            }
        }

        private async void QuestionButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.DataContext is QuestionSummary question)
            {
                // Since we're now showing only current section questions, 
                // the question number is already relative to the current section
                int questionNumber = question.Number;
                int actualIndex = questionNumber - 1; // 1-based to 0-based

                // Validate that the question number is within range for current section
                bool isValidQuestion = false;
                switch (currentSection)
                {
                    case 1: // Aptitude
                        isValidQuestion = questionNumber <= (aptitudeQuestions?.Count ?? 0);
                        break;
                    case 2: // Technical
                        isValidQuestion = questionNumber <= (technicalQuestions?.Count ?? 0);
                        break;
                    case 3: // Coding
                        isValidQuestion = questionNumber <= (codingQuestions?.Count ?? 0);
                        break;
                }

                if (!isValidQuestion)
                {
                    MessageBox.Show($"Invalid question number: {questionNumber}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                await SaveCurrentAnswer();
                
                // Update sidebar status for current question based on whether it was answered
                Console.WriteLine($"🔵 QuestionButton_Click: Updating sidebar status for current question {currentQuestionIndex + 1}");
                bool isAnswered = false;
                QuestionStatus status;
                
                if (currentSection == 1 && currentQuestionIndex < aptitudeUserAnswers.Count)
                {
                    isAnswered = aptitudeUserAnswers[currentQuestionIndex] != -1;
                    status = isAnswered ? QuestionStatus.Answered : QuestionStatus.NotAnswered;
                }
                else if (currentSection == 2 && currentQuestionIndex < technicalUserAnswers.Count)
                {
                    isAnswered = technicalUserAnswers[currentQuestionIndex] != -1;
                    status = isAnswered ? QuestionStatus.Answered : QuestionStatus.NotAnswered;
                }
                else if (currentSection == 3)
                {
                    // For coding questions, mark as visited when navigated to
                    status = QuestionStatus.NotAnswered; // Will be updated to Answered when submitted
                }
                else
                {
                    status = QuestionStatus.NotAnswered;
                }
                
                // Use section-relative question number (1-based)
                int sectionQuestionNumber = currentQuestionIndex + 1;
                
                // Get the current flag state to preserve it
                bool preserveFlagState = false;
                if (Sections != null && Sections.Count >= currentSection)
                {
                    var section = Sections[currentSection - 1];
                    if (section.Questions != null && currentQuestionIndex < section.Questions.Count)
                    {
                        preserveFlagState = section.Questions[currentQuestionIndex].IsMarkedForReview;
                        Console.WriteLine($"   Preserving flag state: {preserveFlagState}");
                    }
                }
                
                UpdateSidebarQuestionStatus(sectionQuestionNumber, status, preserveFlagState);
                Console.WriteLine($"🔵 QuestionButton_Click: Updated question {sectionQuestionNumber} status to {status}, flag preserved: {preserveFlagState}");
                
                currentQuestionIndex = actualIndex;
                await DisplayCurrentQuestionAsync();
                UpdateNextButtonState();
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged(string name)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        private void SidebarToggleButton_Click(object sender, RoutedEventArgs e)
        {
            var grid = (Grid)((Button)sender).Parent;
            var sidebarColumn = grid.ColumnDefinitions[2];

            if (sidebarColumn.Width.Value == 0)
            {
                // Expand sidebar
                sidebarColumn.Width = new GridLength(300);
                toggleArrow.Data = Geometry.Parse("M 0,0 L 8,8 L 0,16 Z");
            }
            else
            {
                // Collapse sidebar
                sidebarColumn.Width = new GridLength(0);
                toggleArrow.Data = Geometry.Parse("M 0,8 L 8,0 L 16,8 Z");
            }
        }

        // Add this method to help with debugging
        private void LogCurrentState()
        {
            Console.WriteLine($"LogCurrentState: Current question index: {currentQuestionIndex}");
            Console.WriteLine($"LogCurrentState: Current section: {currentSection}");
            Console.WriteLine($"LogCurrentState: Application main window: {Application.Current.MainWindow?.GetType().Name}");
        }

        private void VerifySidebarState()
        {
            Console.WriteLine("=== SIDEBAR STATE VERIFICATION ===");
            Console.WriteLine($"Current Section: {currentSection}");
            Console.WriteLine($"Section Expander - Visibility: {sectionExpander.Visibility}, IsExpanded: {sectionExpander.IsExpanded}, ItemsSource: {(sectionPanel.ItemsSource != null ? "Set" : "Null")}");
            Console.WriteLine($"Sidebar Header: {SidebarHeader}");
            Console.WriteLine("=== END VERIFICATION ===");
        }

        private void RefreshSidebarSections()
        {
            // Ensure the sidebar sections are properly initialized and visible
            if (Sections != null && Sections.Count >= 3)
            {
                // Refresh the sidebar to ensure it's visible
                questionSidebar.UpdateLayout();
                
                // Force refresh of the sections
                foreach (var section in Sections)
                {
                    if (section.Questions != null)
                    {
                        section.Questions.Clear();
                    }
                }
                
                // Re-add questions to the sections
                for (int i = 0; i < 25; i++)
                {
                    Sections[0].Questions.Add(new QuestionSummary { Number = i + 1, Status = QuestionStatus.NotVisited });
                }
                for (int i = 0; i < 25; i++)
                {
                    Sections[1].Questions.Add(new QuestionSummary { Number = i + 1, Status = QuestionStatus.NotVisited });
                }
                for (int i = 0; i < 2; i++)
                { 
                    Sections[2].Questions.Add(new QuestionSummary { Number = i + 1, Status = QuestionStatus.NotVisited });
                }
            }
            
            // Always update sidebar visibility after refreshing
            UpdateSidebarVisibility();
        }

        private void UpdateSidebarVisibility()
        {
            Console.WriteLine($"UpdateSidebarVisibility: Current section = {currentSection}");
            
            // Initialize Sections if not already done
            if (Sections == null)
            {
                Sections = new ObservableCollection<SectionSummary>
                {
                    new SectionSummary { SectionName = "Aptitude Questions", Questions = new ObservableCollection<QuestionSummary>() },
                    new SectionSummary { SectionName = "Technical Questions", Questions = new ObservableCollection<QuestionSummary>() },
                    new SectionSummary { SectionName = "Coding Questions", Questions = new ObservableCollection<QuestionSummary>() }
                };
            }

            // Clear all sections first
            foreach (var section in Sections)
            {
                section.Questions.Clear();
            }

            // Only add questions for the current section
            switch (currentSection)
            {
                case 1: // Aptitude Section
                    if (aptitudeQuestions != null && aptitudeQuestions.Count > 0)
                    {
                        for (int i = 0; i < aptitudeQuestions.Count; i++)
                        {
                            Sections[0].Questions.Add(new QuestionSummary { Number = i + 1, Status = QuestionStatus.NotVisited });
                        }
                    }
                    else
                    {
                        // Add placeholder questions if not loaded yet
                        for (int i = 0; i < 25; i++)
                        {
                            Sections[0].Questions.Add(new QuestionSummary { Number = i + 1, Status = QuestionStatus.NotVisited });
                        }
                    }
                    SidebarHeader = "Aptitude Questions";
                    break;
                    
                case 2: // Technical Section
                    if (technicalQuestions != null && technicalQuestions.Count > 0)
                    {
                        for (int i = 0; i < technicalQuestions.Count; i++)
                        {
                            Sections[1].Questions.Add(new QuestionSummary { Number = i + 1, Status = QuestionStatus.NotVisited });
                        }
                    }
                    else
                    {
                        // Add placeholder questions if not loaded yet
                        for (int i = 0; i < 25; i++)
                        {
                            Sections[1].Questions.Add(new QuestionSummary { Number = i + 1, Status = QuestionStatus.NotVisited });
                        }
                    }
                    SidebarHeader = "Technical Questions";
                    break;
                    
                case 3: // Coding Section
                    if (codingQuestions != null && codingQuestions.Count > 0)
                    {
                        for (int i = 0; i < codingQuestions.Count; i++)
                        {
                            Sections[2].Questions.Add(new QuestionSummary { Number = i + 1, Status = QuestionStatus.NotVisited });
                        }
                    }
                    else
                    {
                        // Add placeholder questions if not loaded yet
                        for (int i = 0; i < 2; i++)
                        {
                            Sections[2].Questions.Add(new QuestionSummary { Number = i + 1, Status = QuestionStatus.NotVisited });
                        }
                    }
                    SidebarHeader = "Coding Questions";
                    break;
            }

            // Update the sidebar data binding - only show the current section
            var currentSectionData = new ObservableCollection<SectionSummary>();
            if (currentSection >= 1 && currentSection <= Sections.Count)
            {
                currentSectionData.Add(Sections[currentSection - 1]);
            }
            sectionPanel.ItemsSource = currentSectionData;

            Console.WriteLine($"UpdateSidebarVisibility: Updated sidebar for section {currentSection} - Questions: {Sections[currentSection - 1]?.Questions?.Count ?? 0}");
        }

        private void ShowExamWindowWithFadeIn()
        {
            // Set initial opacity to 0
            this.Opacity = 0.0;
            
            // Show the window
            this.Show();
            this.Activate();
            this.Focus();
            
            // Create fade-in animation
            var fadeIn = new System.Windows.Media.Animation.DoubleAnimation
            {
                From = 0.0,
                To = 1.0,
                Duration = TimeSpan.FromMilliseconds(300)
            };
            
            this.BeginAnimation(OpacityProperty, fadeIn);
        }

        private void DebugCodingQuestions()
        {
            Console.WriteLine("🔍 DebugCodingQuestions: Starting debug...");
            
            if (codingQuestions != null && codingQuestions.Count > 0)
            {
                Console.WriteLine($"Coding questions found: {codingQuestions.Count}");
                for (int i = 0; i < codingQuestions.Count; i++)
                {
                    var question = codingQuestions[i];
                    Console.WriteLine($"  Question {i + 1}: {question.Title}");
                    Console.WriteLine($"    BackendId: {question.BackendId}");
                    Console.WriteLine($"    Level: {question.Level}");
                    Console.WriteLine($"    ProblemDescription: {question.ProblemDescription?.Substring(0, Math.Min(50, question.ProblemDescription?.Length ?? 0))}...");
                }
            }
            else
            {
                Console.WriteLine("No coding questions found in the list");
            }
        }

        private void HideExamWindowWithFadeOut(Action onComplete = null)
        {
            // Create fade-out animation
            var fadeOut = new System.Windows.Media.Animation.DoubleAnimation
            {
                From = 1.0,
                To = 0.0,
                Duration = TimeSpan.FromMilliseconds(200)
            };
            
            fadeOut.Completed += (s, e) =>
            {
                this.Hide();
                onComplete?.Invoke();
            };
            
            this.BeginAnimation(OpacityProperty, fadeOut);
        }



        private async void SectionExitButton_Click(object sender, RoutedEventArgs e)
        {
            Console.WriteLine($"DEBUG: SectionExitButton_Click - START - Button clicked!");
            
            try
            {
                // Show confirmation dialog
                MessageBoxResult result = MessageBox.Show(
                    "Are you sure you want to exit the exam? Your progress will be saved.",
                    "Exit Exam Confirmation",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question,
                    MessageBoxResult.No);

                if (result != MessageBoxResult.Yes)
                {
                    Console.WriteLine("DEBUG: Exit cancelled by user");
                    return;
                }
                
                Console.WriteLine("DEBUG: Exit confirmed by user, proceeding with exit");
                
                // Set exit flag
                _isExiting = true;
                
                // Stop all processes in background thread to avoid UI blocking
                Task.Run(() => 
                {
                    try
                    {
                        Console.WriteLine("DEBUG: Background cleanup starting...");
                        StopAllBackgroundProcesses();
                        
                        // Try logout in background
                        if (_authService != null)
                        {
                            try
                            {
                                _authService.LogoutAsync().Wait(1000); // 1 second timeout
                                Console.WriteLine("DEBUG: Logout completed");
                            }
                            catch (Exception logoutEx)
                            {
                                Console.WriteLine($"DEBUG: Logout failed: {logoutEx.Message}");
                            }
                        }
                        
                        Console.WriteLine("DEBUG: Background cleanup completed");
                    }
                    catch (Exception bgEx)
                    {
                        Console.WriteLine($"DEBUG: Background cleanup error: {bgEx.Message}");
                    }
                });
                
                // Force exit after short delay to allow cleanup
                await Task.Delay(1000);
                Console.WriteLine("DEBUG: Force exiting application");
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"DEBUG: Exit error: {ex.Message}");
                // Final fallback - immediate exit
                Environment.Exit(0);
            }
        }

        // New method to stop all background processes
        private void StopAllBackgroundProcesses()
        {
            try
            {
                Console.WriteLine("DEBUG: StopAllBackgroundProcesses - Starting aggressive cleanup");
                
                // Stop exam timer immediately
                if (examTimer != null)
                {
                    examTimer.Stop();
                    examTimer = null;
                }
                
                // Stop camera immediately
                try
                {
                    if (videoSource != null && videoSource.IsRunning)
                    {
                        videoSource.SignalToStop();
                        videoSource.WaitForStop();
                        videoSource = null;
                    }
                }
                catch (Exception camEx)
                {
                    Console.WriteLine($"DEBUG: StopAllBackgroundProcesses - Camera stop error: {camEx.Message}");
                }
                
                // Close WebSocket connection immediately
                try
                {
                    if (webSocket != null && webSocket.State == WebSocketState.Open)
                    {
                        webSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Exam exit", CancellationToken.None).Wait(1000);
                    }
                    webSocket = null;
                }
                catch (Exception wsEx)
                {
                    Console.WriteLine($"DEBUG: StopAllBackgroundProcesses - WebSocket close error: {wsEx.Message}");
                }
                
                // Cancel any ongoing operations
                try
                {
                    webSocketCancellationToken?.Cancel();
                    webSocketCancellationToken = null;
                }
                catch (Exception ctsEx)
                {
                    Console.WriteLine($"DEBUG: StopAllBackgroundProcesses - Cancellation token error: {ctsEx.Message}");
                }
                
                // Force garbage collection to clean up resources
                GC.Collect();
                GC.WaitForPendingFinalizers();
                
                Console.WriteLine("DEBUG: StopAllBackgroundProcesses - Aggressive cleanup completed");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"DEBUG: StopAllBackgroundProcesses - Error: {ex.Message}");
            }
        }

        // Backup exit method that can be called from anywhere
        private async void ForceExitExam()
        {
            try
            {
                Console.WriteLine("DEBUG: ForceExitExam - Force exit called");
                
                // Set exit flag
                _isExiting = true;
                
                // Stop all background processes
                StopAllBackgroundProcesses();
                
                // Call logout
                if (_authService != null)
                {
                    try
                    {
                        await _authService.LogoutAsync();
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"DEBUG: ForceExitExam - Logout error: {ex.Message}");
                    }
                }
                
                // Force exit immediately
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"DEBUG: ForceExitExam - Error: {ex.Message}");
                Environment.Exit(0);
            }
        }

        // Ensure Exit Exam button is always accessible
        private void EnsureExitExamButtonAccessible()
        {
            try
            {
                // Ensure the Exit Exam button is always enabled and visible
                if (sectionExitButton != null)
                {
                    sectionExitButton.IsEnabled = true;
                    sectionExitButton.Visibility = Visibility.Visible;
                    
                    // Ensure the event handler is attached (remove and re-add to avoid duplicates)
                    sectionExitButton.Click -= SectionExitButton_Click;
                    sectionExitButton.Click += SectionExitButton_Click;
                    
                    Console.WriteLine("DEBUG: EnsureExitExamButtonAccessible - Exit button is enabled and visible");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error ensuring exit exam button accessibility: {ex.Message}");
            }
        }

        // GetFallbackCodingQuestion method removed - only backend questions are supported

        // User navigation buttons for section switching
        // private async void UserAptitudeButton_Click(object sender, RoutedEventArgs e)
        // {
        //     currentSection = 1;
        //     await SaveCurrentAnswer();
        //     currentQuestionIndex = 0; // First question of aptitude section
        //     sectionHeaderText.Text = "Aptitude Section";
        //     UpdateTimerForSection(currentSection);
        //     UpdateSidebarVisibility();
        //     await DisplayCurrentQuestionAsync();
        //     ForceRefreshSubmitButton();
        //     UpdateNextButtonState();
        // }

        // private async void UserTechnicalButton_Click(object sender, RoutedEventArgs e)
        // {
        //     currentSection = 2;
        //     await SaveCurrentAnswer();
        //     currentQuestionIndex = 0; // First question of technical section
        //     sectionHeaderText.Text = "Technical Section";
        //     UpdateTimerForSection(currentSection);
        //     UpdateSidebarVisibility();
        //     await DisplayCurrentQuestionAsync();
        //     ForceRefreshSubmitButton();
        //     UpdateNextButtonState();
        // }

        // private async void UserCodingButton_Click(object sender, RoutedEventArgs e)
        // {
        //     currentSection = 3;
        //     await SaveCurrentAnswer();
        //     currentQuestionIndex = 0; // First question of coding section
        //     visitedCodingQuestions.Clear(); // Reset visited questions when entering coding section
        //     sectionHeaderText.Text = "Coding Section";
        //     UpdateTimerForSection(currentSection);
        //     UpdateSidebarVisibility();
        //     await DisplayCurrentQuestionAsync();
        //     ForceRefreshSubmitButton();
        //     UpdateNextButtonState();
        // }

        private void UpdateQuestionNumberText()
        {
            if (currentSection == 1 && aptitudeQuestions != null && aptitudeQuestions.Count > 0)
            {
                questionNumberText.Text = $"Question {currentQuestionIndex + 1} of {aptitudeQuestions.Count} (Aptitude)";
            }
            else if (currentSection == 2 && technicalQuestions != null && technicalQuestions.Count > 0)
            {
                questionNumberText.Text = $"Question {currentQuestionIndex + 1} of {technicalQuestions.Count} (Technical)";
            }
            else if (currentSection == 3 && codingQuestions != null && codingQuestions.Count > 0)
            {
                questionNumberText.Text = $"Question {currentQuestionIndex + 1} of {codingQuestions.Count} (Coding)";
            }
            else
            {
                questionNumberText.Text = "Question loading...";
            }
            
            // Update the next button based on current position
            UpdateNextButtonState();
        }

        private void UpdateNextButtonState()
        {
            Console.WriteLine($"UpdateNextButtonState: Current section = {currentSection}, Question index = {currentQuestionIndex}");
            
            // Check if we're on the last question of the current section
            bool isLastQuestion = false;
            
            if (currentSection == 1 && aptitudeQuestions != null && currentQuestionIndex == aptitudeQuestions.Count - 1)
            {
                isLastQuestion = true;
            }
            else if (currentSection == 2 && technicalQuestions != null && currentQuestionIndex == technicalQuestions.Count - 1)
            {
                isLastQuestion = true;
            }
            else if (currentSection == 3 && codingQuestions != null && currentQuestionIndex == codingQuestions.Count - 1)
            {
                isLastQuestion = true;
            }
            
            // Update the save and next button text and state
            if (testSaveButton != null)
            {
                if (isLastQuestion)
                {
                    // For coding section, show "Submit Exam", for others show "Submit Section"
                    if (currentSection == 3)
                    {
                        testSaveButton.Content = "Submit Exam";
                    }
                    else
                    {
                        testSaveButton.Content = "Submit Section";
                    }
                    testSaveButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x3C, 0xB3, 0x71)); // Green
                }
                else
                {
                    testSaveButton.Content = "Save and Next";
                    testSaveButton.Background = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x4C, 0xAF, 0x50)); // Green
                }
            }
            
            Console.WriteLine($"UpdateNextButtonState: Is last question = {isLastQuestion}, Button text updated");
        }

        private async void CompleteExamButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Console.WriteLine($"DEBUG: CompleteExamButton_Click - Starting exam completion");
                
                // Disable the button immediately to prevent double-clicks
                testSaveButton.IsEnabled = false;
                
                // Save the current answer first
                await SaveCurrentAnswer();
                
                // Show confirmation dialog
                var result = MessageBox.Show(
                    "You have completed all sections of the exam. Are you sure you want to submit your final answers?\n\n" +
                    "Note: Once you submit, you cannot return to any section.",
                    "Submit",
                    MessageBoxButton.OKCancel,
                    MessageBoxImage.Question);

                if (result == MessageBoxResult.OK)
                {
                    Console.WriteLine($"DEBUG: CompleteExamButton_Click - User confirmed final submission");
                    
                    // Set submitting flag to prevent unwanted message boxes
                    lock (_submitLock)
                    {
                        _isSubmitting = true;
                    }
                    
                    Console.WriteLine($"DEBUG: CompleteExamButton_Click - About to verify answers and get real result");
                
                    // Verify coding answers and get actual result from backend
                    string codingStatus = "fail"; // Default to fail
                    try
                    {
                        Console.WriteLine($"DEBUG: CompleteExamButton_Click - Calling coding verification endpoint");
                        var verificationResult = await _codingService.VerifyAnswersAsync();
                        
                        if (verificationResult?.Round1?.CodingStatus != null)
                        {
                            codingStatus = verificationResult.Round1.CodingStatus;
                            Console.WriteLine($"DEBUG: CompleteExamButton_Click - Verification result: {codingStatus}");
                        }
                        else
                        {
                            Console.WriteLine($"DEBUG: CompleteExamButton_Click - No verification result, using default status");
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"DEBUG: CompleteExamButton_Click - Error during verification: {ex.Message}");
                        Console.WriteLine($"DEBUG: CompleteExamButton_Click - Stack trace: {ex.StackTrace}");
                        // Continue with default status if verification fails
                    }
                
                    Console.WriteLine($"DEBUG: CompleteExamButton_Click - About to show break page with status: {codingStatus}");
                    // Show break page with actual result from backend
                    var breakPage = new BreakTimePage("coding", codingStatus == "pass");
                    Console.WriteLine($"DEBUG: CompleteExamButton_Click - Break page created, about to show dialog");
                    breakPage.Closed += (s, args) =>
                    {
                        Console.WriteLine($"DEBUG: CompleteExamButton_Click - Break page closed with result: {breakPage.DialogResult}");
                        
                        // If DialogResult is null, it means the application was exited from the break page
                        if (breakPage.DialogResult == null)
                        {
                            Console.WriteLine("Break page closed with null DialogResult - application was exited from break page");
                            return; // Application is already shutting down
                        }
                        else if (breakPage.DialogResult == true) // User passed - end exam
                        {
                            Dispatcher.BeginInvoke(new Action(() =>
                            {
                                // Show completion message
                                MessageBox.Show(
                                    "Congratulations! You have successfully completed all sections of the exam.",
                                    "Exam Complete",
                                    MessageBoxButton.OK,
                                    MessageBoxImage.Information);
                                
                                // Stop timer and camera
                                if (examTimer != null && examTimer.IsEnabled)
                                {
                                    examTimer.Stop();
                                }
                                StopCamera();
                                
                                // Force application shutdown
                                Application.Current.Shutdown();
                            }), DispatcherPriority.Normal);
                        }
                        else if (breakPage.DialogResult == false) // User failed - end exam
                        {
                            Console.WriteLine("User not qualified - ending exam session");
                            // Don't force shutdown - let BreakTimePage handle it with exit button
                            // The user will see the exit button in the break page
                        }
                    };
                    Console.WriteLine($"DEBUG: CompleteExamButton_Click - Showing break page dialog");
                    breakPage.ShowDialog();
                    Console.WriteLine($"DEBUG: CompleteExamButton_Click - Break page dialog completed");
                }
                else
                {
                    // Re-enable the button if user cancels
                    testSaveButton.IsEnabled = true;
                    Console.WriteLine($"DEBUG: CompleteExamButton_Click - User cancelled final submission");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"DEBUG: CompleteExamButton_Click - Error: {ex.Message}");
                // Re-enable the button in case of error
                testSaveButton.IsEnabled = true;
                
                // Show error message to user
                MessageBox.Show(
                    "An error occurred while completing the exam. Please try again.",
                    "Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void UpdateSidebarQuestionStatus(int questionNumber, QuestionStatus status, bool isMarkedForReview = false)
        {
            try
            {
                Console.WriteLine($"🔵 UpdateSidebarQuestionStatus: Updating question {questionNumber} to status {status}, isMarkedForReview = {isMarkedForReview}");
                Console.WriteLine($"   Current section: {currentSection}, Sections count: {Sections?.Count ?? 0}");
                
                if (Sections != null && Sections.Count >= currentSection)
                {
                    var section = Sections[currentSection - 1];
                    Console.WriteLine($"   Section questions count: {section.Questions?.Count ?? 0}");
                    
                    if (section.Questions != null && questionNumber <= section.Questions.Count)
                    {
                        var question = section.Questions[questionNumber - 1];
                        Console.WriteLine($"   Before update - Question {questionNumber}: Status = {question.Status}, IsMarked = {question.IsMarkedForReview}");
                        
                        question.Status = status;
                        question.IsMarkedForReview = isMarkedForReview;
                        question.IsAnswered = (status == QuestionStatus.Answered);
                        
                        Console.WriteLine($"   After update - Question {questionNumber}: Status = {question.Status}, IsMarked = {question.IsMarkedForReview}");
                        
                        // Force refresh the sidebar display
                        if (sectionPanel.ItemsSource is ObservableCollection<SectionSummary> currentSections && 
                            currentSections.Count > 0)
                        {
                            currentSections[0].Questions = new ObservableCollection<QuestionSummary>(section.Questions);
                            Console.WriteLine($"   ✅ Sidebar refreshed successfully");
                        }
                        else
                        {
                            Console.WriteLine($"   ⚠️ Warning: Could not refresh sidebar - ItemsSource is null or empty");
                        }
                    }
                    else
                    {
                        Console.WriteLine($"   ❌ Error: Invalid question number {questionNumber} or section questions is null");
                    }
                }
                else
                {
                    Console.WriteLine($"   ❌ Error: Sections is null or current section {currentSection} is out of range");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error updating sidebar question status: {ex.Message}");
                Console.WriteLine($"Stack trace: {ex.StackTrace}");
            }
        }

        private void UpdateCurrentQuestionHighlighting()
        {
            try
            {
                if (Sections != null && Sections.Count >= currentSection)
                {
                    var section = Sections[currentSection - 1];
                    if (section.Questions != null)
                    {
                        // Clear all current question highlighting
                        foreach (var question in section.Questions)
                        {
                            question.IsCurrentQuestion = false;
                        }
                        
                        // Set current question highlighting
                        if (currentQuestionIndex < section.Questions.Count)
                        {
                            section.Questions[currentQuestionIndex].IsCurrentQuestion = true;
                        }
                        
                        // Force refresh the sidebar display
                        if (sectionPanel.ItemsSource is ObservableCollection<SectionSummary> currentSections && 
                            currentSections.Count > 0)
                        {
                            currentSections[0].Questions = new ObservableCollection<QuestionSummary>(section.Questions);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error updating current question highlighting: {ex.Message}");
            }
        }

        private void UpdateFlagButtonState()
        {
            try
            {
                if (Sections != null && Sections.Count >= currentSection)
                {
                    var section = Sections[currentSection - 1];
                    if (section.Questions != null && currentQuestionIndex < section.Questions.Count)
                    {
                        var currentQuestion = section.Questions[currentQuestionIndex];
                        markForReviewButton.IsChecked = currentQuestion.IsMarkedForReview;
                        Console.WriteLine($"🔵 UpdateFlagButtonState: Updated flag button for question {currentQuestionIndex + 1}, IsMarked = {currentQuestion.IsMarkedForReview}");
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error updating flag button state: {ex.Message}");
            }
        }

        private void UpdateSidebarForRestoredAnswers(int section, List<int> userAnswers)
        {
            try
            {
                Console.WriteLine($"UpdateSidebarForRestoredAnswers: Updating sidebar for section {section} with {userAnswers.Count} answers");
                
                if (Sections == null || Sections.Count < section)
                {
                    Console.WriteLine($"UpdateSidebarForRestoredAnswers: Sections not available for section {section}");
                    return;
                }

                var sectionVM = Sections[section - 1];
                if (sectionVM.Questions == null)
                {
                    Console.WriteLine($"UpdateSidebarForRestoredAnswers: Questions not available for section {section}");
                    return;
                }

                int updatedCount = 0;
                for (int i = 0; i < userAnswers.Count && i < sectionVM.Questions.Count; i++)
                {
                    if (userAnswers[i] != -1) // If user has answered this question
                    {
                        var question = sectionVM.Questions[i];
                        question.Status = QuestionStatus.Answered;
                        question.IsAnswered = true;
                        updatedCount++;
                        Console.WriteLine($"UpdateSidebarForRestoredAnswers: Updated question {i + 1} to Answered status");
                    }
                }

                Console.WriteLine($"UpdateSidebarForRestoredAnswers: Updated {updatedCount} questions in sidebar for section {section}");
                
                // Force refresh the sidebar display
                if (sectionPanel.ItemsSource is ObservableCollection<SectionSummary> currentSections && 
                    currentSections.Count > 0)
                {
                    currentSections[0].Questions = new ObservableCollection<QuestionSummary>(sectionVM.Questions);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"UpdateSidebarForRestoredAnswers: Error updating sidebar: {ex.Message}");
            }
        }

        #region Image Maximization Methods

        private void QuestionImage_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (questionImage.Source != null && questionImage.Visibility == Visibility.Visible)
            {
                ShowMaximizedImage(questionImage.Source);
            }
        }

        private void OptionImage_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (sender is WpfImage image && image.Source != null && image.Visibility == Visibility.Visible)
            {
                ShowMaximizedImage(image.Source);
            }
        }

        private void ShowMaximizedImage(ImageSource source)
        {
            try
            {
                maximizedImage.Source = source;
                maximizedImageOverlay.Visibility = Visibility.Visible;
                Console.WriteLine("Image maximized successfully");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error showing maximized image: {ex.Message}");
            }
        }

        private void CloseMaximizedImageButton_Click(object sender, RoutedEventArgs e)
        {
            HideMaximizedImage();
        }

        private void MaximizedImageOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // Close when clicking on the overlay background (not on the image itself)
            if (e.Source == maximizedImageOverlay)
            {
                HideMaximizedImage();
            }
        }

        private void HideMaximizedImage()
        {
            try
            {
                maximizedImageOverlay.Visibility = Visibility.Collapsed;
                maximizedImage.Source = null;
                Console.WriteLine("Maximized image hidden");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error hiding maximized image: {ex.Message}");
            }
        }

        #endregion
    }

    // Base class for all question types
    public class QuestionBase
    {
        // Common properties if any, e.g., question number, status, etc.
        // For now, just serves as a common base.
    }

    // Renamed from original Question class for MCQs
    public class McqQuestion : QuestionBase
    {
        public string Text { get; set; }
        public string? QuestionImg { get; set; } // URL to question image
        public List<string> Options { get; set; }
        public List<string?> OptionImages { get; set; } // URLs to option images
        public int CorrectAnswer { get; set; } // 0-based index
        public string MainTopic { get; set; } = "";
        public string SubTopic { get; set; } = "";
        public string BackendQuestionId { get; set; } = ""; // Store backend question ID for saving answers

        public McqQuestion()
        {
            Options = new List<string>();
            OptionImages = new List<string?>();
        }
    }

    // Coding question class already created, just ensuring it inherits from QuestionBase
    // public class CodingQuestion : QuestionBase
    // { ... existing code ... }

    public class SectionSummary
    {
        public string SectionName { get; set; }
        public ObservableCollection<QuestionSummary> Questions { get; set; }
    }

    public class QuestionSummary : INotifyPropertyChanged
    {
        private bool _isEnabled = true;
        private bool _isMarkedForReview;
        private bool _isAnswered;
        private int _number;
        private QuestionStatus _status;
        private bool _isCurrentQuestion;

        public int Number
        {
            get => _number;
            set
            {
                _number = value;
                OnPropertyChanged(nameof(Number));
            }
        }

        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                _isEnabled = value;
                OnPropertyChanged(nameof(IsEnabled));
            }
        }

        public bool IsMarkedForReview
        {
            get => _isMarkedForReview;
            set
            {
                _isMarkedForReview = value;
                OnPropertyChanged(nameof(IsMarkedForReview));
            }
        }

        public bool IsAnswered
        {
            get => _isAnswered;
            set
            {
                _isAnswered = value;
                OnPropertyChanged(nameof(IsAnswered));
            }
        }

        public QuestionStatus Status
        {
            get => _status;
            set
            {
                _status = value;
                OnPropertyChanged(nameof(Status));
            }
        }

        public bool IsCurrentQuestion
        {
            get => _isCurrentQuestion;
            set
            {
                _isCurrentQuestion = value;
                OnPropertyChanged(nameof(IsCurrentQuestion));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged(string name)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    public enum QuestionStatus
    {
        NotVisited,
        NotAnswered,
        Answered,
        MarkedForReview
    }

    // Simple RelayCommand implementation
    public class RelayCommand<T> : ICommand
    {
        private readonly Action<T> _execute;
        private readonly Predicate<T> _canExecute;
        public RelayCommand(Action<T> execute, Predicate<T> canExecute = null)
        {
            _execute = execute;
            _canExecute = canExecute;
        }
        public bool CanExecute(object parameter) => _canExecute == null || _canExecute((T)parameter);
        public void Execute(object parameter) => _execute((T)parameter);
        public event EventHandler CanExecuteChanged { add { } remove { } }
    }

    public class QuestionStatusToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is QuestionStatus status)
            {
                switch (status)
                {
                    case QuestionStatus.NotVisited:
                        return new SolidColorBrush(System.Windows.Media.Colors.White);
                    case QuestionStatus.NotAnswered:
                        return new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#D32F2F"));
                    case QuestionStatus.Answered:
                        return new SolidColorBrush((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString("#4CAF50"));
                    default:
                        return new SolidColorBrush(System.Windows.Media.Colors.Gray);
                }
            }
            return new SolidColorBrush(System.Windows.Media.Colors.Gray);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }

    public class BooleanToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return (bool)value ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return (Visibility)value == Visibility.Visible;
        }
    }

    public class SectionViewModel
    {
        public string SectionName { get; set; }
        public int SectionIndex { get; set; } // 1 = Aptitude, 2 = Technical, 3 = Coding
        public List<QuestionViewModel> Questions { get; set; }
    }

    public class QuestionViewModel
    {
        public int Number { get; set; }
        public QuestionStatus Status { get; set; }
        public bool IsMarkedForReview { get; set; }
        public int SectionIndex { get; set; } // Add this!
    }

} 