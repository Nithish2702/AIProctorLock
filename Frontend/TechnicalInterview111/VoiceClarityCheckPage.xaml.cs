using System;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Controls;
using NAudio.Wave;
using NAudio.Lame;
using System.IO;
using System.Windows.Input;
using TechnicalInterview111.Services;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace TechnicalInterview111
{
    public partial class VoiceClarityCheckPage : Window
    {
        private readonly string username;
        private readonly AuthenticationService _authService;
        private readonly VoiceCheckingService _voiceCheckingService;
        private WaveInEvent waveIn;
        private MemoryStream mp3Stream;
        private LameMP3FileWriter mp3Writer;
        private bool isRecording;
        private DispatcherTimer recordingTimer;
        private int currentRecordingSeconds;
        private const int RECORDING_DURATION_SECONDS = 20;
        private bool voiceCheckPassed = false;
        
        // Playback related fields
        private WaveOut waveOut;
        private Mp3FileReader mp3Reader;
        private DispatcherTimer playbackTimer;
        private bool isPlaying = false;

        // Sample sentences for voice clarity check
        private readonly string[] sampleSentences = {
            "Good morning, I am excited to participate in this technical interview. I will demonstrate my skills and knowledge through clear communication.",
        };

        public VoiceClarityCheckPage(string username, AuthenticationService authService = null)
        {
            InitializeComponent();
            this.username = username;
            this._authService = authService ?? AuthenticationService.SharedInstance;
            this._voiceCheckingService = new VoiceCheckingService(_authService);
            
            // Set up debug output capture
            AppendDebugMessage("VoiceClarityCheckPage initialized");
            AppendDebugMessage($"Username: {username}");
            AppendDebugMessage($"Auth service is null: {_authService == null}");
            if (_authService != null)
            {
                AppendDebugMessage($"Auth service is authenticated: {_authService.IsAuthenticated()}");
                AppendDebugMessage($"User ID from auth service: {_authService.GetUserId()}");
            }
            
            // Set up recording timer
            recordingTimer = new DispatcherTimer();
            recordingTimer.Interval = TimeSpan.FromSeconds(1);
            recordingTimer.Tick += RecordingTimer_Tick;

            // Set up playback timer
            playbackTimer = new DispatcherTimer();
            playbackTimer.Interval = TimeSpan.FromMilliseconds(100); // Update more frequently for smooth progress
            playbackTimer.Tick += PlaybackTimer_Tick;

            // Set up window properties for full-screen exam mode
            this.Loaded += VoiceClarityCheckPage_Loaded;
            this.Closing += VoiceClarityCheckPage_Closing;
            this.KeyDown += VoiceClarityCheckPage_KeyDown;
            this.PreviewKeyDown += VoiceClarityCheckPage_PreviewKeyDown;
            this.Topmost = true;
            this.WindowState = WindowState.Maximized;
            this.WindowStyle = WindowStyle.None;
            this.ResizeMode = ResizeMode.NoResize;

            // Set a random sample sentence
            SetRandomSampleSentence();
        }

        private void SetRandomSampleSentence()
        {
            Random random = new Random();
            int index = random.Next(sampleSentences.Length);
            SampleSentenceText.Text = sampleSentences[index];
        }

        private void VoiceClarityCheckPage_Loaded(object sender, RoutedEventArgs e)
        {
            // Initialize UI state
            UpdateUIState(RecordingState.Ready);
            
            // Initialize progress bar
            RecordingProgress.Maximum = RECORDING_DURATION_SECONDS;
            RecordingProgress.Value = 0;
            
            // Start a timer to periodically check button states (for debugging)
            var debugTimer = new DispatcherTimer();
            debugTimer.Interval = TimeSpan.FromSeconds(2);
            debugTimer.Tick += (s, args) =>
            {
                if (PlaybackBorder.Visibility == Visibility.Visible)
                {
                    LogButtonStates();
                }
            };
            debugTimer.Start();
        }

        private void CleanupResources()
        {
            // Stop and cleanup recording resources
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

            // Stop and cleanup playback resources
            StopPlayback();

            // Clear memory stream
            if (mp3Stream != null)
            {
                mp3Stream.Dispose();
                mp3Stream = null;
            }

            // Don't dispose the voice checking service here as it might be needed again
            // _voiceCheckingService?.Dispose();
        }

        private void VoiceClarityCheckPage_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            // Prevent accidental closing during voice check
            if (!voiceCheckPassed)
            {
                e.Cancel = true;
                MessageBox.Show("Please complete the voice clarity check before proceeding.", 
                              "Voice Check Required", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Clean up all resources
            CleanupResources();
            
            // Dispose the voice checking service when the window is actually closing
            _voiceCheckingService?.Dispose();
        }

        private void VoiceClarityCheckPage_KeyDown(object sender, KeyEventArgs e)
        {
            // Disable PrintScreen
            if (e.Key == Key.PrintScreen)
            {
                e.Handled = true;
            }

            // Disable Alt+Tab
            if (e.SystemKey == Key.Tab)
            {
                e.Handled = true;
            }

            // Disable Escape key
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
            }
        }

        private void VoiceClarityCheckPage_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Block common shortcuts
            if (
                (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control ||
                (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt ||
                (Keyboard.Modifiers & ModifierKeys.Windows) == ModifierKeys.Windows
            )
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

        private void StartRecording_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Cleanup any existing resources
                CleanupResources();

                // Initialize audio capture
                waveIn = new WaveInEvent();
                waveIn.WaveFormat = new WaveFormat(44100, 1); // 44.1kHz, mono
                waveIn.DataAvailable += WaveIn_DataAvailable;
                waveIn.RecordingStopped += WaveIn_RecordingStopped;

                // Initialize MP3 recording in memory with better error handling
                mp3Stream = new MemoryStream();
                try
                {
                    mp3Writer = new LameMP3FileWriter(mp3Stream, waveIn.WaveFormat, 128);
                }
                catch (DllNotFoundException dllEx)
                {
                    MessageBox.Show($"MP3 encoding library not found. Please ensure libmp3lame.64.dll is available.\n\nError: {dllEx.Message}", 
                                  "Missing Dependency", MessageBoxButton.OK, MessageBoxImage.Error);
                    UpdateUIState(RecordingState.Ready);
                    return;
                }
                catch (BadImageFormatException badImageEx)
                {
                    MessageBox.Show($"MP3 encoding library is incompatible with your system architecture.\n\nError: {badImageEx.Message}", 
                                  "Incompatible Library", MessageBoxButton.OK, MessageBoxImage.Error);
                    UpdateUIState(RecordingState.Ready);
                    return;
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Error initializing MP3 encoder: {ex.Message}", 
                                  "MP3 Encoder Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    UpdateUIState(RecordingState.Ready);
                    return;
                }

                // Start recording
                waveIn.StartRecording();
                isRecording = true;

                // Update UI
                UpdateUIState(RecordingState.Recording);
                currentRecordingSeconds = 0;
                recordingTimer.Start();
            }
            catch (Exception ex)
            {
                string errorMessage = ex.Message;
                if (ex.InnerException != null)
                {
                    errorMessage += $"\n\nInner Exception: {ex.InnerException.Message}";
                }
                MessageBox.Show($"Error starting recording: {errorMessage}", "Recording Error", MessageBoxButton.OK, MessageBoxImage.Error);
                UpdateUIState(RecordingState.Ready);
            }
        }

        private void StopRecording_Click(object sender, RoutedEventArgs e)
        {
            StopRecording();
        }

        private void StopRecording()
        {
            if (isRecording && waveIn != null)
            {
                waveIn.StopRecording();
                isRecording = false;
                recordingTimer.Stop();
                UpdateUIState(RecordingState.Processing);
            }
        }

        private void RecordingTimer_Tick(object sender, EventArgs e)
        {
            currentRecordingSeconds++;
            UpdateProgressBar();

            if (currentRecordingSeconds >= RECORDING_DURATION_SECONDS)
            {
                StopRecording();
            }
        }

        private void UpdateProgressBar()
        {
            RecordingProgress.Value = currentRecordingSeconds;
            RecordingTimeText.Text = $"{currentRecordingSeconds}:00 / {RECORDING_DURATION_SECONDS}:00";
        }

        private void WaveIn_DataAvailable(object sender, WaveInEventArgs e)
        {
            if (mp3Writer != null)
            {
                mp3Writer.Write(e.Buffer, 0, e.BytesRecorded);
            }
        }

        private async void WaveIn_RecordingStopped(object sender, StoppedEventArgs e)
        {
            try
            {
                // Finalize MP3 recording
                if (mp3Writer != null)
                {
                    mp3Writer.Flush();
                    mp3Writer.Dispose();
                    mp3Writer = null;
                }

                // Reset stream position
                if (mp3Stream != null)
                {
                    mp3Stream.Position = 0;
                }

                // Ensure all UI updates happen on the UI thread
                Dispatcher.Invoke(() =>
                {
                    // Show playback controls
                    PlaybackBorder.Visibility = Visibility.Visible;
                    PlayButton.IsEnabled = true;
                    StopPlaybackButton.IsEnabled = false;
                    PlaybackProgress.Value = 0;
                    PlaybackTimeText.Text = "0:00 / 0:20";
                    
                    // Update UI state after setting visibility
                    UpdateUIState(RecordingState.Review);
                });
            }
            catch (Exception ex)
            {
                Dispatcher.Invoke(() =>
                {
                    MessageBox.Show($"Error processing recording: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    UpdateUIState(RecordingState.Ready);
                });
            }
        }

        private async Task PerformVoiceClarityCheck()
        {
            try
            {
                AppendDebugMessage("=== Starting Voice Clarity Check ===");
                
                if (mp3Stream == null || mp3Stream.Length == 0)
                {
                    throw new InvalidOperationException("No audio recording available for voice check.");
                }

                AppendDebugMessage($"Audio stream length: {mp3Stream.Length} bytes");

                // Reset stream position for reading
                mp3Stream.Position = 0;

                AppendDebugMessage("Calling voice checking API...");
                // Call the voice checking API
                var response = await _voiceCheckingService.CheckVoiceFromAudioAsync(mp3Stream, "voice_check.mp3");

                // Determine if the voice check passed based on the acceptability
                voiceCheckPassed = response.is_acceptable;

                // Update UI based on result
                if (voiceCheckPassed)
                {
                    ShowSuccessResult(response);
                }
                else
                {
                    ShowFailureResult(response);
                }
            }
            catch (Exception ex)
            {
                string errorMessage = $"Error performing voice clarity check: {ex.Message}";
                AppendDebugMessage(errorMessage);
                Console.WriteLine(errorMessage);
                
                if (ex.InnerException != null)
                {
                    string innerError = $"Inner Exception: {ex.InnerException.Message}";
                    AppendDebugMessage(innerError);
                    Console.WriteLine(innerError);
                }
                
                MessageBox.Show($"Error performing voice clarity check: {ex.Message}", 
                              "Voice Check Error", MessageBoxButton.OK, MessageBoxImage.Error);
                
                // Show failure result with generic message
                ShowFailureResult(null);
            }
        }

        private void ShowSuccessResult(VoiceCheckingService.VoiceCheckResponse response = null)
        {
            ResultBorder.Visibility = Visibility.Visible;
            ResultBorder.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(240, 253, 244)); // Light green
            ResultBorder.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(34, 197, 94)); // Success color
            
            ResultIcon.Text = "✓";
            ResultIcon.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(34, 197, 94)); // Success color
            ResultText.Text = "Voice Clarity Check Passed!";
            ResultText.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(22, 163, 74)); // Dark green
            
            // Use API response details if available, otherwise use default
            string detailsText = "Your voice clarity check passed! You can now proceed to the interview.";
            if (response != null)
            {
                detailsText += $"\n\nAccuracy: {response.accuracy_percentage:F1}%";
                detailsText += $"\nSimilarity Score: {response.similarity_score:F2}";
                if (response.details != null && response.details.ContainsKey("analysis"))
                {
                    detailsText += $"\n\nAnalysis: {response.details["analysis"]}";
                }
            }
            ResultDetailsText.Text = detailsText;

            ContinueButton.IsEnabled = true;
            RetryButton.Visibility = Visibility.Collapsed;
            
            UpdateUIState(RecordingState.Success);
        }

        private void ShowFailureResult(VoiceCheckingService.VoiceCheckResponse response = null)
        {
            ResultBorder.Visibility = Visibility.Visible;
            ResultBorder.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(254, 242, 242)); // Light red
            ResultBorder.BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(239, 68, 68)); // Error color
            
            ResultIcon.Text = "✗";
            ResultIcon.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(239, 68, 68)); // Error color
            ResultText.Text = "Voice Clarity Check Failed";
            ResultText.Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(185, 28, 28)); // Dark red
            
            // Use API response details if available, otherwise use default
            string detailsText = "Please check your microphone and try again. Ensure you're in a quiet environment.";
            if (response != null)
            {
                detailsText += $"\n\nAccuracy: {response.accuracy_percentage:F1}%";
                detailsText += $"\nSimilarity Score: {response.similarity_score:F2}";
                if (response.details != null && response.details.ContainsKey("analysis"))
                {
                    detailsText += $"\n\nAnalysis: {response.details["analysis"]}";
                }
                if (response.details != null && response.details.ContainsKey("missing_words"))
                {
                    var missingWords = response.details["missing_words"] as List<object>;
                    if (missingWords != null && missingWords.Count > 0)
                    {
                        detailsText += $"\n\nMissing words: {string.Join(", ", missingWords)}";
                    }
                }
            }
            ResultDetailsText.Text = detailsText;

            ContinueButton.IsEnabled = false;
            RetryButton.Visibility = Visibility.Visible;
            
            UpdateUIState(RecordingState.Failed);
        }

        private void UpdateUIState(RecordingState state)
        {
            Console.WriteLine($"UpdateUIState called with state: {state}");
            
            switch (state)
            {
                case RecordingState.Ready:
                    StatusText.Text = "Ready to record";
                    StatusDetailsText.Text = "Click 'Start Recording' when you're ready to begin";
                    StartRecordingButton.IsEnabled = true;
                    StopRecordingButton.IsEnabled = false;
                    RecordingProgress.Value = 0;
                    RecordingTimeText.Text = "0:00 / 0:20";
                    ResultBorder.Visibility = Visibility.Collapsed;
                    PlaybackBorder.Visibility = Visibility.Collapsed;
                    Console.WriteLine("Set PlaybackBorder to Collapsed for Ready state");
                    break;

                case RecordingState.Recording:
                    StatusText.Text = "Recording in progress...";
                    StatusDetailsText.Text = "Please read the sample sentence clearly and naturally";
                    StartRecordingButton.IsEnabled = false;
                    StopRecordingButton.IsEnabled = true;
                    ResultBorder.Visibility = Visibility.Collapsed;
                    PlaybackBorder.Visibility = Visibility.Collapsed;
                    Console.WriteLine("Set PlaybackBorder to Collapsed for Recording state");
                    break;

                case RecordingState.Processing:
                    StatusText.Text = "Processing recording...";
                    StatusDetailsText.Text = "Please wait while we prepare your recording for review";
                    StartRecordingButton.IsEnabled = false;
                    StopRecordingButton.IsEnabled = false;
                    break;

                case RecordingState.Review:
                    StatusText.Text = "Review your recording";
                    StatusDetailsText.Text = "Listen to your recording to check voice clarity and background noise";
                    StartRecordingButton.IsEnabled = false;
                    StopRecordingButton.IsEnabled = false;
                    PlaybackBorder.Visibility = Visibility.Visible;
                    Console.WriteLine("Set PlaybackBorder to Visible for Review state");
                    
                    // Explicitly ensure buttons are accessible
                    EnsurePlaybackButtonsAccessible();
                    
                    // Log button states for debugging
                    LogButtonStates();
                    break;

                case RecordingState.Success:
                    StatusText.Text = "Voice check completed successfully";
                    StatusDetailsText.Text = "You can now proceed to the interview";
                    StartRecordingButton.IsEnabled = false;
                    StopRecordingButton.IsEnabled = false;
                    PlaybackBorder.Visibility = Visibility.Collapsed;
                    Console.WriteLine("Set PlaybackBorder to Collapsed for Success state");
                    break;

                case RecordingState.Failed:
                    StatusText.Text = "Voice check failed";
                    StatusDetailsText.Text = "Please try again with better audio conditions";
                    StartRecordingButton.IsEnabled = true;
                    StopRecordingButton.IsEnabled = false;
                    PlaybackBorder.Visibility = Visibility.Collapsed;
                    Console.WriteLine("Set PlaybackBorder to Collapsed for Failed state");
                    break;
            }
        }

        private void EnsurePlaybackButtonsAccessible()
        {
            // Explicitly set button states to ensure they're accessible
            if (PlaybackBorder.Visibility == Visibility.Visible)
            {
                RetryRecordingButton.IsEnabled = true;
                ProceedButton.IsEnabled = true;
                Console.WriteLine("Ensured playback buttons are accessible");
            }
        }

        private void LogButtonStates()
        {
            Console.WriteLine($"PlaybackBorder.Visibility: {PlaybackBorder.Visibility}");
            Console.WriteLine($"RetryRecordingButton.IsEnabled: {RetryRecordingButton.IsEnabled}");
            Console.WriteLine($"ProceedButton.IsEnabled: {ProceedButton.IsEnabled}");
            Console.WriteLine($"RetryRecordingButton.IsVisible: {RetryRecordingButton.IsVisible}");
            Console.WriteLine($"ProceedButton.IsVisible: {ProceedButton.IsVisible}");
        }

        private void Retry_Click(object sender, RoutedEventArgs e)
        {
            Console.WriteLine("Retry_Click called");
            
            // Clean up all resources before retrying (but don't dispose the voice checking service)
            CleanupResources();
            
            // Reset for retry
            voiceCheckPassed = false;
            ResultBorder.Visibility = Visibility.Collapsed;
            PlaybackBorder.Visibility = Visibility.Collapsed;
            ContinueButton.IsEnabled = false;
            RetryButton.Visibility = Visibility.Collapsed;
            
            SetRandomSampleSentence();
            UpdateUIState(RecordingState.Ready);
        }

        private void Continue_Click(object sender, RoutedEventArgs e)
        {
            if (voiceCheckPassed)
            {
                try
                {
                    // Clean up all resources before proceeding (but don't dispose the voice checking service)
                    CleanupResources();
                    
                    // Create and show the interview page
                    var interviewPage = new InterviewPage(username, _authService);
                    interviewPage.Show();
                    
                    this.Close();
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Error starting interview: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            else
            {
                MessageBox.Show("Please complete the voice clarity check successfully before continuing.", 
                              "Voice Check Required", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void PlayRecording_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (!isPlaying && mp3Stream != null)
                {
                    // Reset stream position
                    mp3Stream.Position = 0;

                    // Initialize playback
                    waveOut = new WaveOut();
                    mp3Reader = new Mp3FileReader(mp3Stream);
                    waveOut.Init(mp3Reader);
                    
                    // Start playback
                    waveOut.Play();
                    isPlaying = true;
                    playbackTimer.Start();

                    // Update UI
                    PlayButton.IsEnabled = false;
                    StopPlaybackButton.IsEnabled = true;
                    PlaybackProgress.Maximum = mp3Reader.TotalTime.TotalSeconds;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error playing recording: {ex.Message}", "Playback Error", MessageBoxButton.OK, MessageBoxImage.Error);
                StopPlayback();
            }
        }

        private void StopPlayback_Click(object sender, RoutedEventArgs e)
        {
            StopPlayback();
        }

        private void StopPlayback()
        {
            if (isPlaying)
            {
                playbackTimer.Stop();
                
                if (waveOut != null)
                {
                    waveOut.Stop();
                    waveOut.Dispose();
                    waveOut = null;
                }

                if (mp3Reader != null)
                {
                    mp3Reader.Dispose();
                    mp3Reader = null;
                }

                isPlaying = false;
                PlayButton.IsEnabled = true;
                StopPlaybackButton.IsEnabled = false;
                PlaybackProgress.Value = 0;
                PlaybackTimeText.Text = "0:00 / 0:20";
            }
        }

        private void PlaybackTimer_Tick(object sender, EventArgs e)
        {
            if (isPlaying && mp3Reader != null)
            {
                PlaybackProgress.Value = mp3Reader.CurrentTime.TotalSeconds;
                PlaybackTimeText.Text = $"{mp3Reader.CurrentTime:mm\\:ss} / {mp3Reader.TotalTime:mm\\:ss}";

                // Check if playback has finished
                if (mp3Reader.CurrentTime >= mp3Reader.TotalTime)
                {
                    StopPlayback();
                }
            }
        }

        private async void ProceedWithCheck_Click(object sender, RoutedEventArgs e)
        {
            AppendDebugMessage("ProceedWithCheck_Click called");
            Console.WriteLine("ProceedWithCheck_Click called");
            
            try
            {
                // Stop any ongoing playback
                StopPlayback();
                
                // Update UI to processing state
                UpdateUIState(RecordingState.Processing);
                ProceedButton.IsEnabled = false;
                RetryRecordingButton.IsEnabled = false;

                AppendDebugMessage("Starting voice clarity check...");
                // Perform actual voice clarity check with backend API
                await PerformVoiceClarityCheck();

                // Clean up waveIn if still exists
                if (waveIn != null)
                {
                    waveIn.Dispose();
                    waveIn = null;
                }
            }
            catch (Exception ex)
            {
                string errorMessage = $"Error in ProceedWithCheck_Click: {ex.Message}";
                AppendDebugMessage(errorMessage);
                Console.WriteLine(errorMessage);
                
                if (ex.InnerException != null)
                {
                    string innerError = $"Inner Exception: {ex.InnerException.Message}";
                    AppendDebugMessage(innerError);
                    Console.WriteLine(innerError);
                }
                
                MessageBox.Show($"Error processing voice check: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                UpdateUIState(RecordingState.Ready);
                ProceedButton.IsEnabled = true;
                RetryRecordingButton.IsEnabled = true;
            }
        }

        private void AppendDebugMessage(string message)
        {
            try
            {
                Dispatcher.Invoke(() =>
                {
                    string timestamp = DateTime.Now.ToString("HH:mm:ss.fff");
                    string debugMessage = $"[{timestamp}] {message}\n";
                    DebugOutputText.Text += debugMessage;
                    
                    // Auto-scroll to bottom
                    var scrollViewer = DebugOutputText.Parent as ScrollViewer;
                    if (scrollViewer != null)
                    {
                        scrollViewer.ScrollToBottom();
                    }
                });
            }
            catch (Exception ex)
            {
                // Fallback to console if UI update fails
                Console.WriteLine($"Debug message failed to display: {ex.Message}");
                Console.WriteLine($"Original message: {message}");
            }
        }

        private enum RecordingState
        {
            Ready,
            Recording,
            Processing,
            Review,
            Success,
            Failed
        }
    }
} 