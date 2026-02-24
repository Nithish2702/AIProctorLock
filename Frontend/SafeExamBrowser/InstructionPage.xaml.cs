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
using SafeExamBrowser.Services;

namespace SafeExamBrowser
{
    public partial class InstructionPage : Window
    {
        private bool isAdmin = false;
        private string username;
        private VideoCaptureDevice videoSource;
        private AuthenticationService _authService;
        private const int VK_SNAPSHOT = 0x2C;
        private const int SC_PRINTSCREEN = 0x0001;
        private const int WM_SYSCOMMAND = 0x0112;
        private bool isStartingExam = false; // Flag to track legitimate exam start

        public InstructionPage(bool isAdmin, string username, AuthenticationService authService)
        {
            this.isAdmin = isAdmin;
            this.username = username;
            this._authService = authService;
            
            Console.WriteLine($"InstructionPage.Constructor: Called with authService: {(authService != null ? "NOT NULL" : "NULL")}");
            if (authService != null)
            {
                var userId = authService.GetCurrentUserId();
                var token = authService.GetCurrentToken();
                Console.WriteLine($"InstructionPage.Constructor: authService has UserId: {userId}, Token: {(token != null ? "Present" : "NULL")}");
            }
            
            InitializeComponent();
            
            // Set window properties
            this.WindowState = WindowState.Maximized;
            this.WindowStyle = WindowStyle.None;
            this.ResizeMode = ResizeMode.NoResize;
            this.Topmost = true;
            
            // Add event handlers
            this.Loaded += InstructionPage_Loaded;
            this.Closing += InstructionPage_Closing;
            this.PreviewKeyDown += InstructionPage_PreviewKeyDown;
            
            // Attach custom scroll handler for smooth scrolling (matching TechnicalInterview111)
            this.Loaded += (s, e) =>
            {
                var scrollViewer = FindVisualChild<ScrollViewer>(this);
                if (scrollViewer != null)
                    scrollViewer.PreviewMouseWheel += CustomScrollViewer_PreviewMouseWheel;
            };
            
            // Initialize camera devices
            // InitializeDevices();
        }

        private void InstructionPage_Loaded(object sender, RoutedEventArgs e)
        {
            // Request permissions immediately after window creation
            Dispatcher.BeginInvoke(new Action(() =>
            {
                RequestPermissions();
            }), DispatcherPriority.Loaded);
        }

        private void InstructionPage_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            try
            {
                // Stop camera if running
                if (videoSource != null && videoSource.IsRunning)
                {
                    videoSource.SignalToStop();
                    videoSource.WaitForStop();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error stopping camera: {ex.Message}");
            }
        }

        private void RequestPermissions()
        {
            try
            {
                // Show permission popup first
                if (ShowPermissionPopup())
                {
                    // Only after user clicks OK, check for devices
                    var videoDevices = new FilterInfoCollection(FilterCategory.VideoInputDevice);
                    if (videoDevices.Count > 0)
                    {
                        // Initialize devices after permission is granted
                        InitializeDevices();
                    }
                    else
                    {
                        MessageBox.Show("No camera devices found.", "Camera Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                }
                else
                {
                    MessageBox.Show("Camera and microphone access is required to proceed. You must allow permissions to continue.",
                                    "Permission Required", MessageBoxButton.OK, MessageBoxImage.Warning);
                    // Keep showing the popup until user allows
                    RequestPermissions();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error requesting permissions: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                // Retry after a short delay
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    RequestPermissions();
                }), DispatcherPriority.Loaded);
            }
        }

        private bool ShowPermissionPopup()
        {
            var result = MessageBox.Show(
                "This application requires access to your camera and microphone. Please allow access to continue.",
                "Permission Required",
                MessageBoxButton.OKCancel,
                MessageBoxImage.Information);
            return result == MessageBoxResult.OK;
        }

        private void InitializeDevices()
        {
            try
            {
                // Check camera
                var videoDevices = new FilterInfoCollection(FilterCategory.VideoInputDevice);
                if (videoDevices.Count > 0)
                {
                    videoSource = new VideoCaptureDevice(videoDevices[0].MonikerString);
                    videoSource.NewFrame += VideoSource_NewFrame;
                    try
                    {
                        videoSource.Start();
                        cameraAccessCheckbox.IsChecked = true;
                        cameraAccessCheckbox.Content = "Camera is working and accessible ";
                    }
                    catch (Exception)
                    {
                        // Permission denied or device error
                        cameraAccessCheckbox.IsChecked = false;
                        cameraAccessCheckbox.Content = "Camera access denied";
                        MessageBox.Show("Camera access was denied. Please allow camera access to continue.",
                            "Camera Access Required", MessageBoxButton.OK, MessageBoxImage.Warning);
                        // Retry permission
                        if (ShowPermissionPopup())
                        {
                            var tempVideoSource = new VideoCaptureDevice(videoDevices[0].MonikerString);
                            tempVideoSource.Start(); // This triggers the Windows permission prompt
                            tempVideoSource.SignalToStop();
                            tempVideoSource.WaitForStop();
                            InitializeDevices();
                        }
                    }
                }
                else
                {
                    cameraAccessCheckbox.IsChecked = false;
                    cameraAccessCheckbox.Content = "Camera access denied ";
                    MessageBox.Show("No camera devices found.", "Camera Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                }

                // Check microphone
                var audioDevices = new FilterInfoCollection(FilterCategory.AudioInputDevice);
                if (audioDevices.Count > 0)
                {
                    microphoneAccessCheckbox.IsChecked = true;
                    microphoneAccessCheckbox.Content = "Microphone is working and accessible";
                }
                else
                {
                    microphoneAccessCheckbox.IsChecked = false;
                    microphoneAccessCheckbox.Content = "Microphone access denied";
                    MessageBox.Show("No microphone devices found.", "Microphone Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                cameraAccessCheckbox.IsChecked = false;
                microphoneAccessCheckbox.IsChecked = false;
                cameraAccessCheckbox.Content = "Camera access denied ";
                microphoneAccessCheckbox.Content = "Microphone access denied ";
                MessageBox.Show($"Error initializing devices: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void VideoSource_NewFrame(object sender, AForge.Video.NewFrameEventArgs eventArgs)
        {
            // We don't need to display the camera feed on the instruction page
            // Just keep the camera running for verification
        }
        
        private void confirmationCheckbox_Checked(object sender, RoutedEventArgs e)
{
    startExamButton.IsEnabled = true;
}

private void confirmationCheckbox_Unchecked(object sender, RoutedEventArgs e)
{
    startExamButton.IsEnabled = false;
}

        private void StartExam_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Console.WriteLine($"InstructionPage.StartExam_Click: Starting exam...");
                Console.WriteLine($"InstructionPage.StartExam_Click: _authService is: {(_authService != null ? "NOT NULL" : "NULL")}");
                
                // Set flag to indicate legitimate exam start
                isStartingExam = true;
                
                // Stop camera if running
                if (videoSource != null && videoSource.IsRunning)
                {
                    videoSource.SignalToStop();
                    videoSource.WaitForStop();
                }

                // Set the AuthenticationService in ExamPage before creating it
                Console.WriteLine($"InstructionPage.StartExam_Click: Calling ExamPage.SetAuthenticationService...");
                ExamPage.SetAuthenticationService(_authService);
                Console.WriteLine($"InstructionPage.StartExam_Click: ExamPage.SetAuthenticationService completed");
                
                var examPage = new ExamPage();
                examPage.Show();
                this.Close();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"InstructionPage.StartExam_Click: Error: {ex.Message}");
                MessageBox.Show($"Error starting exam: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void InstructionPage_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Allow copy-paste shortcuts (Ctrl+C, Ctrl+V, Ctrl+X, Ctrl+A)
            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                if (e.Key == Key.C || e.Key == Key.V || e.Key == Key.X || e.Key == Key.A)
                {
                    // Allow these shortcuts to pass through
                    return;
                }
            }

            // Allow Win+V for clipboard access
            if ((Keyboard.Modifiers & ModifierKeys.Windows) == ModifierKeys.Windows && e.Key == Key.V)
            {
                // Allow Win+V to pass through for clipboard access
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

            // Allow admin escape
            if (isAdmin && e.Key == Key.Escape)
            {
                if (videoSource != null && videoSource.IsRunning)
                {
                    videoSource.SignalToStop();
                    videoSource.WaitForStop();
                }
                this.Close();
                return;
            }

            // Block other common shortcuts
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

        // private void ExitButton_Click(object sender, RoutedEventArgs e)
        // {
        //     if (adminPasswordBox.Password == "admin123")
        //     {
        //         try
        //         {
        //             // Stop camera if running
        //         if (videoSource != null && videoSource.IsRunning)
        //         {
        //             videoSource.SignalToStop();
        //             videoSource = null;
        //         }

        //             // Set shutdown mode to prevent window closing events
        //             Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;

        //             // Close all windows
        //             foreach (Window window in Application.Current.Windows)
        //         {
        //                 window.Close();
        //             }

        //             // Exit the application
        //             Application.Current.Shutdown();
        //         }
        //         catch (Exception ex)
        //         {
        //             MessageBox.Show($"Error during admin exit: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        //         }
        //     }
        //     else
        //     {
        //         MessageBox.Show("Invalid admin password!", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
        //         adminPasswordBox.Password = "";
        //     }
        // }

        // private void AdminPasswordBox_KeyDown(object sender, KeyEventArgs e)
        // {
        //     if (e.Key == Key.Enter)
        //     {
        //         ExitButton_Click(sender, e);
        //     }
        // }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            // Allow closing if exam is being started legitimately - COMMENTED OUT ADMIN EXIT
            if (!isStartingExam)
            {
                e.Cancel = true;
                MessageBox.Show("You cannot close the window during the exam.", 
                              "Warning", 
                              MessageBoxButton.OK, 
                              MessageBoxImage.Warning);
            }
            else
            {
                // Stop camera when closing
                if (videoSource != null && videoSource.IsRunning)
                {
                    videoSource.SignalToStop();
                    videoSource = null;
                }
            }
            base.OnClosing(e);
        }

        // Add this static method to stop any running camera
        public static void StopAnyCamera()
        {
            foreach (Window win in Application.Current.Windows)
            {
                if (win is InstructionPage ip && ip.videoSource != null && ip.videoSource.IsRunning)
                {
                    ip.videoSource.SignalToStop();
                    ip.videoSource.WaitForStop();
                    ip.videoSource = null;
                }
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
