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
using System.Windows.Threading;

namespace HRInterview
{
    public partial class InstructionPage : Window
    {
        private string username;
        private VideoCaptureDevice videoSource;
        private WaveInEvent waveIn;
        private bool _isProceedingToInterview = false;
        private const int VK_SNAPSHOT = 0x2C;
        private const int SC_PRINTSCREEN = 0x0001;
        private const int WM_SYSCOMMAND = 0x0112;
        
        // Keyboard hook for Alt+Tab blocking
        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
        private static IntPtr _hookID = IntPtr.Zero;
        private static LowLevelKeyboardProc _proc = HookCallback;
        private HwndSource _source;
        
        // Focus timer to ensure window stays on top
        private DispatcherTimer focusTimer;
        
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

        public InstructionPage(string username)
        {
            InitializeComponent();
            this.username = username;
            this.PreviewKeyDown += InstructionPage_PreviewKeyDown;
            
            // Force full screen mode immediately
            this.WindowState = WindowState.Maximized;
            this.WindowStyle = WindowStyle.None;
            this.ResizeMode = ResizeMode.NoResize;
            this.Topmost = true;
            this.ShowInTaskbar = false;
            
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
            
            // Override window source initialization for full screen
            this.SourceInitialized += Window_SourceInitialized;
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
                Console.WriteLine("HR Interview: StartInterview_Click - Beginning interview initialization...");
                Console.WriteLine($"HR Interview: Username parameter: {username}");
                
                // Set flag to allow window closing
                _isProceedingToInterview = true;
                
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

                Console.WriteLine("HR Interview: All checks passed, cleaning up resources...");

                // Clean up resources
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

                // Get the shared authentication service
                var authService = HRInterview.Services.AuthenticationService.SharedInstance;
                Console.WriteLine($"HR Interview: Authentication service obtained - IsAuthenticated: {authService.IsAuthenticated()}");
                Console.WriteLine($"HR Interview: User ID from auth service: {authService.GetUserId()}");
                
                // Create the interview page with authentication service
                Console.WriteLine("HR Interview: Creating InterviewPage...");
                var interviewPage = new InterviewPage(username, authService);
                
                // Show the new window
                Console.WriteLine("HR Interview: Showing InterviewPage...");
                interviewPage.Show();

                // Close this window after showing the new one
                Console.WriteLine("HR Interview: Closing InstructionPage...");
                this.Close();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"HR Interview: Error starting interview: {ex.Message}");
                MessageBox.Show($"Error starting interview: {ex.Message}\n\nPlease restart the application.", 
                              "Error", MessageBoxButton.OK, MessageBoxImage.Error);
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

            // Disable other Windows key combinations
            if (e.Key == Key.System)
            {
                e.Handled = true;
            }
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            // Ensure full screen mode
            this.WindowState = WindowState.Maximized;
            this.WindowStyle = WindowStyle.None;
            this.ResizeMode = ResizeMode.NoResize;
            this.Topmost = true;
            this.ShowInTaskbar = false;
            
            // Prevent window from being minimized
            this.StateChanged += Window_StateChanged;
        }
        
        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            // Only allow closing if we're proceeding to the interview
            if (!_isProceedingToInterview)
            {
                e.Cancel = true;
                MessageBox.Show("Please use the 'Start Interview' button to proceed. Do not close this window.", 
                              "Security Warning", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            
            // Clean up camera resources
            if (videoSource != null && videoSource.IsRunning)
            {
                videoSource.SignalToStop();
                videoSource.WaitForStop();
            }
        }
        
        private void HookKeyboard()
        {
            _source = HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(this).Handle);
            _source?.AddHook(HwndSourceHook);
            _hookID = SetHook(_proc);
        }
        
        private static IntPtr SetHook(LowLevelKeyboardProc proc)
        {
            using (var curProcess = System.Diagnostics.Process.GetCurrentProcess())
            using (var curModule = curProcess.MainModule)
            {
                return SetWindowsHookEx(WH_KEYBOARD_LL, proc, GetModuleHandle(curModule.ModuleName), 0);
            }
        }
        
        private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                int vkCode = Marshal.ReadInt32(lParam);
                
                // Block Alt+Tab, Escape, Windows key, etc.
                if (vkCode == VK_TAB || vkCode == VK_ESCAPE || vkCode == VK_LWIN || vkCode == VK_RWIN || 
                    vkCode == VK_LMENU || vkCode == VK_RMENU)
                {
                    return (IntPtr)1; // Block the key
                }
            }
            return CallNextHookEx(_hookID, nCode, wParam, lParam);
        }
        
        private void FocusTimer_Tick(object sender, EventArgs e)
        {
            // Ensure window stays in full screen and on top
            if (this.WindowState != WindowState.Maximized)
            {
                this.WindowState = WindowState.Maximized;
            }
            
            if (!this.IsActive && !this.IsMouseOver)
            {
                this.Activate();
                this.Focus();
            }
            
            // Ensure window style remains None
            if (this.WindowStyle != WindowStyle.None)
            {
                this.WindowStyle = WindowStyle.None;
            }
        }
        
        private IntPtr HwndSourceHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            // Handle window messages to prevent moving/resizing
            const int WM_SYSCOMMAND = 0x0112;
            const int SC_MOVE = 0xF010;
            const int SC_SIZE = 0xF000;
            const int SC_MINIMIZE = 0xF020;
            const int SC_MAXIMIZE = 0xF030;
            const int SC_CLOSE = 0xF060;
            
            if (msg == WM_SYSCOMMAND)
            {
                int command = (int)wParam & 0xFFF0;
                if (command == SC_MOVE || command == SC_SIZE || command == SC_MINIMIZE || command == SC_CLOSE)
                {
                    handled = true;
                    return IntPtr.Zero; // Block the command
                }
            }
            
            return IntPtr.Zero;
        }
        
        private void Window_StateChanged(object sender, EventArgs e)
        {
            // Prevent window from being minimized
            if (this.WindowState != WindowState.Maximized)
            {
                this.WindowState = WindowState.Maximized;
            }
        }
        
        private void Window_SourceInitialized(object sender, EventArgs e)
        {
            // Force full screen mode when window source is initialized
            this.WindowState = WindowState.Maximized;
            this.WindowStyle = WindowStyle.None;
            this.ResizeMode = ResizeMode.NoResize;
            this.Topmost = true;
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
