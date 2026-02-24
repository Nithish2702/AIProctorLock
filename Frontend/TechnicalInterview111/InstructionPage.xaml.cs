using System;
using System.Windows;
using System.Windows.Input;
using AForge.Video.DirectShow;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Drawing;
using System.Windows.Interop;
using Image = System.Windows.Controls.Image;
using MediaColor = System.Windows.Media.Color;
using System.Runtime.InteropServices;
using System.Linq;
using System.Windows.Threading;
using NAudio.Wave;
using TechnicalInterview111.Services;

namespace TechnicalInterview111
{
    public partial class InstructionPage : Window
    {
        private readonly string username;
        private readonly AuthenticationService _authService;
        private VideoCaptureDevice videoSource;
        private WaveInEvent waveIn;
        private const int VK_SNAPSHOT = 0x2C;
        private const int SC_PRINTSCREEN = 0x0001;
        private const int WM_SYSCOMMAND = 0x0112;

        public InstructionPage(string username, AuthenticationService authService = null)
        {
            InitializeComponent();
            this.username = username;
            this._authService = authService ?? AuthenticationService.SharedInstance;
            this.PreviewKeyDown += InstructionPage_PreviewKeyDown;
            
            // Request permissions immediately after window creation
            Dispatcher.BeginInvoke(new Action(() =>
            {
                RequestPermissions();
            }), DispatcherPriority.Loaded);
            // Attach custom scroll handler for smooth scrolling
            this.Loaded += (s, e) =>
            {
                var scrollViewer = FindVisualChild<ScrollViewer>(this);
                if (scrollViewer != null)
                    scrollViewer.PreviewMouseWheel += CustomScrollViewer_PreviewMouseWheel;
            };
        }

        private void RequestPermissions()
        {
            CheckCameraAccess();
            CheckMicrophoneAccess();
        }

        private void CheckCameraAccess()
        {
            try
            {
                var videoDevices = new FilterInfoCollection(FilterCategory.VideoInputDevice);
                if (videoDevices.Count > 0)
                {
                    videoSource = new VideoCaptureDevice(videoDevices[0].MonikerString);
                    videoSource.NewFrame += VideoSource_NewFrame;
                    videoSource.Start();
                    cameraAccessCheckbox.IsChecked = true;
                    cameraAccessCheckbox.Content = "Camera access granted ✓";
                }
                else
                {
                    cameraAccessCheckbox.IsChecked = false;
                    cameraAccessCheckbox.Content = "Camera access denied ❌";
                    MessageBox.Show("No camera devices found.", "Camera Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                cameraAccessCheckbox.IsChecked = false;
                cameraAccessCheckbox.Content = "Camera access denied ❌";
                MessageBox.Show($"Error initializing camera: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CheckMicrophoneAccess()
        {
            try
            {
                waveIn = new WaveInEvent();
                waveIn.WaveFormat = new WaveFormat(44100, 1);
                
                // Try to start recording briefly to test access
                waveIn.StartRecording();
                System.Threading.Thread.Sleep(100); // Brief pause to test if recording starts
                waveIn.StopRecording();
                
                microphoneAccessCheckbox.IsChecked = true;
                microphoneAccessCheckbox.Content = "Microphone access granted ✓";
            }
            catch (Exception ex)
            {
                microphoneAccessCheckbox.IsChecked = false;
                microphoneAccessCheckbox.Content = "Microphone access denied ❌";
                MessageBox.Show($"Error accessing microphone: {ex.Message}\nPlease ensure microphone access is granted.", 
                              "Microphone Error", 
                              MessageBoxButton.OK, 
                              MessageBoxImage.Warning);
            }
            finally
            {
                if (waveIn != null)
                {
                    waveIn.Dispose();
                    waveIn = null;
                }
            }
        }

        private void VideoSource_NewFrame(object sender, AForge.Video.NewFrameEventArgs eventArgs)
        {
            // We don't need to display the camera feed on the instruction page
            // Just keep the camera running for verification
        }

        private void StartInterview_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Check if this instruction page was launched from SafeExamBrowser
                if (this.Tag?.ToString() == "launched-from-safebrowser")
                {
                    // When launched from SafeExamBrowser, go directly to voice check
                    // Clean up resources
                    CleanupResources();

                    // Create the voice clarity check page first
                    var voiceCheckPage = new VoiceClarityCheckPage(username, _authService);
                    
                    // Minimize the main TechnicalInterview111 window
                    if (this.Owner != null)
                    {
                        this.Owner.WindowState = WindowState.Minimized;
                        this.Owner.ShowInTaskbar = false;
                    }
                    
                    // Show the new window
                    voiceCheckPage.Show();

                    // Close this window after showing the new one
                    this.Close();
                    return;
                }

                // Check if camera is available
                if (!cameraAccessCheckbox.IsChecked ?? false)
                {
                    MessageBox.Show("Camera is required but not available. Please connect a camera and restart the application.", 
                                  "Camera Required", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // Check if microphone is available
                if (!microphoneAccessCheckbox.IsChecked ?? false)
                {
                    MessageBox.Show("Microphone is required but not available. Please connect a microphone and restart the application.", 
                                  "Microphone Required", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // Check if user has confirmed reading the instructions
                if (!confirmationCheckbox.IsChecked ?? false)
                {
                    MessageBox.Show("Please confirm that you have read and understood all the instructions.", 
                                  "Confirmation Required", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                // Clean up resources
                CleanupResources();

                // Create the voice clarity check page first
                var voiceClarityCheckPage = new VoiceClarityCheckPage(username, _authService);
                
                // Show the new window
                voiceClarityCheckPage.Show();

                // Close this window after showing the new one
                this.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error starting interview: {ex.Message}\n\nPlease restart the application.", 
                              "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CleanupResources()
        {
            if (videoSource != null)
            {
                if (videoSource.IsRunning)
                {
                    videoSource.SignalToStop();
                    videoSource.WaitForStop();
                    videoSource.NewFrame -= VideoSource_NewFrame;
                }
                videoSource = null;
            }

            if (waveIn != null)
            {
                waveIn.Dispose();
                waveIn = null;
            }
        }

        private void InstructionPage_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Disable PrintScreen
            if (e.Key == Key.PrintScreen)
            {
                e.Handled = true;
            }

            // Allow ESC key only for admin (which we don't have in technical interview)
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
            }

            // Disable Alt+Tab
            if (e.SystemKey == Key.Tab)
            {
                e.Handled = true;
            }

            // Disable Windows key combinations
            if (e.Key == Key.System)
            {
                e.Handled = true;
            }
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e);
            if (videoSource != null && videoSource.IsRunning)
            {
                videoSource.SignalToStop();
                videoSource.WaitForStop();
            }
        }

        public static void StopAnyCamera()
        {
            try
            {
                var videoDevices = new FilterInfoCollection(FilterCategory.VideoInputDevice);
                if (videoDevices.Count > 0)
                {
                    var device = new VideoCaptureDevice(videoDevices[0].MonikerString);
                    if (device != null)
                    {
                        device.SignalToStop();
                        device.WaitForStop();
                    }
                }
            }
            catch
            {
                // Ignore any errors during cleanup
            }
        }

        private void CustomScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            var scrollViewer = sender as ScrollViewer;
            if (scrollViewer != null)
            {
                double scrollAmount = e.Delta > 0 ? -16 : 16;
                scrollViewer.ScrollToVerticalOffset(scrollViewer.VerticalOffset + scrollAmount);
                e.Handled = true;
            }
        }

        // Helper to find the ScrollViewer in the visual tree
        private static T FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T tChild)
                    return tChild;
                var result = FindVisualChild<T>(child);
                if (result != null)
                    return result;
            }
            return null;
        }
    }
}
