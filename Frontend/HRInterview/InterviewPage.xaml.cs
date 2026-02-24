using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using AForge.Video;
using AForge.Video.DirectShow;
using System.Drawing;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using NAudio.Wave;
using NAudio.Lame;
using System.IO;
using System.Collections.Generic;
using System.Windows.Controls;
using HRInterview.Services;
using HRInterview.Config;
using System.Diagnostics;
using System.Windows.Input;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
namespace HRInterview
{
    [SupportedOSPlatform("windows")]
    public partial class InterviewPage : Window
    {
        private readonly string username;
        private FilterInfoCollection videoDevices;
        private VideoCaptureDevice videoSource;
        private DispatcherTimer timer;
        private TimeSpan remainingTime;
        private const int INTERVIEW_DURATION_MINUTES = 15;

        // Audio recording components
        private WaveInEvent waveIn;
        private MemoryStream mp3Stream;
        private LameMP3FileWriter mp3Writer;
        private bool isRecording;
        private DispatcherTimer recordingTimer;
        private DispatcherTimer readingTimer;
        private int currentRecordingSeconds;
        private int currentReadingSeconds;
        private const int RECORDING_DURATION_SECONDS = 60;
        private const int READING_DURATION_SECONDS = 20;

        // Questions
        private List<HRInterview.Services.HRInterviewService.QuestionData> questions;
        private int currentQuestionIndex;

        // Services
        private readonly HRInterviewService _hrInterviewService;
        private readonly AuthenticationService _authService;

        // WebSocket related fields
        private ClientWebSocket webSocket;
        private CancellationTokenSource webSocketCancellationToken;
        private bool isWebSocketConnected = false;
        private string currentUserId;
        private const int MAX_VIOLATIONS = 555;
        private int currentViolationCount = 0;
        
        // Frame sending timing control
        private DateTime lastFrameSentTime = DateTime.MinValue;
        private readonly TimeSpan frameSendInterval = TimeSpan.FromSeconds(2); // Reduced to 2 seconds for testing

        // Keyboard hook for Alt+Tab blocking
        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
        private static IntPtr _hookID = IntPtr.Zero;
        private static LowLevelKeyboardProc _proc = HookCallback;
        private HwndSource _source;

        // Focus timer to ensure window stays on top
        private DispatcherTimer focusTimer;
        
        // Exit flag to allow window closing during intentional exit
        private bool _isExiting = false;

        // Constants for keyboard hooking
        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int VK_TAB = 0x09;
        private const int VK_ESCAPE = 0x1B;
        private const int VK_LWIN = 0x5B;
        private const int VK_RWIN = 0x5C;
        private const int VK_LMENU = 0xA4;
        private const int VK_RMENU = 0xA5;

        // DllImport statements for keyboard hooking
        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll")]
        private static extern short GetKeyState(int nVirtKey);

        // Add at the top of the class
        private bool isAdminExiting = false;

        public InterviewPage(string username, AuthenticationService authService = null)
        {
            InitializeComponent();
            this.username = username;
            Console.WriteLine($"HR Interview: InterviewPage constructor - Username: {username}");

            // Store the auth service for getting user ID
            _authService = authService ?? HRInterview.Services.AuthenticationService.SharedInstance;
            Console.WriteLine($"HR Interview: Auth service initialized - IsAuthenticated: {_authService.IsAuthenticated()}");
            Console.WriteLine($"HR Interview: User ID from auth service: {_authService.GetUserId()}");

            // Initialize HR interview service with the provided auth service, shared instance, or create a new one
            var serviceToUse = authService ?? HRInterview.Services.AuthenticationService.SharedInstance;
            _hrInterviewService = new HRInterviewService(serviceToUse);
            Console.WriteLine($"HR Interview: HR interview service initialized with auth service - IsAuthenticated: {serviceToUse.IsAuthenticated()}");

            // Initialize timer
            remainingTime = TimeSpan.FromMinutes(INTERVIEW_DURATION_MINUTES);
            timer = new DispatcherTimer();
            timer.Interval = TimeSpan.FromSeconds(1);
            timer.Tick += Timer_Tick;

            // Initialize recording timer
            recordingTimer = new DispatcherTimer();
            recordingTimer.Interval = TimeSpan.FromSeconds(1);
            recordingTimer.Tick += RecordingTimer_Tick;

            // Initialize reading timer
            readingTimer = new DispatcherTimer();
            readingTimer.Interval = TimeSpan.FromSeconds(1);
            readingTimer.Tick += ReadingTimer_Tick;

            // Initialize focus timer to ensure window stays on top
            focusTimer = new DispatcherTimer();
            focusTimer.Interval = TimeSpan.FromMilliseconds(100); // Check every 100ms
            focusTimer.Tick += FocusTimer_Tick;

            // Initialize questions
            InitializeQuestions();

            // Set up window properties
            this.Loaded += InterviewPage_Loaded;
            this.Closing += InterviewPage_Closing;
            this.KeyDown += InterviewPage_KeyDown;
            this.Topmost = true;
        }

        private async void InitializeQuestions()
        {
            try
            {
                Console.WriteLine("HR Interview: InitializeQuestions - Starting question initialization...");
                
                // Show loading message
                questionText.Text = "Loading HR questions from server...";
                questionNumberText.Text = "Please wait...";
                
                // Get user ID from username
                string userId = await GetUserIdFromUsername(username);
                Console.WriteLine($"HR Interview: GetUserIdFromUsername returned: {userId}");
                
                if (string.IsNullOrEmpty(userId))
                {
                    Console.WriteLine("HR Interview: Failed to get user ID. Please try again.");
                    return;
                }
                
                // Fetch HR questions from backend
                questions = await _hrInterviewService.GetHRQuestionsAsync(userId);
                
                if (questions != null && questions.Count > 0)
                {
                    currentQuestionIndex = 0;
                    UpdateQuestionDisplay();
                }
                else
                {
                    questionText.Text = "No HR questions available. Please contact support.";
                    questionNumberText.Text = "0 of 0";
                    startRecordingButton.IsEnabled = false;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error initializing HR questions: {ex.Message}");
                Console.WriteLine($"Failed to load HR questions: {ex.Message}");
                
                // Fallback questions if API fails
                questions = new List<HRInterview.Services.HRInterviewService.QuestionData>
                {
                    new HRInterview.Services.HRInterviewService.QuestionData { question_id = "fallback_1", question = "Tell me about yourself.", answerUrl = "" },
                    new HRInterview.Services.HRInterviewService.QuestionData { question_id = "fallback_2", question = "What are your greatest strengths and areas for improvement?", answerUrl = "" },
                    new HRInterview.Services.HRInterviewService.QuestionData { question_id = "fallback_3", question = "Describe a challenging situation you've faced at work and how you handled it.", answerUrl = "" },
                    new HRInterview.Services.HRInterviewService.QuestionData { question_id = "fallback_4", question = "How do you handle conflict or difficult conversations with colleagues?", answerUrl = "" },
                    new HRInterview.Services.HRInterviewService.QuestionData { question_id = "fallback_5", question = "Where do you see yourself in five years professionally?", answerUrl = "" }
                };
                currentQuestionIndex = 0;
                UpdateQuestionDisplay();
            }
        }

        private async Task<string> GetUserIdFromUsername(string username)
        {
            try
            {
                Console.WriteLine($"HR Interview: GetUserIdFromUsername - Username: {username}");
                Console.WriteLine($"HR Interview: Auth service is null: {_authService == null}");
                Console.WriteLine($"HR Interview: Auth service is authenticated: {_authService?.IsAuthenticated()}");
                
                // Get the ObjectId from the authentication service if available
                if (_authService != null && _authService.IsAuthenticated())
                {
                    var userId = _authService.GetUserId();
                    Console.WriteLine($"HR Interview: User ID from auth service: {userId}");
                    if (!string.IsNullOrEmpty(userId))
                    {
                        Console.WriteLine($"HR Interview: Using ObjectId from auth service: {userId}");
                        return userId;
                    }
                }
                
                // Fallback to username (email) if no ObjectId available
                Console.WriteLine($"Using username as fallback: {username}");
                return username;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error getting user ID: {ex.Message}");
                return null;
            }
        }

        private void UpdateQuestionDisplay()
        {
            if (currentQuestionIndex < questions.Count)
            {
                questionText.Text = questions[currentQuestionIndex].question;
                questionNumberText.Text = $"{currentQuestionIndex + 1} of {questions.Count}";
                
                // Start reading phase
                StartReadingPhase();
            }
            else
            {
                questionText.Text = "Interview Complete!";
                questionNumberText.Text = $"{questions.Count} of {questions.Count}";
                startRecordingButton.IsEnabled = false;
                recordingStatusText.Text = "Interview finished";
                EndInterview();
            }
        }

        private void StartReadingPhase()
        {
            // Reset reading timer
            currentReadingSeconds = READING_DURATION_SECONDS;
            readingTimeText.Text = currentReadingSeconds.ToString();
            
            // Reset recording UI
            recordingProgress.Value = 0;
            recordingTimeText.Text = "0:00 / 1:00";
            recordingStatusText.Text = "Recording will start automatically";
            recordingStatusBorder.Background = System.Windows.Media.Brushes.Transparent;
            startRecordingButton.Visibility = Visibility.Collapsed;
            stopRecordingButton.Visibility = Visibility.Collapsed;
            
            // Start reading timer
            readingTimer.Start();
        }

        private void ReadingTimer_Tick(object sender, EventArgs e)
        {
            currentReadingSeconds--;
            readingTimeText.Text = currentReadingSeconds.ToString();

            if (currentReadingSeconds <= 0)
            {
                readingTimer.Stop();
                Console.WriteLine($"Reading time complete for question {currentQuestionIndex + 1}, starting recording...");
                StartRecordingAutomatically();
            }
        }

        private void StartRecordingAutomatically()
        {
            try
            {
                // Initialize audio capture
                waveIn = new WaveInEvent();
                waveIn.WaveFormat = new WaveFormat(44100, 1); // 44.1kHz, mono
                waveIn.DataAvailable += WaveIn_DataAvailable;
                waveIn.RecordingStopped += WaveIn_RecordingStopped;

                // Initialize MP3 recording
                mp3Stream = new MemoryStream();
                mp3Writer = new LameMP3FileWriter(mp3Stream, waveIn.WaveFormat, 128);

                // Start recording
                waveIn.StartRecording();
                isRecording = true;

                // Update UI
                statusText.Text = "🎙️ RECORDING IN PROGRESS - Please speak now!";
                recordingStatusText.Text = "🎙️ RECORDING...";
                recordingStatusBorder.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.LightCoral);
                currentRecordingSeconds = 0;
                recordingProgress.Value = 0;
                recordingTimeText.Text = "0:00 / 1:00";

                // Show stop recording button
                stopRecordingButton.Visibility = Visibility.Visible;

                // Start the recording timer
                recordingTimer.Start();
                
                // Debug output
                Console.WriteLine($"Recording started automatically for question {currentQuestionIndex + 1}");
                
                // Play a beep sound to indicate recording started
                System.Media.SystemSounds.Asterisk.Play();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error starting recording: {ex.Message}");
            }
        }

        private void StartRecording_Click(object sender, RoutedEventArgs e)
        {
            // This method is now deprecated since recording starts automatically
            // But keeping it for potential manual override if needed
            if (!isRecording && currentReadingSeconds > 0)
            {
                readingTimer.Stop();
                StartRecordingAutomatically();
            }
        }

        private void StopRecording_Click(object sender, RoutedEventArgs e)
        {
            if (isRecording)
            {
                // Stop the recording timer
                recordingTimer.Stop();
                
                // Stop the recording
                StopRecording();
                
                // Move to next question after processing
                Console.WriteLine($"Recording stopped manually for question {currentQuestionIndex + 1}");
            }
        }

        private void RecordingTimer_Tick(object sender, EventArgs e)
        {
            currentRecordingSeconds++;
            recordingProgress.Value = currentRecordingSeconds;
            recordingTimeText.Text = $"{currentRecordingSeconds / 60}:{currentRecordingSeconds % 60:D2} / 1:00";

            if (currentRecordingSeconds >= RECORDING_DURATION_SECONDS)
            {
                recordingTimer.Stop();
                Console.WriteLine($"Recording time complete for question {currentQuestionIndex + 1}, stopping recording...");
                StopRecording();
                // Don't call MoveToNextQuestion here - it will be called after recording is processed
            }
        }

        private void StopRecording()
        {
            if (isRecording)
            {
                isRecording = false;
                waveIn?.StopRecording();
                
                statusText.Text = "Processing recording...";
                recordingStatusText.Text = "Processing...";
                recordingStatusBorder.Background = System.Windows.Media.Brushes.Transparent;
            }
        }

        private async void MoveToNextQuestion()
        {
            currentQuestionIndex++;
            
            // Check if this was the last question (either 9th question or the actual last question)
            bool isLastQuestion = (currentQuestionIndex == 9) || (currentQuestionIndex >= questions.Count);
            
            if (isLastQuestion)
            {
                // Show break page instead of just updating display
                await ShowHRInterviewBreakPage();
            }
            else
            {
                UpdateQuestionDisplay();
            }
        }

        private async Task ShowHRInterviewBreakPage()
            {
                try
                {
                // Get user ID for the break page
                    var userId = await GetUserIdFromUsername(username);
                
                // Show the break page
                var breakPage = new HRInterviewBreakPage(userId, username, _hrInterviewService, _authService);
                breakPage.Show();
                
                // Close the current interview page
                this.Close();
                }
                catch (Exception ex)
                {
                Console.WriteLine($"Error showing HR interview break page: {ex.Message}");
                // Fallback to original behavior
                UpdateQuestionDisplay();
                }
        }

        private void WaveIn_DataAvailable(object sender, WaveInEventArgs e)
        {
            if (mp3Writer != null && isRecording)
            {
                try
                {
                    mp3Writer.Write(e.Buffer, 0, e.BytesRecorded);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error writing audio data: {ex.Message}");
                }
            }
        }

        private async void WaveIn_RecordingStopped(object sender, StoppedEventArgs e)
        {
            try
            {
                if (mp3Writer != null)
                {
                    // Flush and close the MP3 writer
                    mp3Writer.Flush();
                    mp3Writer.Dispose();
                    mp3Writer = null;

                    // Get the MP3 bytes
                    byte[] mp3Bytes = mp3Stream.ToArray();
                    mp3Stream.Dispose();
                    mp3Stream = null;

                    // Check if we actually captured any audio
                    if (mp3Bytes.Length == 0)
                    {
                        Console.WriteLine("No audio was captured. Please check your microphone and try again.");
                        recordingStatusText.Text = "No audio captured";
                        startRecordingButton.IsEnabled = true;
                        return;
                    }

                    // Debug: Check audio data before upload
                    Console.WriteLine($"Audio data captured: {mp3Bytes.Length} bytes");
                    if (mp3Bytes == null)
                    {
                        Console.WriteLine("Audio data is null! This should not happen.");
                        recordingStatusText.Text = "Audio data error";
                        startRecordingButton.IsEnabled = true;
                        return;
                    }

                    // Upload to backend using the new audio upload endpoint
                    var timestamp = DateTime.Now.ToString("yyyyMMddHHmmss");
                    var randomString = Guid.NewGuid().ToString("N").Substring(0, 8); // 8-char unique string
                    var fileName = $"{username}_Q{currentQuestionIndex + 1}_{timestamp}_{randomString}.mp3";
                    
                    // Get the current question ID
                    var currentQuestion = questions[currentQuestionIndex];
                    var questionId = currentQuestion.question_id;
                    
                    Console.WriteLine($"Processing HR question {currentQuestionIndex + 1} of {questions.Count}");
                    Console.WriteLine($"Question ID: {questionId}");
                    Console.WriteLine($"Question text: {currentQuestion.question}");
                    Console.WriteLine($"Username: {username}");
                    Console.WriteLine($"FileName: {fileName}");
                    Console.WriteLine($"Audio size: {mp3Bytes.Length} bytes");
                    
                    // Get user ID for backend
                    var userId = await GetUserIdFromUsername(username);
                    Console.WriteLine($"User ID retrieved: {userId}");
                    
                    if (string.IsNullOrEmpty(userId))
                    {
                        Console.WriteLine("Failed to get user ID for audio upload. Please try again.");
                        recordingStatusText.Text = "Upload failed";
                        startRecordingButton.IsEnabled = true;
                        return;
                    }
                    
                    // Upload audio to backend
                    try
                    {
                        Console.WriteLine($"About to call UploadAudioAnswerAsync with userId={userId}, questionId={questionId}, audioSize={mp3Bytes.Length}");
                        var audioUrl = await _hrInterviewService.UploadAudioAnswerAsync(userId, questionId, mp3Bytes, fileName);
                        Console.WriteLine($"HR Interview audio uploaded successfully to backend. URL: {audioUrl}");

                    // Update UI
                    statusText.Text = "Recording saved successfully!";
                    recordingStatusText.Text = "Recording will start automatically";
                    startRecordingButton.Visibility = Visibility.Collapsed;
                    }
                    catch (Exception uploadEx)
                    {
                        // Log detailed error information
                        var errorMessage = $"HR Interview Audio Upload Failed!\n\n" +
                                         $"Error: {uploadEx.Message}\n\n" +
                                         $"Details:\n" +
                                         $"• User ID: {userId}\n" +
                                         $"• Question ID: {questionId}\n" +
                                         $"• File Name: {fileName}\n" +
                                         $"• Audio Size: {mp3Bytes.Length} bytes\n" +
                                         $"• Question: {currentQuestion.question}\n\n" +
                                         $"Please check the backend logs for more details.";

                        Console.WriteLine(errorMessage);
                        
                        recordingStatusText.Text = "Upload failed";
                        startRecordingButton.IsEnabled = true;
                        return;
                    }
                    
                    // Move to next question after a short delay
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        System.Threading.Thread.Sleep(1000); // 1 second delay
                        MoveToNextQuestion();
                    }), DispatcherPriority.ApplicationIdle);
                }

                if (isAdminExiting)
                {
                    // Remove keyboard hook
                    if (_hookID != IntPtr.Zero)
                    {
                        UnhookWindowsHookEx(_hookID);
                        _hookID = IntPtr.Zero;
                    }
                    this.Close();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error saving recording: {ex.Message}", "Save Error", MessageBoxButton.OK, MessageBoxImage.Error);
                recordingStatusText.Text = "Error occurred";
                startRecordingButton.Visibility = Visibility.Visible;
            }

            if (waveIn != null)
            {
                waveIn.Dispose();
                waveIn = null;
            }
        }

        private async void InterviewPage_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                InitializeCamera();
                
                // Initialize WebSocket connection for monitoring
                await InitializeWebSocketConnection();
                
                // Set up keyboard hook for Alt+Tab blocking
                HookKeyboard();
                
                // Start the focus timer to ensure window stays on top
                focusTimer.Start();
                
                // Start the main timer after camera is initialized
                timer.Start();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error initializing camera: {ex.Message}\nPlease restart the application.");
                this.Close();
            }
        }

        private void InitializeCamera()
        {
            try
            {
                // Clean up any existing video source
                if (videoSource != null)
                {
                    if (videoSource.IsRunning)
                    {
                        videoSource.SignalToStop();
                        videoSource.WaitForStop();
                    }
                    videoSource = null;
                }

                // Initialize new video source
                videoDevices = new FilterInfoCollection(FilterCategory.VideoInputDevice);
                if (videoDevices.Count > 0)
                {
                    videoSource = new VideoCaptureDevice(videoDevices[0].MonikerString);
                    videoSource.NewFrame += VideoSource_NewFrame;
                    videoSource.Start();
                }
                else
                {
                    throw new Exception("No camera devices found.");
                }
            }
            catch (Exception ex)
            {
                throw new Exception($"Error initializing camera: {ex.Message}");
            }
        }

        private async void VideoSource_NewFrame(object sender, NewFrameEventArgs eventArgs)
        {
            try
            {
                if (webSocket?.State != WebSocketState.Open) return;

                var now = DateTime.Now;
                if (now - lastFrameSentTime < frameSendInterval) return;

                lastFrameSentTime = now;
                
                using (var bitmap = (Bitmap)eventArgs.Frame.Clone())
                {
                    await SendFrameToWebSocket(bitmap);

                    // Display the frame in the UI
                    var hBitmap = bitmap.GetHbitmap();
                    try
                    {
                        Dispatcher.Invoke(() =>
                        {
                            var bitmapSource = Imaging.CreateBitmapSourceFromHBitmap(
                                hBitmap,
                                IntPtr.Zero,
                                Int32Rect.Empty,
                                BitmapSizeOptions.FromEmptyOptions());
                            cameraFeed.Source = bitmapSource;
                        });
                    }
                    finally
                    {
                        DeleteObject(hBitmap);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in NewFrame: {ex.Message}");
            }
        }

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        private void Timer_Tick(object sender, EventArgs e)
        {
            remainingTime = remainingTime.Subtract(TimeSpan.FromSeconds(1));
            timerText.Text = $"Time Remaining: {remainingTime:mm\\:ss}";

            if (remainingTime <= TimeSpan.Zero)
            {
                timer.Stop();
                EndInterview();
            }
        }

        private async void EndInterview()
        {
            try
            {
                // Close WebSocket connection
                CloseWebSocketConnection();
                
                // Stop all timers
                timer.Stop();
                recordingTimer.Stop();
                readingTimer.Stop();
                focusTimer.Stop();

                // Stop any ongoing recording
                StopRecording();

                // Clean up camera resources
                if (videoSource != null)
                {
                    if (videoSource.IsRunning)
                    {
                        videoSource.SignalToStop();
                        videoSource.WaitForStop();
                    }
                    videoSource = null;
                }

                // Show break page instead of evaluation results
                Dispatcher.BeginInvoke(new Action(async () =>
                {
                    try
                    {
                        await ShowHRInterviewBreakPage();
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Error showing HR interview break page: {ex.Message}");
                        // Fallback to application shutdown
                        Application.Current.Shutdown();
                    }
                }), DispatcherPriority.ApplicationIdle);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error ending interview: {ex.Message}");
                // Silently handle the error without showing popups
            }
        }

        private async void InterviewPage_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            try
            {
                // Close WebSocket connection
                CloseWebSocketConnection();
                
                // Clean up resources
                timer.Stop();
                recordingTimer.Stop();
                readingTimer.Stop();
                focusTimer.Stop();
                
                // Remove keyboard hook
                if (_hookID != IntPtr.Zero)
                {
                    UnhookWindowsHookEx(_hookID);
                    _hookID = IntPtr.Zero;
                }
                
                if (videoSource != null)
                {
                    if (videoSource.IsRunning)
                    {
                        videoSource.SignalToStop();
                        videoSource.WaitForStop();
                    }
                    videoSource = null;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error during cleanup: {ex.Message}");
                // Silently handle the error without showing popups
            }
        }

        private void InterviewPage_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            // Prevent Alt+F4 and other system key combinations
            if (e.Key == System.Windows.Input.Key.System)
            {
                e.Handled = true;
            }

            // Prevent Alt+Tab
            if (e.Key == System.Windows.Input.Key.Tab && e.KeyboardDevice.Modifiers == System.Windows.Input.ModifierKeys.Alt)
            {
                e.Handled = true;
            }
        }

        private async void EndInterview_Click(object sender, RoutedEventArgs e)
        {
            // Temporarily stop the focus timer to prevent interference with MessageBox
            focusTimer.Stop();
            
            var result = MessageBox.Show(
                "Are you sure you want to end the interview?\n\n" +
                "⚠️ This will close the application completely.\n" +
                "Any recordings will be saved.\n\n" +
                "Do you want to continue?",
                "Confirm End Interview",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result == MessageBoxResult.Yes)
            {
                try
                {
                    // Stop all timers
                    timer.Stop();
                    recordingTimer.Stop();
                    readingTimer.Stop();
                    focusTimer.Stop();

                    // Stop any ongoing recording
                    if (isRecording)
                    {
                        StopRecording();
                    }

                    // Clean up camera resources
                    if (videoSource != null)
                    {
                        if (videoSource.IsRunning)
                        {
                            videoSource.SignalToStop();
                            videoSource.WaitForStop();
                        }
                        videoSource = null;
                    }

                    // Remove keyboard hook
                    if (_hookID != IntPtr.Zero)
                    {
                        UnhookWindowsHookEx(_hookID);
                        _hookID = IntPtr.Zero;
                    }

                    // Set exit flag to allow window closing
                    _isExiting = true;
                    
                    // Try logout in background
                    if (_authService != null)
                    {
                        try
                        {
                            _authService.Logout();
                            Console.WriteLine("DEBUG: Logout completed");
                        }
                        catch (Exception logoutEx)
                        {
                            Console.WriteLine($"DEBUG: Logout failed: {logoutEx.Message}");
                        }
                    }
                    
                    // Force immediate exit as backup - this ensures the app closes no matter what
                    Task.Run(() =>
                    {
                        Task.Delay(5000).Wait(); // Wait 5 seconds
                        Console.WriteLine("DEBUG: Backup exit triggered - forcing immediate exit");
                        Environment.Exit(0);
                    });
                    
                    // TERMINATE PARENT SAFEEXAMBROWSER PROCESS
                    try
                    {
                        Console.WriteLine("DEBUG: Attempting to terminate parent SafeExamBrowser process...");
                        
                        // Find and terminate SafeExamBrowser process
                        var safeExamBrowserProcesses = Process.GetProcessesByName("SafeExamBrowser");
                        foreach (var process in safeExamBrowserProcesses)
                        {
                            try
                            {
                                Console.WriteLine($"DEBUG: Terminating SafeExamBrowser process ID: {process.Id}");
                                process.Kill();
                                Console.WriteLine($"DEBUG: Successfully terminated SafeExamBrowser process ID: {process.Id}");
                            }
                            catch (Exception killEx)
                            {
                                Console.WriteLine($"DEBUG: Error terminating SafeExamBrowser process {process.Id}: {killEx.Message}");
                            }
                        }
                        
                        // Also try to find by window title (in case process name is different)
                        var allProcesses = Process.GetProcesses();
                        foreach (var process in allProcesses)
                        {
                            try
                            {
                                if (!process.HasExited && !string.IsNullOrEmpty(process.MainWindowTitle))
                                {
                                    if (process.MainWindowTitle.Contains("SafeExamBrowser") || 
                                        process.MainWindowTitle.Contains("Login") ||
                                        process.MainWindowTitle.Contains("Main Window"))
                                    {
                                        Console.WriteLine($"DEBUG: Terminating process with title '{process.MainWindowTitle}' (ID: {process.Id})");
                                        process.Kill();
                                        Console.WriteLine($"DEBUG: Successfully terminated process with title '{process.MainWindowTitle}'");
                                    }
                                }
                            }
                            catch (Exception titleEx)
                            {
                                Console.WriteLine($"DEBUG: Error checking process title: {titleEx.Message}");
                            }

                        }
                    }
                    catch (Exception parentEx)
                    {
                        Console.WriteLine($"DEBUG: Error terminating parent processes: {parentEx.Message}");
                    }
                    
                    // AGGRESSIVE COMMAND-LINE TERMINATION
                    try
                    {
                        Console.WriteLine("DEBUG: Using aggressive command-line termination...");
                        
                        // Kill SafeExamBrowser using taskkill
                        var taskkillStartInfo = new ProcessStartInfo
                        {
                            FileName = "taskkill",
                            Arguments = "/F /IM SafeExamBrowser.exe",
                            UseShellExecute = false,
                            CreateNoWindow = true
                        };
                        var taskkillProcess = Process.Start(taskkillStartInfo);
                        if (taskkillProcess != null)
                        {
                            taskkillProcess.WaitForExit(3000);
                            Console.WriteLine($"DEBUG: taskkill completed with exit code: {taskkillProcess.ExitCode}");
                        }
                        
                        // Use PowerShell to kill any remaining processes
                        var psStartInfo = new ProcessStartInfo
                        {
                            FileName = "powershell",
                            Arguments = "-Command \"Get-Process | Where-Object {$_.ProcessName -like '*Safe*' -or $_.ProcessName -like '*Exam*' -or $_.ProcessName -like '*Browser*'} | Stop-Process -Force\"",
                            UseShellExecute = false,
                            CreateNoWindow = true
                        };
                        var psProcess = Process.Start(psStartInfo);
                        if (psProcess != null)
                        {
                            psProcess.WaitForExit(3000);
                            Console.WriteLine($"DEBUG: PowerShell completed with exit code: {psProcess.ExitCode}");
                        }
                        
                    }
                    catch (Exception cmdEx)
                    {
                        Console.WriteLine($"DEBUG: Command-line termination error: {cmdEx.Message}");
                    }
                    
                    // Run cleanup in background thread to avoid UI blocking
                    Task.Run(() => 
                    {
                        try
                        {
                            Console.WriteLine("DEBUG: Background cleanup starting...");
                            
                            // Set shutdown mode to prevent window closing events from blocking
                            Application.Current.Dispatcher.Invoke(() =>
                            {
                                Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                            });
                            
                            // Close all existing windows first to prevent blocking
                            Application.Current.Dispatcher.Invoke(() =>
                            {
                                foreach (Window window in Application.Current.Windows)
                                {
                                    try
                                    {
                                        Console.WriteLine($"DEBUG: Closing window: {window.GetType().Name}");
                                        window.Close();
                                    }
                                    catch (Exception ex)
                                    {
                                        Console.WriteLine($"DEBUG: Error closing window {window.GetType().Name}: {ex.Message}");
                                    }
                                }
                            });
                            
                            Console.WriteLine("DEBUG: Background cleanup completed");
                        }
                        catch (Exception bgEx)
                        {
                            Console.WriteLine($"DEBUG: Background cleanup error: {bgEx.Message}");
                        }
                    });
                    
                    // Start multiple timeout tasks to force exit if cleanup takes too long
                    var timeoutTask1 = Task.Run(async () =>
                    {
                        await Task.Delay(2000); // 2 second timeout
                        Console.WriteLine("DEBUG: First timeout reached, forcing immediate exit");
                        Environment.Exit(0);
                    });
                    
                    var timeoutTask2 = Task.Run(async () =>
                    {
                        await Task.Delay(4000); // 4 second timeout
                        Console.WriteLine("DEBUG: Second timeout reached, forcing immediate exit");
                        Environment.Exit(0);
                    });
                    
                    // Force exit after short delay to allow cleanup
                    await Task.Delay(1000);
                    Console.WriteLine("DEBUG: Force exiting application");
                    Environment.Exit(0);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error ending interview: {ex.Message}");
                    // Final fallback - force exit
                    Environment.Exit(0);
                }
            }
            else
            {
                // Restart the focus timer if user cancels
                focusTimer.Start();
            }
        }

        private void HelpButton_Click(object sender, RoutedEventArgs e)
        {
            // Temporarily stop the focus timer to prevent interference with MessageBox
            focusTimer.Stop();
            
            MessageBox.Show(
                "For technical support, please contact:\n\n" +
                "📞 Phone: +1-555-0123\n" +
                "📧 Email: support@company.com\n\n" +
                "Available Monday-Friday, 9 AM - 6 PM EST",
                "Help & Support",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            
            // Restart the focus timer after MessageBox closes
            focusTimer.Start();
        }

        private void InfoButton_Click(object sender, RoutedEventArgs e)
        {
            // Temporarily stop the focus timer to prevent interference with MessageBox
            focusTimer.Stop();
            
            var result = MessageBox.Show(
                "📋 How to Attend the Interview\n\n" +
                "🎥 1. Ensure your camera and microphone are working properly\n" +
                "💡 2. Find a quiet environment with good lighting\n" +
                "📖 3. You have 30 seconds to read each question\n" +
                "🎙️ 4. Recording will start automatically after reading time\n" +
                "⏱️ 5. You have 1 minute to answer each question\n" +
                "🎙️ 6. Speak clearly and confidently\n" +
                "⏰ 7. The interview will automatically end after 2 minutes\n\n" +
                "💡 Tip: Take a deep breath and stay calm throughout the interview!",
                "📚 Interview Instructions",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            
            // Restart the focus timer after MessageBox closes
            focusTimer.Start();
        }

        private void LiveRecordingInfo_Click(object sender, RoutedEventArgs e)
        {
            // Temporarily stop the focus timer to prevent interference with MessageBox
            focusTimer.Stop();
            
            var result = MessageBox.Show(
                "🎥 Live Recording Information\n\n" +
                "📹 Camera Recording:\n" +
                "   • Your camera is continuously recording during the interview\n" +
                "   • This helps verify your identity and monitor the interview process\n" +
                "   • Ensure good lighting and a clear background\n\n" +
                "🎤 Audio Recording:\n" +
                "   • Your microphone records your answers to each question\n" +
                "   • Each answer is limited to 1 minute\n" +
                "   • Speak clearly and at a normal volume\n\n" +
                "🔒 Privacy & Security:\n" +
                "   • All recordings are encrypted and securely stored\n" +
                "   • Recordings are only used for interview evaluation\n" +
                "   • Your privacy is protected throughout the process\n\n" +
                "✨ You're in safe hands!",
                "🎬 Live Recording Details",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            
            // Restart the focus timer after MessageBox closes
            focusTimer.Start();
        }

        private void HookKeyboard()
        {
            // Remove any existing hook first
            if (_hookID != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookID);
                _hookID = IntPtr.Zero;
            }

            // Set up the new hook
            _hookID = SetHook(_proc);
            
            if (_hookID == IntPtr.Zero)
            {
                Console.WriteLine("Failed to set up keyboard hook. Some keyboard shortcuts may not be blocked.");
            }
        }

        private static IntPtr SetHook(LowLevelKeyboardProc proc)
        {
            try
            {
                using (Process curProcess = Process.GetCurrentProcess())
                using (ProcessModule curModule = curProcess.MainModule)
                {
                    return SetWindowsHookEx(WH_KEYBOARD_LL, proc,
                        GetModuleHandle(curModule.ModuleName), 0);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error setting up keyboard hook: {ex.Message}");
                return IntPtr.Zero;
            }
        }

        private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                int vkCode = Marshal.ReadInt32(lParam);
                bool isAltDown = (GetKeyState(VK_LMENU) & 0x8000) != 0 || (GetKeyState(VK_RMENU) & 0x8000) != 0;
                bool isCtrlDown = (GetKeyState(0x11) & 0x8000) != 0; // VK_CONTROL
                bool isShiftDown = (GetKeyState(0x10) & 0x8000) != 0; // VK_SHIFT

                // Block Alt+Tab, Alt+Esc, Windows key, Ctrl+Tab, etc.
                if ((isAltDown && (vkCode == VK_TAB || vkCode == VK_ESCAPE)) || // Alt+Tab, Alt+Esc
                    vkCode == VK_LWIN || vkCode == VK_RWIN ||                    // Windows keys
                    (isCtrlDown && vkCode == VK_TAB) ||                         // Ctrl+Tab
                    (isAltDown && vkCode == 0x25) ||                            // Alt+Left Arrow
                    (isAltDown && vkCode == 0x27) ||                            // Alt+Right Arrow
                    (isAltDown && vkCode == 0x26) ||                            // Alt+Up Arrow
                    (isAltDown && vkCode == 0x28))                              // Alt+Down Arrow
                {
                    return (IntPtr)1; // Block the key
                }
            }
            return CallNextHookEx(_hookID, nCode, wParam, lParam);
        }

        private void FocusTimer_Tick(object sender, EventArgs e)
        {
            try
            {
                // Ensure window is always on top and focused
                if (!this.IsActive)
                {
                    this.Activate();
                }
                
                if (!this.Topmost)
                {
                    this.Topmost = true;
                }
                
                // Force window to front
                this.Focus();
            }
            catch (Exception ex)
            {
                // Silently handle any focus errors
                Console.WriteLine($"Focus error: {ex.Message}");
            }
        }

        private async Task InitializeWebSocketConnection()
        {
            try
            {
                Console.WriteLine("HR Interview: Initializing WebSocket connection...");
                
                if (_authService == null)
                {
                    Console.WriteLine("HR Interview: WebSocket: Authentication service is null, cannot connect");
                    return;
                }

                currentUserId = _authService.GetUserId();
                if (string.IsNullOrEmpty(currentUserId))
                {
                    Console.WriteLine("HR Interview: WebSocket: User ID is null or empty, cannot connect");
                    return;
                }

                webSocket = new ClientWebSocket();
                webSocketCancellationToken = new CancellationTokenSource();

                var baseUrl = BackendSettings.BaseUrl.Replace("http://", "ws://").Replace("https://", "wss://");
                var uri = new Uri($"{baseUrl}/ws/proctor/{currentUserId}");
                Console.WriteLine($"WebSocket: Attempting to connect to {uri}");

                await webSocket.ConnectAsync(uri, webSocketCancellationToken.Token);
                isWebSocketConnected = true;
                Console.WriteLine("HR Interview: WebSocket connected successfully");
                
                _ = Task.Run(ReceiveWebSocketMessages, webSocketCancellationToken.Token);
            }
            catch (Exception ex)
            {
                isWebSocketConnected = false;
                Console.WriteLine($"HR Interview: WebSocket connection failed: {ex.Message}");
            }
        }

        private async Task ReceiveWebSocketMessages()
        {
            var buffer = new byte[4096];
            try
            {
                Console.WriteLine("HR Interview: WebSocket: Starting message receiver loop");
                
                while (webSocket.State == WebSocketState.Open && !webSocketCancellationToken.Token.IsCancellationRequested)
                {
                    var result = await webSocket.ReceiveAsync(new ArraySegment<byte>(buffer), webSocketCancellationToken.Token);
                    
                    if (result.MessageType == WebSocketMessageType.Text)
                    {
                        var message = Encoding.UTF8.GetString(buffer, 0, result.Count);
                        Console.WriteLine($"HR Interview: WebSocket: Received message: {message}");
                        await HandleWebSocketMessage(message);
                    }
                    else if (result.MessageType == WebSocketMessageType.Close)
                    {
                        Console.WriteLine("HR Interview: WebSocket: Received close message");
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"HR Interview: WebSocket: Error receiving messages: {ex.Message}");
            }
            finally
            {
                isWebSocketConnected = false;
                Console.WriteLine("HR Interview: WebSocket: Message receiver loop ended");
            }
        }

        private async Task HandleWebSocketMessage(string message)
        {
            try
            {
                Console.WriteLine($"HR Interview: WebSocket: Processing message: {message}");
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
                        
                        Console.WriteLine($"HR Interview: WebSocket: Violation detected: {violation}, count: {currentViolationCount}, round: {round}, total: {totalViolations}");
                        
                        await Dispatcher.InvokeAsync(() =>
                        {
                            ShowViolationWarning(violation, currentViolationCount, round, totalViolations);
                        });

                        if (currentViolationCount >= MAX_VIOLATIONS)
                        {
                            Console.WriteLine($"HR Interview: WebSocket: Maximum violations reached ({currentViolationCount})");
                            await Dispatcher.InvokeAsync(() =>
                            {
                                ShowTerminationWarning();
                                TerminateInterview();
                            });
                        }
                    }
                    else
                    {
                        // No violation detected
                        currentViolationCount = root.GetProperty("count").GetInt32();
                        var round = root.GetProperty("round").GetString();
                        var totalViolations = root.GetProperty("total_violations").GetInt32();
                        Console.WriteLine($"HR Interview: WebSocket: No violation, count: {currentViolationCount}, round: {round}, total: {totalViolations}");
                    }
                }
                else if (root.TryGetProperty("termination", out var terminationElement))
                {
                    var terminationMessage = terminationElement.GetString();
                    var round = root.GetProperty("round").GetString();
                    var count = root.GetProperty("count").GetInt32();
                    Console.WriteLine($"HR Interview: WebSocket: Termination message: {terminationMessage}, round: {round}, count: {count}");
                    await Dispatcher.InvokeAsync(() =>
                    {
                        ShowTerminationWarning(terminationMessage);
                        TerminateInterview();
                    });
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"HR Interview: WebSocket: Error handling message: {ex.Message}");
            }
        }

        private void ShowViolationWarning(string violation, int count, string round, int totalViolations)
        {
            MessageBox.Show($"⚠️ Proctoring Violation Detected!\n\nViolation: {violation}\nRound: {round}\nRound Count: {count}/{MAX_VIOLATIONS}\nTotal Violations: {totalViolations}\n\nPlease ensure you are following the interview guidelines.", 
                "Proctoring Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void ShowTerminationWarning(string message = null)
        {
            var warningMessage = message ?? "Your interview has been terminated due to multiple proctoring violations.";
            MessageBox.Show($"🚫 Interview Terminated!\n\n{warningMessage}\n\nPlease contact your administrator.", 
                "Interview Terminated", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        private void TerminateInterview()
        {
            try
            {
                Console.WriteLine("HR Interview: Terminating interview due to proctoring violations");
                
                // Close WebSocket connection
                CloseWebSocketConnection();
                
                // Stop all timers
                timer.Stop();
                recordingTimer.Stop();
                readingTimer.Stop();
                focusTimer.Stop();

                // Stop any ongoing recording
                StopRecording();

                // Clean up camera resources
                if (videoSource != null)
                {
                    if (videoSource.IsRunning)
                    {
                        videoSource.SignalToStop();
                        videoSource.WaitForStop();
                    }
                    videoSource = null;
                }

                // Show final message
                MessageBox.Show("Your interview has been terminated due to multiple proctoring violations. Please contact your administrator.", 
                    "Interview Terminated", MessageBoxButton.OK, MessageBoxImage.Error);

                // Close the application
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"HR Interview: Error terminating interview: {ex.Message}");
                Application.Current.Shutdown();
            }
        }

        private async void CloseWebSocketConnection()
        {
            try
            {
                if (webSocket != null && webSocket.State == WebSocketState.Open)
                {
                    await webSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Interview terminated", CancellationToken.None);
                }
                webSocketCancellationToken?.Cancel();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"HR Interview: Error closing WebSocket connection: {ex.Message}");
            }
        }

        private async Task SendFrameToWebSocket(Bitmap frame)
        {
            if (webSocket?.State != WebSocketState.Open)
            {
                Console.WriteLine("HR Interview: WebSocket not open, skipping frame");
                return;
            }

            try
            {
                using (var ms = new MemoryStream())
                {
                    frame.Save(ms, System.Drawing.Imaging.ImageFormat.Jpeg);
                    var imageBytes = ms.ToArray();
                    var base64String = Convert.ToBase64String(imageBytes);

                    var message = new { 
                        frame = base64String,
                        timestamp = DateTime.UtcNow.ToString("o"),
                        userId = currentUserId,
                        round = "round_3"  // HR interview is Round 3
                    };

                    var jsonMessage = JsonSerializer.Serialize(message);
                    var messageBytes = Encoding.UTF8.GetBytes(jsonMessage);

                    await webSocket.SendAsync(
                        new ArraySegment<byte>(messageBytes),
                        WebSocketMessageType.Text,
                        true,
                        webSocketCancellationToken.Token);
                    
                    Console.WriteLine("HR Interview: Frame sent successfully for round_3");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"HR Interview: Error sending frame: {ex.Message}");
                if (ex is WebSocketException)
                {
                    isWebSocketConnected = false;
                    Console.WriteLine("HR Interview: WebSocket connection lost");
                }
            }
        }

        private void StopCamera()
        {
            try
            {
                if (videoSource != null)
                {
                    if (videoSource.IsRunning)
                    {
                        videoSource.SignalToStop();
                        videoSource.WaitForStop();
                    }
                    videoSource.NewFrame -= VideoSource_NewFrame;
                    videoSource = null;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"HR Interview: Error stopping camera: {ex}");
            }
        }


    }
} 
