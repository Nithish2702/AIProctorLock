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
using TechnicalInterview111.Services;
using TechnicalInterview111.Config;

namespace TechnicalInterview111
{
    [SupportedOSPlatform("windows")]
    public partial class CameraCaptureWindow : Window
    {
        private FilterInfoCollection videoDevices;
        private VideoCaptureDevice videoSource;
        private Bitmap latestFrame;
        private readonly MongoDBService _mongoDBService;
        private readonly SupabaseService _supabaseService;
        private readonly AuthenticationService _authService;
        private string username;
        private string capturedImagePath;
        private BitmapSource pendingCapture;

        public CameraCaptureWindow(string username, AuthenticationService authService = null)
        {
            InitializeComponent();
            this.username = username;
            this._authService = authService ?? AuthenticationService.SharedInstance;
            
            // Initialize services
            _mongoDBService = new MongoDBService();
            _supabaseService = new SupabaseService(new SupabaseSettings
            {
                Url = "https://hbouwugqybqjqedwrfkt.supabase.co",
                Key = "eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJpc3MiOiJzdXBhYmFzZSIsInJlZiI6Imhib3V3dWdxeWJxanFlZHdyZmt0Iiwicm9sZSI6ImFub24iLCJpYXQiOjE3NDc4MDQzODMsImV4cCI6MjA2MzM4MDM4M30._Ea3JcWudg_x0H1CfcJeNNu6NnTpihoQJ5UefDZlbUI",
                BucketName = "login-photos"
            });

            // Set initial button styles
            confirmButton.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(76, 175, 80));
            confirmButton.Foreground = System.Windows.Media.Brushes.White;
            
            cancelButton.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(244, 67, 54));
            cancelButton.Foreground = System.Windows.Media.Brushes.White;

            // Set initial button content to only display text
            var confirmText = new TextBlock
            {
                Text = "Confirm",
                FontSize = 14,
                Foreground = System.Windows.Media.Brushes.White,
                VerticalAlignment = VerticalAlignment.Center
            };
            confirmButton.Content = confirmText;

            var cancelText = new TextBlock
            {
                Text = "Cancel",
                FontSize = 14,
                Foreground = System.Windows.Media.Brushes.White,
                VerticalAlignment = VerticalAlignment.Center
            };
            cancelButton.Content = cancelText;

            Loaded += CameraCaptureWindow_Loaded;
            Closing += CameraCaptureWindow_Closing;
            
            // Set window properties to ensure it doesn't block the main window
            this.Topmost = false;
            this.WindowStyle = WindowStyle.ToolWindow;
            this.ResizeMode = ResizeMode.CanMinimize;
            this.ShowInTaskbar = false;
        }

        private void CameraCaptureWindow_Loaded(object sender, RoutedEventArgs e)
        {
            // Show immediate feedback to user
            cameraPreview.Source = null;
            
            // Show fallback background when no camera feed
            if (cameraFallbackBackground != null)
            {
                cameraFallbackBackground.Visibility = Visibility.Visible;
            }
            
            // Initialize camera in background to avoid blocking UI
            _ = Task.Run(() =>
            {
                Dispatcher.Invoke(() => InitializeCamera());
            });
        }

        private void InitializeCamera()
        {
            try
            {
                videoDevices = new FilterInfoCollection(FilterCategory.VideoInputDevice);
                if (videoDevices.Count > 0)
                {
                    videoSource = new VideoCaptureDevice(videoDevices[0].MonikerString);
                    videoSource.NewFrame += VideoSource_NewFrame;
                    videoSource.Start();
                    
                    // Hide loading overlay after a short delay to ensure camera is ready
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        loadingOverlay.Visibility = Visibility.Collapsed;
                    }), DispatcherPriority.Background);
                }
                else
                {
                    MessageBox.Show("No camera devices found.", "Camera Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    loadingOverlay.Visibility = Visibility.Collapsed;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error initializing camera: {ex.Message}", "Camera Error", MessageBoxButton.OK, MessageBoxImage.Error);
                loadingOverlay.Visibility = Visibility.Collapsed;
            }
        }

        private void VideoSource_NewFrame(object sender, NewFrameEventArgs eventArgs)
        {
            try
            {
                if (eventArgs.Frame == null) return;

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
                            latestFrame = newFrame;

                            IntPtr hBitmap = latestFrame.GetHbitmap();
                            try
                            {
                                                            var bmpSource = Imaging.CreateBitmapSourceFromHBitmap(
                                hBitmap,
                                IntPtr.Zero,
                                Int32Rect.Empty,
                                BitmapSizeOptions.FromEmptyOptions());
                            cameraPreview.Source = bmpSource;
                            
                            // Hide the fallback background when camera feed is available
                            if (cameraFallbackBackground != null)
                            {
                                cameraFallbackBackground.Visibility = Visibility.Collapsed;
                            }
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
                
                // Show fallback background when camera is stopped
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (cameraFallbackBackground != null)
                    {
                        cameraFallbackBackground.Visibility = Visibility.Visible;
                    }
                    cameraPreview.Source = null;
                }));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error stopping camera: {ex}");
            }
        }

        private void StartExam_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Stop camera first
                StopCamera();

                // Navigate to instruction page
                var instructionPage = new InstructionPage(username, _authService);
                instructionPage.Show();
                this.Close();
            }
            catch (Exception ex)
            {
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

            // Reset cancel button style and content
            cancelButton.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(244, 67, 54)); // Material Design Red
            cancelButton.Foreground = System.Windows.Media.Brushes.White;
            var cancelText = new TextBlock
            {
                Text = "Cancel",
                FontSize = 14,
                Foreground = System.Windows.Media.Brushes.White,
                VerticalAlignment = VerticalAlignment.Center
            };
            cancelButton.Content = cancelText;
        }

        private async void ConfirmButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Disable UI elements while saving
                confirmButton.IsEnabled = false;
                cancelButton.IsEnabled = false;
                
                // Create a new StackPanel for the loading state
                var loadingPanel = new StackPanel
                {
                    Orientation = Orientation.Horizontal
                };
                
                var statusText = new TextBlock
                {
                    Text = "Saving...",
                    FontSize = 14,
                    Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(76, 175, 80)),
                    Foreground = System.Windows.Media.Brushes.White,
                    VerticalAlignment = VerticalAlignment.Center
                };
                
                var progressBar = new ProgressBar
                {
                    Width = 80,
                    Height = 3,
                    Margin = new Thickness(10, 0, 0, 0),
                    Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(200, 230, 201)),
                    Foreground = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(76, 175, 80)),
                    IsIndeterminate = true
                };
                
                loadingPanel.Children.Add(statusText);
                loadingPanel.Children.Add(progressBar);
                
                // Set the loading panel as button content and style
                confirmButton.Content = loadingPanel;
                confirmButton.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(76, 175, 80));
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
                    statusText.Text = "Compressing image...";
                    statusText.HorizontalAlignment = HorizontalAlignment.Center;
                    statusText.VerticalAlignment = VerticalAlignment.Center;
                });

                // Convert and compress image to byte array with optimized quality
                byte[] imageBytes = await Task.Run(() =>
                {
                using (var ms = new MemoryStream())
                    {
                        // Resize image to a smaller size for faster upload
                        Bitmap resizedImage = null;
                        try
                        {
                            // Always resize to a reasonable size for faster upload
                            int maxWidth = 1280;  // Reduced from 1920
                            int maxHeight = 720;  // Reduced from 1080
                            
                            if (latestFrame.Width > maxWidth || latestFrame.Height > maxHeight)
                            {
                                double scale = Math.Min((double)maxWidth / latestFrame.Width, (double)maxHeight / latestFrame.Height);
                                int newWidth = (int)(latestFrame.Width * scale);
                                int newHeight = (int)(latestFrame.Height * scale);
                                
                                resizedImage = new Bitmap(latestFrame, newWidth, newHeight);
                                resizedImage.Save(ms, System.Drawing.Imaging.ImageFormat.Jpeg);
                            }
                            else
                {
                    latestFrame.Save(ms, System.Drawing.Imaging.ImageFormat.Jpeg);
                            }
                        }
                        finally
                        {
                            resizedImage?.Dispose();
                        }
                        
                        return ms.ToArray();
                    }
                });

                // Update status text for upload with file size info
                await Dispatcher.InvokeAsync(() =>
                {
                    double fileSizeMB = imageBytes.Length / (1024.0 * 1024.0);
                    statusText.Text = $"Uploading image... ({fileSizeMB:F1} MB)";
                    statusText.HorizontalAlignment = HorizontalAlignment.Center;
                    statusText.VerticalAlignment = VerticalAlignment.Center;
                });

                // Upload to Supabase and get URL with timeout
                string fileName = $"Photo_{DateTime.Now:yyyyMMdd_HHmmss}.jpg";
                string imageUrl;
                
                // Add timeout to prevent hanging
                var uploadTask = _supabaseService.UploadImageAsync(imageBytes, fileName);
                var timeoutTask = Task.Delay(TimeSpan.FromSeconds(30)); // 30 second timeout
                
                var completedTask = await Task.WhenAny(uploadTask, timeoutTask);
                
                if (completedTask == timeoutTask)
                {
                    // Try with a smaller image if timeout occurs
                    await Dispatcher.InvokeAsync(() =>
                    {
                        statusText.Text = "Retrying with smaller image...";
                    });
                    
                    // Create a much smaller image for retry
                    byte[] smallerImageBytes = await Task.Run(() =>
                    {
                        using (var ms = new MemoryStream())
                        {
                            // Create a very small image (640x480)
                            Bitmap smallImage = new Bitmap(latestFrame, 640, 480);
                            smallImage.Save(ms, System.Drawing.Imaging.ImageFormat.Jpeg);
                            smallImage.Dispose();
                            return ms.ToArray();
                        }
                    });
                    
                    // Try upload again with smaller image
                    uploadTask = _supabaseService.UploadImageAsync(smallerImageBytes, fileName);
                    timeoutTask = Task.Delay(TimeSpan.FromSeconds(20)); // Shorter timeout
                    
                    completedTask = await Task.WhenAny(uploadTask, timeoutTask);
                    
                    if (completedTask == timeoutTask)
                    {
                        throw new TimeoutException("Upload failed even with smaller image. Please check your internet connection and try again.");
                    }
                    
                    imageUrl = await uploadTask;
                }
                else
                {
                    imageUrl = await uploadTask;
                }

                // Save URL to MongoDB
                await _mongoDBService.SaveUserDetailsAsync(username, imageUrl);

                await Dispatcher.InvokeAsync(() =>
                {
                    // Show success message with a more professional look
                    var result = MessageBox.Show(
                        "Photo has been successfully saved. Would you like to proceed to the exam?",
                        "Success",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Information);

                    if (result == MessageBoxResult.Yes)
                    {
                        StartExam_Click(sender, e);
                    }
                    else
                    {
                        // Reset the button state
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
                        confirmButton.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(76, 175, 80));
                        confirmButton.Foreground = System.Windows.Media.Brushes.White;
                        confirmButton.IsEnabled = true;
                        cancelButton.IsEnabled = true;
                    }
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error saving photo: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                
                // Reset the button state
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
                confirmButton.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(76, 175, 80));
                confirmButton.Foreground = System.Windows.Media.Brushes.White;
                confirmButton.IsEnabled = true;
                cancelButton.IsEnabled = true;
            }
        }

        private void StopCameraButton_Click(object sender, RoutedEventArgs e)
        {
            StopCamera();
            this.Close();
        }
    }
}