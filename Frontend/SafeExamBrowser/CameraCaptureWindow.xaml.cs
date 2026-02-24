using System;
using System.Drawing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AForge.Video;
using AForge.Video.DirectShow;
using System.IO;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading.Tasks;
using System.Diagnostics;
using SafeExamBrowser.Services;

namespace SafeExamBrowser
{
    [SupportedOSPlatform("windows")]
    public partial class CameraCaptureWindow : Window
    {
        private FilterInfoCollection videoDevices;
        private VideoCaptureDevice videoSource;
        private Bitmap latestFrame;
        private readonly FaceComparisonService _faceComparisonService;
        private string username;
        private AuthenticationService _authService;
        private int retryCount = 0;
        private const int MAX_RETRY_ATTEMPTS = 5;

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        public CameraCaptureWindow(string username, AuthenticationService authService)
        {
            this.username = username;
            this._authService = authService;
            
            Console.WriteLine($"CameraCaptureWindow.Constructor: Called with authService: {(authService != null ? "NOT NULL" : "NULL")}");
            if (authService != null)
            {
                var userId = authService.GetCurrentUserId();
                var token = authService.GetCurrentToken();
                Console.WriteLine($"CameraCaptureWindow.Constructor: authService has UserId: {userId}, Token: {(token != null ? "Present" : "NULL")}");
            }
            
            InitializeComponent();
            
            // Initialize face comparison service
            _faceComparisonService = new FaceComparisonService(authService);
            
            // Set up event handlers
            this.Loaded += CameraCaptureWindow_Loaded;
            this.Closing += CameraCaptureWindow_Closing;
            
            // Set window properties
            this.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            this.ResizeMode = ResizeMode.NoResize;
            this.WindowStyle = WindowStyle.SingleBorderWindow;
            this.Topmost = true;
        }

        private void CameraCaptureWindow_Loaded(object sender, RoutedEventArgs e)
        {
            // Show immediate feedback to user
            cameraPreview.Source = null;
            
            // Test the Image control with a dummy image first
            TestImageControl();
            
            // Initialize camera directly on UI thread
            InitializeCamera();
        }

        private void TestImageControl()
        {
            try
            {
                Console.WriteLine("Testing Image control...");
                var dummyBitmap = new System.Drawing.Bitmap(320, 240);
                using (var graphics = System.Drawing.Graphics.FromImage(dummyBitmap))
                {
                    graphics.Clear(System.Drawing.Color.Blue);
                    graphics.DrawString("Camera Test", new System.Drawing.Font("Arial", 20), System.Drawing.Brushes.White, 50, 100);
                }
                
                IntPtr hBitmap = dummyBitmap.GetHbitmap();
                try
                {
                    var bmpSource = Imaging.CreateBitmapSourceFromHBitmap(
                        hBitmap,
                        IntPtr.Zero,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                    cameraPreview.Source = bmpSource;
                    Console.WriteLine("Test image displayed successfully");
                }
                finally
                {
                    DeleteObject(hBitmap);
                    dummyBitmap.Dispose();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error testing Image control: {ex}");
            }
        }

        private void InitializeCamera()
        {
            try
            {
                Console.WriteLine("Initializing camera...");
                videoDevices = new FilterInfoCollection(FilterCategory.VideoInputDevice);
                Console.WriteLine($"Found {videoDevices.Count} camera devices");
                
                if (videoDevices.Count > 0)
                {
                    videoSource = new VideoCaptureDevice(videoDevices[0].MonikerString);
                    Console.WriteLine($"Selected camera: {videoDevices[0].Name}");
                    videoSource.NewFrame += VideoSource_NewFrame;
                    videoSource.Start();
                    Console.WriteLine("Camera started successfully");
                    
                    // Add a timer to check if camera is working
                    var timer = new System.Windows.Threading.DispatcherTimer();
                    timer.Interval = TimeSpan.FromSeconds(2);
                    timer.Tick += (s, e) =>
                    {
                        if (videoSource != null && videoSource.IsRunning)
                        {
                            Console.WriteLine("Camera is running");
                        }
                        else
                        {
                            Console.WriteLine("Camera is not running");
                        }
                        timer.Stop();
                    };
                    timer.Start();
                }
                else
                {
                    Console.WriteLine("No camera devices found");
                    MessageBox.Show("No camera devices found.", "Camera Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error initializing camera: {ex}");
                MessageBox.Show($"Error initializing camera: {ex.Message}", "Camera Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void VideoSource_NewFrame(object sender, NewFrameEventArgs eventArgs)
        {
            try
            {
                Console.WriteLine("NewFrame event received");
                if (eventArgs.Frame == null) 
                {
                    Console.WriteLine("Frame is null, returning");
                    return;
                }

                Bitmap newFrame = null;
                try
                {
                    newFrame = (Bitmap)eventArgs.Frame.Clone();
                    
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            if (latestFrame != null)
                            {
                                latestFrame.Dispose();
                            }
                            latestFrame = (Bitmap)newFrame.Clone();

                            IntPtr hBitmap = latestFrame.GetHbitmap();
                            try
                            {
                                var bmpSource = Imaging.CreateBitmapSourceFromHBitmap(
                                    hBitmap,
                                    IntPtr.Zero,
                                    Int32Rect.Empty,
                                    BitmapSizeOptions.FromEmptyOptions());
                                cameraPreview.Source = bmpSource;
                                Console.WriteLine("Camera preview updated successfully");
                            }
                            finally
                            {
                                DeleteObject(hBitmap);
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"Error updating camera preview: {ex}");
                        }
                    }));
                }
                catch
                {
                    if (newFrame != null)
                    {
                        newFrame.Dispose();
                    }
                    throw;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in NewFrame event: {ex}");
            }
        }

        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr hObject);

        private void CameraCaptureWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            StopCamera();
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
                if (latestFrame != null)
                {
                    latestFrame.Dispose();
                    latestFrame = null;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error stopping camera: {ex}");
            }
            finally
            {
                // Ensure cleanup even if exceptions occur
                if (videoSource != null)
                {
                    try
                    {
                        videoSource.NewFrame -= VideoSource_NewFrame;
                    }
                    catch { }
                    videoSource = null;
                }
            }
        }

        private async void StartExam_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Console.WriteLine($"CameraCaptureWindow.StartExam_Click: Starting exam...");
                Console.WriteLine($"CameraCaptureWindow.StartExam_Click: _authService is: {(_authService != null ? "NOT NULL" : "NULL")}");
                
                // Stop camera first
                StopCamera();

                // Check which round the user should be directed to AFTER successful face comparison
                try
                {
                    var userRound = await _authService.GetUserRoundAsync();
                    Console.WriteLine($"CameraCaptureWindow.StartExam_Click: User is in round: {userRound}");
                    
                    if (userRound == 2) // Technical Interview
                    {
                        Console.WriteLine("User should proceed to Technical Interview (Round 2)...");
                        
                        // Show message to user
                        MessageBox.Show(
                            "You have successfully cleared Round 1! Redirecting to Technical Interview (Round 2).",
                            "Round 1 Completed",
                            MessageBoxButton.OK,
                            MessageBoxImage.Information
                        );
                        
                        // Launch TechnicalInterview111 starting from instruction page
                        await LaunchApplicationAsync("TechnicalInterview111", "TechnicalInterview", $"--from-safebrowser --start-instruction --username {username}");
                        this.Close();
                    }
                    else if (userRound == 3) // HR Interview
                    {
                        Console.WriteLine("User should proceed to HR Interview (Round 3)...");
                        
                        // Show message to user
                        MessageBox.Show(
                            "You have successfully cleared Round 2! Redirecting to HR Interview (Round 3).",
                            "Round 2 Completed",
                            MessageBoxButton.OK,
                            MessageBoxImage.Information
                        );
                        
                        // Launch HRInterview starting from instruction page
                        await LaunchApplicationAsync("HRInterview", "HRInterview", $"--from-safebrowser --start-instruction --username {username}");
                        this.Close();
                    }
                    else
                    {
                        Console.WriteLine("User should proceed with Round 1 exams.");
                        
                        // Check user's exam status for Round 1
                        var examStatus = await _authService.GetUserExamStatusAsync();
                        Console.WriteLine($"CameraCaptureWindow.StartExam_Click: User exam status - Started: {examStatus.exam_started}, Current Section: {examStatus.current_section}");
                        
                        // Show the instruction page for Round 1
                        Console.WriteLine($"CameraCaptureWindow.StartExam_Click: Creating InstructionPage...");
                        var instructionPage = new InstructionPage(false, "user", _authService);
                        instructionPage.Show();
                        this.Close();
                    }
                }
                catch (Exception statusEx)
                {
                    Console.WriteLine($"Warning: Could not check user round: {statusEx.Message}");
                    // Continue with default behavior if status check fails
                    Console.WriteLine($"CameraCaptureWindow.StartExam_Click: Creating InstructionPage...");
                    var instructionPage = new InstructionPage(false, "user", _authService);
                    instructionPage.Show();
                    this.Close();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"CameraCaptureWindow.StartExam_Click: Error: {ex.Message}");
                MessageBox.Show($"Error transitioning to instruction page: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CaptureButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Capture the current frame
                if (latestFrame != null)
                {
                    // Reset retry counter for new capture
                    retryCount = 0;
                    
                    // Add a visual feedback effect
                    captureButton.IsEnabled = false;
                    captureButton.Opacity = 0.5;

                    // Convert the captured frame to BitmapSource for preview
                    IntPtr hBitmap = latestFrame.GetHbitmap();
                    try
                    {
                        var bmpSource = Imaging.CreateBitmapSourceFromHBitmap(
                            hBitmap,
                            IntPtr.Zero,
                            Int32Rect.Empty,
                            BitmapSizeOptions.FromEmptyOptions());
                        
                        // Show the captured image in preview
                        capturedImagePreview.Source = bmpSource;
                        
                        // Show the confirmation overlay with a fade-in effect
                        confirmOverlay.Opacity = 0;
                        confirmOverlay.Visibility = Visibility.Visible;
                        
                        // Animate the overlay fade-in
                        var fadeIn = new System.Windows.Media.Animation.DoubleAnimation
                        {
                            From = 0,
                            To = 1,
                            Duration = TimeSpan.FromMilliseconds(300)
                        };
                        confirmOverlay.BeginAnimation(UIElement.OpacityProperty, fadeIn);
                        
                        // Disable capture and stop buttons while showing preview
                        captureButton.IsEnabled = false;
                        stopButton.IsEnabled = false;
                    }
                    finally
                    {
                        DeleteObject(hBitmap);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error capturing image: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                captureButton.IsEnabled = true;
                captureButton.Opacity = 1;
            }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            ResetCameraPreview();
        }

        private void RetryButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Increment retry count
                retryCount++;
                
                // Check if max retries reached
                if (retryCount >= MAX_RETRY_ATTEMPTS)
                {
                    MessageBox.Show($"Maximum retry attempts ({MAX_RETRY_ATTEMPTS}) reached. Please contact support if you continue to have issues.", 
                                  "Max Retries Reached", MessageBoxButton.OK, MessageBoxImage.Warning);
                    this.Close();
                    return;
                }
                
                // Hide the retry button
                retryButton.Visibility = Visibility.Collapsed;
                
                // Reset the camera preview and allow new capture
                ResetCameraPreview();
                
                // Re-initialize camera if it was stopped
                if (videoSource == null || !videoSource.IsRunning)
                {
                    InitializeCamera();
                }
                
                // Show retry attempt info
                MessageBox.Show($"Retry attempt {retryCount} of {MAX_RETRY_ATTEMPTS}. Please follow the suggestions for better results.", 
                              "Retry Attempt", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error during retry: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ResetCameraPreview()
        {
            // Animate the overlay fade-out
            var fadeOut = new System.Windows.Media.Animation.DoubleAnimation
            {
                From = 1,
                To = 0,
                Duration = TimeSpan.FromMilliseconds(300)
            };
            fadeOut.Completed += (s, args) =>
            {
                confirmOverlay.Visibility = Visibility.Collapsed;
                confirmOverlay.Opacity = 1;
            };
            confirmOverlay.BeginAnimation(UIElement.OpacityProperty, fadeOut);
            
            // Re-enable capture and stop buttons
            captureButton.IsEnabled = true;
            captureButton.Opacity = 1;
            stopButton.IsEnabled = true;
            
            // Clear the preview image
            capturedImagePreview.Source = null;

            // Reset all button states
            ResetConfirmButton();
        }

        private async void ConfirmButton_Click(object sender, RoutedEventArgs e)
        {
            // Prevent double-clicks
            if (!confirmButton.IsEnabled)
                return;
                
            try
            {
                // Validate auth service
                if (_authService == null)
                {
                    MessageBox.Show("Authentication service not available. Please restart the application.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }
                
                // Disable UI elements while processing
                confirmButton.IsEnabled = false;
                cancelButton.IsEnabled = false;
                
                // Create a new StackPanel for the loading state
                var loadingPanel = new StackPanel
                {
                    Orientation = Orientation.Horizontal
                };
                
                var statusText = new TextBlock
                {
                    Text = "Processing...",
                    FontSize = 14,
                    Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(76, 175, 80)),
                    Foreground = System.Windows.Media.Brushes.White,
                    VerticalAlignment = VerticalAlignment.Center
                };
                
                loadingPanel.Children.Add(statusText);
                
                // Set the loading panel as button content and style
                confirmButton.Content = loadingPanel;
                confirmButton.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(76, 175, 80)); // Material Design Green
                confirmButton.Foreground = System.Windows.Media.Brushes.White;
                confirmButton.HorizontalContentAlignment = HorizontalAlignment.Center;
                confirmButton.VerticalContentAlignment = VerticalAlignment.Center;
                
                // Stop camera first to prevent resource conflicts
                await Task.Run(() =>
                {
                    if (videoSource != null && videoSource.IsRunning)
                    {
                        videoSource.SignalToStop();
                        videoSource.WaitForStop();
                    }
                });

                // Update status text
                await Dispatcher.InvokeAsync(() =>
                {
                    statusText.Text = "Comparing faces...";
                    statusText.HorizontalAlignment = HorizontalAlignment.Center;
                    statusText.VerticalAlignment = VerticalAlignment.Center;
                });

                try
                {
                    // Get user ID from auth service
                    string userId = _authService.GetCurrentUserId();
                    if (string.IsNullOrEmpty(userId))
                    {
                        throw new Exception("User ID not found. Please log in again.");
                    }

                    // Validate captured image
                    if (latestFrame == null)
                    {
                        throw new Exception("No image captured. Please try again.");
                    }

                    // Perform face comparison with timeout
                    using (var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(30)))
                    {
                        var comparisonResult = await _faceComparisonService.CompareFacesAsync(latestFrame, userId);

                        await Dispatcher.InvokeAsync(() =>
                    {
                        if (comparisonResult.comparison_result.is_match)
                        {
                            // Reset retry counter on success
                            retryCount = 0;
                            
                            // Show success message
                            string message = $"Face verification successful!\n\n" +
                                           $"Similarity: {comparisonResult.comparison_result.similarity_percentage:F1}%\n" +
                                           $"Model used: {comparisonResult.comparison_result.model_used}\n\n" +
                                           $"Would you like to proceed to the exam?";
                            
                            var result = MessageBox.Show(message, "Face Verification Result", MessageBoxButton.YesNo, MessageBoxImage.Information);

                            if (result == MessageBoxResult.Yes)
                            {
                                StartExam_Click(sender, e);
                            }
                            else
                            {
                                // Reset the button state
                                ResetConfirmButton();
                                ResetCameraPreview();
                            }
                        }
                        else
                        {
                            // Get retry suggestions
                            string suggestions = _faceComparisonService.GetRetrySuggestions(comparisonResult.comparison_result);
                            
                            // Show failure message with retry option and suggestions
                            string message = $"Face verification failed!\n\n" +
                                           $"Similarity: {comparisonResult.comparison_result.similarity_percentage:F1}%\n" +
                                           $"Threshold: {comparisonResult.comparison_result.custom_threshold:F1}%\n" +
                                           $"Model used: {comparisonResult.comparison_result.model_used}\n\n" +
                                           $"Suggestions for better results:\n{suggestions}";
                            
                            MessageBox.Show(message, "Face Verification Failed", MessageBoxButton.OK, MessageBoxImage.Warning);
                            
                            // Show retry button and hide confirm button
                            retryButton.Visibility = Visibility.Visible;
                            confirmButton.Visibility = Visibility.Collapsed;
                            
                            // Hide cancel button when showing retry option
                            cancelButton.Visibility = Visibility.Collapsed;
                        }
                    });
                    } // Close using block
                }
                catch (Exception ex)
                {
                    await Dispatcher.InvokeAsync(() =>
                    {
                        MessageBox.Show($"Error during face comparison: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                        ResetConfirmButton();
                    });
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error in face verification process: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                ResetConfirmButton();
            }
        }

        // Helper method to launch applications with proper error handling
        private async Task LaunchApplicationAsync(string folderName, string processName, string arguments)
        {
            try
            {
                string appPath = $@"..\{folderName}\bin\Debug\net8.0-windows\{processName}.exe";
                
                if (!File.Exists(appPath))
                {
                    Console.WriteLine($"Application not found at: {appPath}");
                    MessageBox.Show(
                        $"{processName} application not found. Please contact administrator.",
                        "Application Not Found",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning
                    );
                    return;
                }
                
                Console.WriteLine($"Launching {processName} from: {appPath}");
                
                var startInfo = new ProcessStartInfo
                {
                    FileName = appPath,
                    UseShellExecute = true,
                    Arguments = arguments,
                    WindowStyle = ProcessWindowStyle.Normal
                };
                
                var process = Process.Start(startInfo);
                
                if (process != null)
                {
                    Console.WriteLine($"{processName} process started successfully with ID: {process.Id}");
                    
                    // Wait for the application to start
                    await Task.Delay(3000);
                    
                    if (!process.HasExited)
                    {
                        Console.WriteLine($"{processName} is running successfully.");
                        
                        // Try to bring the window to front
                        try
                        {
                            var processes = Process.GetProcessesByName(processName);
                            foreach (var proc in processes)
                            {
                                if (proc.Id == process.Id && proc.MainWindowHandle != IntPtr.Zero)
                                {
                                    SetForegroundWindow(proc.MainWindowHandle);
                                    Console.WriteLine($"Brought {processName} window to front: {proc.MainWindowHandle}");
                                    break;
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"Error bringing {processName} window to front: {ex.Message}");
                        }
                        
                        // Wait a bit more to ensure the application is fully loaded
                        await Task.Delay(2000);
                        
                        if (!process.HasExited)
                        {
                            Console.WriteLine($"{processName} is running and should be visible now.");
                            return;
                        }
                        else
                        {
                            Console.WriteLine($"{processName} process exited unexpectedly.");
                            MessageBox.Show(
                                $"{processName} application started but closed unexpectedly. Please try again.",
                                "Process Exited",
                                MessageBoxButton.OK,
                                MessageBoxImage.Warning
                            );
                        }
                    }
                    else
                    {
                        Console.WriteLine($"{processName} process exited unexpectedly.");
                        MessageBox.Show(
                            $"{processName} application started but closed unexpectedly. Please try again or contact administrator.",
                            "Process Exited",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning
                        );
                    }
                }
                else
                {
                    Console.WriteLine($"Failed to start {processName} process");
                    MessageBox.Show(
                        $"Failed to start {processName} application. Please contact administrator.",
                        "Launch Failed",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error
                    );
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error launching {processName}: {ex.Message}");
                Console.WriteLine($"Stack trace: {ex.StackTrace}");
                MessageBox.Show(
                    $"Error launching {processName}: {ex.Message}",
                    "Launch Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error
                );
            }
        }

        private void ResetConfirmButton()
        {
            var confirmPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal
            };
            
            var confirmText = new TextBlock
            {
                Text = "Confirm",
                FontSize = 14,
                Foreground = System.Windows.Media.Brushes.White,
                VerticalAlignment = VerticalAlignment.Center
            };
            
            confirmPanel.Children.Add(confirmText);
            
            confirmButton.Content = confirmPanel;
            confirmButton.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(76, 175, 80)); // Material Design Green
            confirmButton.Foreground = System.Windows.Media.Brushes.White;
            confirmButton.IsEnabled = true;
            confirmButton.Visibility = Visibility.Visible;
            
            // Reset retry button
            retryButton.Visibility = Visibility.Collapsed;
            
            // Reset cancel button
            cancelButton.IsEnabled = true;
            cancelButton.Visibility = Visibility.Visible;
            cancelButton.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(244, 67, 54)); // Material Design Red
            var cancelText = new TextBlock
            {
                Text = "Cancel",
                FontSize = 14,
                Foreground = System.Windows.Media.Brushes.White,
                VerticalAlignment = VerticalAlignment.Center
            };
            cancelButton.Content = cancelText;
        }

        private void StopCameraButton_Click(object sender, RoutedEventArgs e)
        {
            StopCamera();
            this.Close();
        }

        // Destructor to ensure proper cleanup
        ~CameraCaptureWindow()
        {
            try
            {
                StopCamera();
            }
            catch
            {
                // Ignore exceptions in destructor
            }
        }
    }
}