using System;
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
using TechnicalInterview111.Services;
using TechnicalInterview111.Config;
using System.Diagnostics;
using System.Windows.Input;
using HRInterview;
using System.Threading.Tasks;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace TechnicalInterview111
{
    [SupportedOSPlatform("windows")]
    public partial class InterviewPage : Window
    {
        private readonly string username;
        private readonly string userId; // Store the actual user ID (ObjectId)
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
        private List<TechnicalInterview111.Services.TechnicalInterviewService.QuestionData> questions;
        private int currentQuestionIndex;

        // Services
        // private readonly MongoDBService _mongoDBService;
        private readonly AuthenticationService _authService;
        private readonly TechnicalInterviewService _technicalInterviewService;
        // Remove the _accessToken field - we'll use the auth service directly

        // Keyboard hook for Alt+Tab blocking
        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
        private static IntPtr _hookID = IntPtr.Zero;
        private static LowLevelKeyboardProc _proc = HookCallback;
        private HwndSource _source;

        // Focus timer to ensure window stays on top
        private DispatcherTimer focusTimer;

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
        
        // Flag to allow closing when user is intentionally exiting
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

        public InterviewPage(string username, AuthenticationService authService = null)
        {
            InitializeComponent();
            this.username = username;

            // Initialize services
            // _mongoDBService = new MongoDBService();
            
            // Use the provided auth service, shared instance, or create a new one
            _authService = authService ?? AuthenticationService.SharedInstance;
            
            // Get the user ID from the authentication service
            this.userId = _authService?.GetUserId() ?? username;
            Console.WriteLine($"InterviewPage initialized with username: {username}, userId: {this.userId}");
            
            _technicalInterviewService = new TechnicalInterviewService(_authService);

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
                // Show loading message
                questionText.Text = "Loading questions from server...";
                questionNumberText.Text = "Please wait...";
                
                // Use the stored user ID
                if (string.IsNullOrEmpty(userId))
                {
                    MessageBox.Show("Failed to get user ID. Please try again.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                
                // Fetch questions from backend
                questions = await _technicalInterviewService.GetTechnicalQuestionsAsync(userId);
                
                if (questions != null && questions.Count > 0)
                {
                    currentQuestionIndex = 0;
                    UpdateQuestionDisplay();
                }
                else
                {
                    questionText.Text = "No questions available. Please contact support.";
                    questionNumberText.Text = "0 of 0";
                    startRecordingButton.IsEnabled = false;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error initializing questions: {ex.Message}");
                MessageBox.Show($"Failed to load questions: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                
                // Fallback to static questions if backend fails
                                questions = new List<TechnicalInterview111.Services.TechnicalInterviewService.QuestionData>
                {
                    new TechnicalInterview111.Services.TechnicalInterviewService.QuestionData { questionId = "fallback_1", question = "Tell me about yourself and your technical background." },
                    new TechnicalInterview111.Services.TechnicalInterviewService.QuestionData { questionId = "fallback_2", question = "Is Python a compiled language or an interpreted language?" },
                    new TechnicalInterview111.Services.TechnicalInterviewService.QuestionData { questionId = "fallback_3", question = "How are arguments passed by value or by reference in Python?" },
                    new TechnicalInterview111.Services.TechnicalInterviewService.QuestionData { questionId = "fallback_4", question = "How do you stay updated with the latest technology trends?" },
                    new TechnicalInterview111.Services.TechnicalInterviewService.QuestionData { questionId = "fallback_5", question = "What is List Comprehension? Give an Example." },
                    new TechnicalInterview111.Services.TechnicalInterviewService.QuestionData { questionId = "fallback_6", question = "What is the difference between a list and a tuple in Python?" }
                };
            currentQuestionIndex = 0;
            UpdateQuestionDisplay();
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
                MessageBox.Show($"Error starting recording: {ex.Message}", "Recording Error", MessageBoxButton.OK, MessageBoxImage.Error);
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
                // Show break page instead of directly proceeding to HR interview
                ShowTechnicalInterviewBreakPage();
            }
            else
            {
                UpdateQuestionDisplay();
            }
        }

        private void ShowTechnicalInterviewBreakPage()
        {
            try
            {
                // Show the break page
                var breakPage = new TechnicalInterviewBreakPage(userId, username, _authService, _technicalInterviewService);
                breakPage.Show();
                
                // Close the current interview page
                this.Close();
                    }
                    catch (Exception ex)
                    {
                Console.WriteLine($"Error showing technical interview break page: {ex.Message}");
                // Fallback to original behavior
                _ = ProceedToHRInterview();
            }
        }
        
        private async Task ProceedToHRInterview()
        {
            try
            {
                // Show confirmation message to user
                var result = MessageBox.Show(
                    "Technical interview completed! You will now proceed to the HR interview. Click OK to continue.",
                    "Technical Interview Complete",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                
                if (result == MessageBoxResult.OK)
                {
                    // Immediately show HR interview instruction page
                    // Pass the ObjectId instead of email to ensure HR interview uses ObjectId
                    var hrInstructionPage = new HRInterview.InstructionPage(userId);
                    hrInstructionPage.Show();
                    
                    // Close the technical interview window
                    this.Close();
                    
                    // Start background tasks for HR interview preparation
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            Console.WriteLine("Preparing HR interview in background...");
                            
                            // Use the shared authentication service for HR interview
                            var hrAuthService = HRInterview.Services.AuthenticationService.SharedInstance;
                            
                            // Copy tokens from technical interview to HR interview shared instance
                            hrAuthService.SetAccessToken(_authService.GetAccessToken());
                            hrAuthService.SetRefreshToken(_authService.GetRefreshToken());
                            
                            if (!string.IsNullOrEmpty(userId))
                            {
                                // Create HR interview service with authenticated service
                                var hrInterviewService = new HRInterview.Services.HRInterviewService(hrAuthService);
                                bool assigned = await hrInterviewService.AssignHRQuestionsAsync(userId);
                                if (assigned)
                                {
                                    Console.WriteLine("HR questions assigned successfully in background");
                                }
                                else
                                {
                                    Console.WriteLine("Failed to assign HR questions in background, but continuing...");
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"Error in background HR interview preparation: {ex.Message}");
                        }
                    });
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error proceeding to HR interview: {ex.Message}");
                // Still try to show HR instruction page even if there's an error
                try
                {
                    var hrInstructionPage = new HRInterview.InstructionPage(username);
                    hrInstructionPage.Show();
                    this.Close();
                }
                catch
                {
                    // If all else fails, just close the technical interview
                    this.Close();
                }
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
                    MessageBox.Show($"Error writing audio data: {ex.Message}", "Data Error", MessageBoxButton.OK, MessageBoxImage.Error);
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
                        MessageBox.Show("No audio was captured. Please check your microphone and try again.", 
                                      "No Audio Captured", MessageBoxButton.OK, MessageBoxImage.Warning);
                        recordingStatusText.Text = "No audio captured";
                        startRecordingButton.IsEnabled = true;
                        return;
                    }

                    // Upload to backend using the new audio upload endpoint
                    var timestamp = DateTime.Now.ToString("yyyyMMddHHmmss");
                    var randomString = Guid.NewGuid().ToString("N").Substring(0, 8); // 8-char unique string
                    var fileName = $"{username}_Q{currentQuestionIndex + 1}_{timestamp}_{randomString}.mp3";
                    
                    // Get the current question ID
                    var currentQuestion = questions[currentQuestionIndex];
                    var questionId = currentQuestion.questionId;
                    
                    Console.WriteLine($"Processing question {currentQuestionIndex + 1} of {questions.Count}");
                    Console.WriteLine($"Question ID: {questionId}");
                    Console.WriteLine($"Question text: {currentQuestion.question}");
                    
                    // Use the stored user ID for backend
                    if (string.IsNullOrEmpty(userId))
                    {
                        MessageBox.Show("Failed to get user ID for audio upload. Please try again.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                        recordingStatusText.Text = "Upload failed";
                        startRecordingButton.IsEnabled = true;
                        return;
                    }
                    
                    // Upload audio to backend
                    try
                    {
                        var audioUrl = await _technicalInterviewService.UploadAudioAnswerAsync(userId, questionId, mp3Bytes, fileName);
                        Console.WriteLine($"Audio uploaded successfully to backend. URL: {audioUrl}");

                    // Update UI - no success message shown to user
                    statusText.Text = "";
                    recordingStatusText.Text = "";
                    startRecordingButton.Visibility = Visibility.Collapsed;
                    }
                    catch (Exception uploadEx)
                    {
                        // Show detailed error information in MessageBox
                        var errorMessage = $"Audio Upload Failed!\n\n" +
                                         $"Error: {uploadEx.Message}\n\n" +
                                         $"Details:\n" +
                                         $"• User ID: {userId}\n" +
                                         $"• Question ID: {questionId}\n" +
                                         $"• File Name: {fileName}\n" +
                                         $"• Audio Size: {mp3Bytes.Length} bytes\n" +
                                         $"• Question: {currentQuestion.question}\n\n" +
                                         $"Please check the backend logs for more details.";

                        MessageBox.Show(errorMessage, "Audio Upload Error", MessageBoxButton.OK, MessageBoxImage.Error);
                        
                        recordingStatusText.Text = "Upload failed - check error message";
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
                Console.WriteLine("InterviewPage_Loaded: Starting initialization...");
                
                // Initialize WebSocket connection first
                await InitializeWebSocketConnection();
                
                // Wait a moment for WebSocket to be ready
                await Task.Delay(1000);
                
                if (isWebSocketConnected && webSocket?.State == WebSocketState.Open)
                {
                    Console.WriteLine("InterviewPage_Loaded: WebSocket is ready!");
                }
                else
                {
                    Console.WriteLine("InterviewPage_Loaded: WebSocket not ready, but proceeding with camera initialization");
                }
                
                Console.WriteLine("InterviewPage_Loaded: Initializing camera...");
                InitializeCamera();
                
                // Set up keyboard hook for Alt+Tab blocking
                HookKeyboard();
                
                // Start the focus timer to ensure window stays on top
                focusTimer.Start();
                
                // Start the main timer after camera is initialized
                timer.Start();

                // Ensure End Interview button is always accessible
                EnsureEndInterviewButtonAccessible();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error initializing camera: {ex.Message}\nPlease restart the application.", 
                              "Camera Error", MessageBoxButton.OK, MessageBoxImage.Error);
                this.Close();
            }
        }

        private void EnsureEndInterviewButtonAccessible()
        {
            try
            {
                // Ensure the End Interview button is always enabled and visible
                if (endInterviewButton != null)
                {
                    endInterviewButton.IsEnabled = true;
                    endInterviewButton.Visibility = Visibility.Visible;
                    
                    // Set up a timer to periodically ensure the button is accessible
                    var buttonCheckTimer = new DispatcherTimer();
                    buttonCheckTimer.Interval = TimeSpan.FromSeconds(5); // Check every 5 seconds
                    buttonCheckTimer.Tick += (s, args) =>
                    {
                        try
                        {
                            if (endInterviewButton != null)
                            {
                                endInterviewButton.IsEnabled = true;
                                endInterviewButton.Visibility = Visibility.Visible;
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"Error ensuring end interview button accessibility: {ex.Message}");
                        }
                    };
                    buttonCheckTimer.Start();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in EnsureEndInterviewButtonAccessible: {ex.Message}");
            }
        }

        private void InitializeCamera()
        {
            try
            {
                Console.WriteLine("InitializeCamera: Starting camera initialization...");
                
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
                Console.WriteLine($"InitializeCamera: Found {videoDevices.Count} video devices");
                
                if (videoDevices.Count > 0)
                {
                    Console.WriteLine($"InitializeCamera: Using device: {videoDevices[0].Name}");
                    videoSource = new VideoCaptureDevice(videoDevices[0].MonikerString);
                    videoSource.NewFrame += VideoSource_NewFrame;
                    videoSource.Start();
                    Console.WriteLine("InitializeCamera: Video source started successfully");
                }
                else
                {
                    throw new Exception("No camera devices found.");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"InitializeCamera: Error: {ex.Message}");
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
                MessageBox.Show($"Error in NewFrame event: {ex}", "Frame Error", MessageBoxButton.OK, MessageBoxImage.Error);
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
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                {
                        ShowTechnicalInterviewBreakPage();
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Error showing technical interview break page: {ex.Message}");
                        // Fallback to original behavior
                        _ = ProceedToHRInterview();
                    }
                }), DispatcherPriority.ApplicationIdle);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error ending interview: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void InterviewPage_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            try
            {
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
                
                // Stop camera
                StopCamera();
                
                // Close WebSocket connection
                CloseWebSocketConnection();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error during cleanup: {ex}", "Cleanup Error", MessageBoxButton.OK, MessageBoxImage.Error);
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

            // Allow Ctrl+Q as emergency exit shortcut
            if (e.Key == System.Windows.Input.Key.Q && e.KeyboardDevice.Modifiers == System.Windows.Input.ModifierKeys.Control)
            {
                e.Handled = true;
                EndInterview_Click(null, null);
            }
        }

        private async void EndInterview_Click(object sender, RoutedEventArgs e)
        {
            // Log the button click for debugging
            Console.WriteLine("End Interview button clicked");
            
            try
            {
                // Immediately stop all timers to prevent interference
                timer?.Stop();
                recordingTimer?.Stop();
                readingTimer?.Stop();
                focusTimer?.Stop();

                // Temporarily remove keyboard hook to ensure button works
                if (_hookID != IntPtr.Zero)
                {
                    UnhookWindowsHookEx(_hookID);
                    _hookID = IntPtr.Zero;
                }

                // Stop any ongoing recording
                if (isRecording)
                {
                    StopRecording();
                }

                // Show confirmation dialog
                var result = MessageBox.Show(
                    "Are you sure you want to end the interview?\n\n" +
                    "⚠️ This will close the application completely.\n" +
                    "Any unsaved recordings will be lost.\n\n" +
                    "Do you want to continue?",
                    "Confirm End Interview",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (result == MessageBoxResult.Yes)
                {
                    Console.WriteLine("User confirmed ending interview");
                    
                    // Set exit flag to allow window closing
                    _isExiting = true;
                    
                    // Clean up camera resources immediately
                    if (videoSource != null)
                    {
                        try
                        {
                            if (videoSource.IsRunning)
                            {
                                videoSource.SignalToStop();
                                videoSource.WaitForStop();
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"Error stopping camera: {ex.Message}");
                        }
                        finally
                        {
                            videoSource = null;
                        }
                    }

                    // Clean up audio resources immediately
                    try
                    {
                        if (waveIn != null)
                        {
                            waveIn.StopRecording();
                            waveIn.Dispose();
                            waveIn = null;
                        }

                        if (mp3Writer != null)
                        {
                            mp3Writer.Dispose();
                            mp3Writer = null;
                        }

                        if (mp3Stream != null)
                        {
                            mp3Stream.Dispose();
                            mp3Stream = null;
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Error cleaning up audio resources: {ex.Message}");
                    }

                    // Show exit message (non-blocking)
                    try
                    {
                        Dispatcher.BeginInvoke(() =>
                        {
                            MessageBox.Show(
                                "You have successfully ended the interview.\n\n" +
                                "Thank you for participating!",
                                "Interview Ended",
                                MessageBoxButton.OK,
                                MessageBoxImage.Information);
                        });
                    }
                    catch (Exception msgEx)
                    {
                        Console.WriteLine($"Error showing exit message: {msgEx.Message}");
                    }

                    Console.WriteLine("About to exit application...");
                    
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
                    
                    // TERMINATE PARENT SAFEEXAMBROWSER PROCESS - NUCLEAR OPTION
                    try
                    {
                        Console.WriteLine("DEBUG: NUCLEAR OPTION - Terminating ALL SafeExamBrowser related processes...");
                        
                        // Method 1: Kill all processes with similar names using taskkill
                        string[] processNames = { "SafeExamBrowser", "SafeExamBrowser.exe", "SafeExam", "ExamBrowser" };
                        foreach (string processName in processNames)
                        {
                            try
                            {
                                Console.WriteLine($"DEBUG: Attempting to kill process: {processName}");
                                var startInfo = new ProcessStartInfo
                                {
                                    FileName = "taskkill",
                                    Arguments = $"/F /IM {processName}",
                                    UseShellExecute = false,
                                    CreateNoWindow = true
                                };
                                var process = Process.Start(startInfo);
                                if (process != null)
                                {
                                    process.WaitForExit(3000);
                                    Console.WriteLine($"DEBUG: taskkill {processName} completed with exit code: {process.ExitCode}");
                                }
                            }
                            catch (Exception ex)
                            {
                                Console.WriteLine($"DEBUG: Error killing {processName}: {ex.Message}");
                            }
                        }
                        
                        // Method 2: Use PowerShell to find and kill ALL related processes
                        try
                        {
                            Console.WriteLine("DEBUG: Using PowerShell to kill ALL related processes...");
                            var psStartInfo = new ProcessStartInfo
                            {
                                FileName = "powershell",
                                Arguments = "-Command \"Get-Process | Where-Object {$_.ProcessName -like '*Safe*' -or $_.ProcessName -like '*Exam*' -or $_.ProcessName -like '*Browser*' -or $_.ProcessName -like '*Login*' -or $_.ProcessName -like '*Main*'} | Stop-Process -Force\"",
                                UseShellExecute = false,
                                CreateNoWindow = true
                            };
                            var psProcess = Process.Start(psStartInfo);
                            if (psProcess != null)
                            {
                                psProcess.WaitForExit(5000);
                                Console.WriteLine($"DEBUG: PowerShell completed with exit code: {psProcess.ExitCode}");
                            }
                        }
                        catch (Exception psEx)
                        {
                            Console.WriteLine($"DEBUG: PowerShell error: {psEx.Message}");
                        }
                        
                        // Method 3: Use WMIC to terminate processes by name pattern
                        try
                        {
                            Console.WriteLine("DEBUG: Using WMIC to terminate processes...");
                            var wmicStartInfo = new ProcessStartInfo
                            {
                                FileName = "wmic",
                                Arguments = "process where \"name like '%Safe%' or name like '%Exam%' or name like '%Browser%' or name like '%Login%' or name like '%Main%'\" call terminate",
                                UseShellExecute = false,
                                CreateNoWindow = true
                            };
                            var wmicProcess = Process.Start(wmicStartInfo);
                            if (wmicProcess != null)
                            {
                                wmicProcess.WaitForExit(5000);
                                Console.WriteLine($"DEBUG: WMIC completed with exit code: {wmicProcess.ExitCode}");
                            }
                        }
                        catch (Exception wmicEx)
                        {
                            Console.WriteLine($"DEBUG: WMIC error: {wmicEx.Message}");
                        }
                        
                        // Method 4: Force kill by process ID if we can find them
                        try
                        {
                            Console.WriteLine("DEBUG: Force killing processes by ID...");
                            var allProcesses = Process.GetProcesses();
                            foreach (var process in allProcesses)
                            {
                                try
                                {
                                    if (!process.HasExited)
                                    {
                                        var processName = process.ProcessName.ToLower();
                                        var windowTitle = process.MainWindowTitle.ToLower();
                                        
                                        if (processName.Contains("safe") || 
                                            processName.Contains("exam") || 
                                            processName.Contains("browser") ||
                                            processName.Contains("login") ||
                                            processName.Contains("main") ||
                                            windowTitle.Contains("safe") ||
                                            windowTitle.Contains("exam") ||
                                            windowTitle.Contains("browser") ||
                                            windowTitle.Contains("login") ||
                                            windowTitle.Contains("main"))
                                        {
                                            // Don't kill ourselves
                                            if (process.Id != Process.GetCurrentProcess().Id)
                                            {
                                                Console.WriteLine($"DEBUG: Force killing process: {process.ProcessName} (ID: {process.Id}) with title: {process.MainWindowTitle}");
                                                process.Kill();
                                                Console.WriteLine($"DEBUG: Successfully killed process: {process.ProcessName}");
                                            }
                                        }
                                    }
                                }
                                catch (Exception killEx)
                                {
                                    Console.WriteLine($"DEBUG: Error killing process: {killEx.Message}");
                                }
                            }
                        }
                        catch (Exception forceEx)
                        {
                            Console.WriteLine($"DEBUG: Force kill error: {forceEx.Message}");
                        }
                        
                        // Method 5: Final nuclear option - kill ALL processes except system ones
                        try
                        {
                            Console.WriteLine("DEBUG: FINAL NUCLEAR OPTION - Killing all non-system processes...");
                            var startInfo = new ProcessStartInfo
                            {
                                FileName = "cmd",
                                Arguments = "/C taskkill /F /FI \"IMAGENAME ne explorer.exe\" /FI \"IMAGENAME ne svchost.exe\" /FI \"IMAGENAME ne winlogon.exe\" /FI \"IMAGENAME ne services.exe\" /FI \"IMAGENAME ne lsass.exe\" /FI \"IMAGENAME ne csrss.exe\" /FI \"IMAGENAME ne smss.exe\" /FI \"IMAGENAME ne System\" /FI \"IMAGENAME ne System Idle Process\"",
                                UseShellExecute = false,
                                CreateNoWindow = true
                            };
                            var cmdProcess = Process.Start(startInfo);
                            if (cmdProcess != null)
                            {
                                cmdProcess.WaitForExit(5000);
                                Console.WriteLine($"DEBUG: Final nuclear option completed with exit code: {cmdProcess.ExitCode}");
                            }
                        }
                        catch (Exception nuclearEx)
                        {
                            Console.WriteLine($"DEBUG: Nuclear option error: {nuclearEx.Message}");
                        }
                        
                    }
                    catch (Exception parentEx)
                    {
                        Console.WriteLine($"DEBUG: Error in nuclear process termination: {parentEx.Message}");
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
                else
                {
                    Console.WriteLine("User cancelled ending interview");
                    // Restart timers and keyboard hook if user cancels
                    try
                    {
                        timer?.Start();
                        focusTimer?.Start();
                        HookKeyboard();
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Error restarting timers: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in End Interview: {ex.Message}");
                MessageBox.Show($"Error in End Interview: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                
                // Try to restart timers even if there was an error
                try
                {
                    timer?.Start();
                    focusTimer?.Start();
                    HookKeyboard();
                }
                catch
                {
                    // If all else fails, force exit
                    Environment.Exit(0);
                }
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
                "⏰ 7. The interview will automatically end after 1 minute\n\n" +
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
                MessageBox.Show("Failed to set up keyboard hook. Some keyboard shortcuts may not be blocked.", 
                               "Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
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
                MessageBox.Show($"Error setting up keyboard hook: {ex.Message}", 
                               "Error", MessageBoxButton.OK, MessageBoxImage.Error);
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
                // Only adjust focus if window is not already active and focused
                if (!this.IsActive || !this.IsFocused)
                {
                    // Use Dispatcher to ensure UI thread safety
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            if (!this.IsActive)
                            {
                                this.Activate();
                            }
                            
                            if (!this.Topmost)
                            {
                                this.Topmost = true;
                            }
                            
                            // Only force focus if not already focused
                            if (!this.IsFocused)
                            {
                                this.Focus();
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"Focus adjustment error: {ex.Message}");
                        }
                    }), DispatcherPriority.Background);
                }
            }
            catch (Exception ex)
            {
                // Silently handle any focus errors
                Console.WriteLine($"Focus error: {ex.Message}");
            }
        }

        // WebSocket connection methods
        private async Task InitializeWebSocketConnection()
        {
            try
            {
                Console.WriteLine("Initializing WebSocket connection...");
                
                if (_authService == null)
                {
                    Console.WriteLine("WebSocket: Authentication service is null, cannot connect");
                    return;
                }

                currentUserId = _authService.GetUserId();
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
                Console.WriteLine("WebSocket connected successfully");
                
                _ = Task.Run(ReceiveWebSocketMessages, webSocketCancellationToken.Token);
            }
            catch (Exception ex)
            {
                isWebSocketConnected = false;
                Console.WriteLine($"WebSocket connection failed: {ex.Message}");
            }
        }

        private async Task ReceiveWebSocketMessages()
        {
            var buffer = new byte[4096];
            try
            {
                Console.WriteLine("WebSocket: Starting message receiver loop");
                
                while (webSocket.State == WebSocketState.Open && !webSocketCancellationToken.Token.IsCancellationRequested)
                {
                    var result = await webSocket.ReceiveAsync(new ArraySegment<byte>(buffer), webSocketCancellationToken.Token);
                    
                    if (result.MessageType == WebSocketMessageType.Text)
                    {
                        var message = Encoding.UTF8.GetString(buffer, 0, result.Count);
                        Console.WriteLine($"WebSocket: Received message: {message}");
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
                Console.WriteLine("WebSocket: Message receiver loop ended");
            }
        }

        private async Task HandleWebSocketMessage(string message)
        {
            try
            {
                Console.WriteLine($"Technical Interview WebSocket: Processing message: {message}");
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
                        
                        Console.WriteLine($"Technical Interview WebSocket: Violation detected: {violation}, count: {currentViolationCount}, round: {round}, total: {totalViolations}");
                        
                        await Dispatcher.InvokeAsync(() =>
                        {
                            ShowViolationWarning(violation, currentViolationCount, round, totalViolations);
                        });

                        if (currentViolationCount >= MAX_VIOLATIONS)
                        {
                            Console.WriteLine($"Technical Interview WebSocket: Maximum violations reached ({currentViolationCount})");
                            await Dispatcher.InvokeAsync(() =>
                            {
                                ShowTerminationWarning();
                                TerminateInterview();
                            });
                        }
                    }
                    else
                    {
                        var count = root.GetProperty("count").GetInt32();
                        var round = root.GetProperty("round").GetString();
                        var totalViolations = root.GetProperty("total_violations").GetInt32();
                        Console.WriteLine($"Technical Interview WebSocket: No violation in message, count: {count}, round: {round}, total: {totalViolations}");
                    }
                }
                else if (root.TryGetProperty("termination", out var terminationElement))
                {
                    var terminationMessage = terminationElement.GetString();
                    var round = root.GetProperty("round").GetString();
                    var count = root.GetProperty("count").GetInt32();
                    Console.WriteLine($"Technical Interview WebSocket: Termination message received: {terminationMessage}, round: {round}, count: {count}");
                    await Dispatcher.InvokeAsync(() =>
                    {
                        ShowTerminationWarning(terminationMessage);
                        TerminateInterview();
                    });
                }
                else
                {
                    Console.WriteLine($"Technical Interview WebSocket: Unknown message format: {message}");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Technical Interview WebSocket: Error handling message: {ex.Message}");
            }
        }

        private void ShowViolationWarning(string violation, int count, string round, int totalViolations)
        {
            var message = $"Proctoring Violation Detected!\n\nViolation: {violation}\nRound: {round}\nRound Count: {count}/{MAX_VIOLATIONS}\nTotal Violations: {totalViolations}\n\nPlease return to proper exam position.";
            MessageBox.Show(message, "Proctoring Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void ShowTerminationWarning(string message = null)
        {
            var terminationMessage = message ?? "Maximum violations reached. Interview terminated.";
            MessageBox.Show(terminationMessage, "Interview Terminated", MessageBoxButton.OK, MessageBoxImage.Error);
        }

        private void TerminateInterview()
        {
            try
            {
                // Stop all timers
                timer.Stop();
                recordingTimer.Stop();
                readingTimer.Stop();
                focusTimer.Stop();

                // Stop any ongoing recording
                StopRecording();

                // Stop the camera
                StopCamera();

                // Close websocket connection
                CloseWebSocketConnection();

                // Show final message
                MessageBox.Show("Your interview has been terminated due to multiple proctoring violations. Please contact your administrator.", 
                    "Interview Terminated", MessageBoxButton.OK, MessageBoxImage.Error);

                // Close the application
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error terminating interview: {ex.Message}");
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
                Console.WriteLine($"Error closing WebSocket connection: {ex.Message}");
            }
        }

        private async Task SendFrameToWebSocket(Bitmap frame)
        {
            if (webSocket?.State != WebSocketState.Open)
            {
                Console.WriteLine("WebSocket not open, skipping frame");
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
                        round = "round_2"  // Technical interview is Round 2
                    };

                    var jsonMessage = JsonSerializer.Serialize(message);
                    var messageBytes = Encoding.UTF8.GetBytes(jsonMessage);

                    await webSocket.SendAsync(
                        new ArraySegment<byte>(messageBytes),
                        WebSocketMessageType.Text,
                        true,
                        webSocketCancellationToken.Token);
                    
                    Console.WriteLine("Technical Interview: Frame sent successfully for round_2");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error sending frame: {ex.Message}");
                if (ex is WebSocketException)
                {
                    isWebSocketConnected = false;
                    Console.WriteLine("WebSocket connection lost");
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
                Console.WriteLine($"Error stopping camera: {ex}");
            }
        }


    }
} 
