using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading; 
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Controls.Primitives;
using System.Windows.Media.Animation;
using TechnicalInterview111.Services;

namespace TechnicalInterview111
{
    public partial class MainWindow : Window
    {
        // Delegate for the keyboard hook
        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        // Process whitelist - REMOVED: System check now handled by SafeExamBrowser

        // Background periodic checking - REMOVED: Exam grid removed, creating blank slate

        // Import necessary Windows API functions
        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private const int HOTKEY_ID = 1;
        private const uint MOD_ALT = 0x0001;
        private const uint VK_TAB = 0x09;
        private const int VK_SNAPSHOT = 0x2C; // Add Print Screen key constant
        private const int SC_PRINTSCREEN = 0x0001; // Add Print Screen system command constant

        private HwndSource _source;

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        private const int HWND_TOPMOST = -1;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_SHOWWINDOW = 0x0040;

        [DllImport("user32.dll")]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll")]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll")]
        private static extern bool GetKeyboardState(byte[] lpKeyState);

        [DllImport("user32.dll")]
        private static extern short GetKeyState(int nVirtKey);

        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int VK_ESCAPE = 0x1B;
        private const int VK_LWIN = 0x5B;
        private const int VK_RWIN = 0x5C;
        private const int VK_LMENU = 0xA4;
        private const int VK_RMENU = 0xA5;

        private static IntPtr _hookID = IntPtr.Zero;
        private static LowLevelKeyboardProc _proc = HookCallback;

        // AuthenticationService removed - now handled by SafeExamBrowser

        public MainWindow()
        {
            InitializeComponent();
            // AuthenticationService initialization removed - now handled by SafeExamBrowser

            // Exam timer initialization - REMOVED: Exam grid removed, creating blank slate

            // this.Closing += (s, e) => cameraControl.StopCamera();

            // Register for application closing event
            this.Closing += MainWindow_Closing;

            // Add Ctrl+C handler
            Console.CancelKeyPress += (sender, e) =>
            {
                e.Cancel = true; // Prevent the default Ctrl+C behavior
                Application.Current.Dispatcher.Invoke(() =>
                {
                    this.Close();
                });
            };

            this.SourceInitialized += MainWindow_SourceInitialized;
            
            // Add Loaded event to immediately launch instruction page when launched from SafeExamBrowser
            this.Loaded += MainWindow_Loaded;
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                // Validate launch token and proceed accordingly
                if (!ValidateLaunchToken())
                {
                    Console.WriteLine("Invalid launch token. Application will shutdown.");
                    Application.Current.Shutdown();
                    return;
                }

                // Extract username from command line arguments
                string username = ExtractUsernameFromArgs();
                
                if (string.IsNullOrEmpty(username))
                {
                    Console.WriteLine("No username provided. Application will shutdown.");
                    Application.Current.Shutdown();
                    return;
                }

                Console.WriteLine($"Technical Interview launched with username: {username}");
                
                // Hide this window immediately to prevent blank screen
                this.WindowState = WindowState.Minimized;
                this.ShowInTaskbar = false;
                this.Visibility = Visibility.Hidden;
                
                // Immediately launch the instruction page in full screen
                await LaunchInstructionPageAsync(username);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in MainWindow_Loaded: {ex.Message}");
                MessageBox.Show($"Error starting application: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                Application.Current.Shutdown();
            }
        }

        private void MainWindow_SourceInitialized(object sender, EventArgs e)
        {
            // Get the window handle
            IntPtr handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle)?.AddHook(WindowProc);
        }

        /// <summary>
        /// Validates that the application was launched with proper tokens from SafeExamBrowser
        /// </summary>
        /// <returns>True if launch token is valid, false otherwise</returns>
        private bool ValidateLaunchToken()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                
                // Check for required flags
                bool hasFromSafeExamBrowser = args.Contains("--from-safebrowser");
                bool hasStartInstruction = args.Contains("--start-instruction");
                bool hasUsername = args.Contains("--username");
                
                if (!hasFromSafeExamBrowser || !hasStartInstruction || !hasUsername)
                {
                    Console.WriteLine($"Invalid launch arguments. Required: --from-safebrowser --start-instruction --username");
                    Console.WriteLine($"Received: {string.Join(" ", args)}");
                    return false;
                }
                
                Console.WriteLine("Launch token validation successful.");
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error validating launch token: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Extracts username from command line arguments
        /// </summary>
        /// <returns>Username if found, null otherwise</returns>
        private string ExtractUsernameFromArgs()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                
                for (int i = 0; i < args.Length - 1; i++)
                {
                    if (args[i] == "--username" && i + 1 < args.Length)
                    {
                        string username = args[i + 1];
                        Console.WriteLine($"Extracted username: {username}");
                        return username;
                    }
                }
                
                Console.WriteLine("Username not found in command line arguments");
                return null;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error extracting username: {ex.Message}");
                return null;
            }
        }

        private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_SYSCOMMAND = 0x0112;
            
            if (msg == WM_SYSCOMMAND)
            {
                int command = wParam.ToInt32() & 0xFFF0;
                if (command == SC_PRINTSCREEN)
                {
                    handled = true;
                    return IntPtr.Zero;
                }
            }
            return IntPtr.Zero;
        }

        private async Task LaunchInstructionPageAsync(string username)
        {
            try
            {
                Console.WriteLine("Launching Technical Interview instruction page...");
                
                // Set up the window hook for hotkey registration
                _source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
                _source.AddHook(HwndHook);

                // Register Alt+Tab hotkey
                RegisterHotKey(_source.Handle, HOTKEY_ID, MOD_ALT, VK_TAB);
                
                // Hook keyboard for security
                HookKeyboard();
                
                // Launch the instruction page in full screen
                var instructionPage = new InstructionPage(username);
                instructionPage.Owner = this;
                instructionPage.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                instructionPage.WindowState = WindowState.Maximized;
                instructionPage.WindowStyle = WindowStyle.None;
                instructionPage.ResizeMode = ResizeMode.NoResize;
                instructionPage.Topmost = true;
                
                // Set a flag to indicate this was launched from SafeExamBrowser
                // This will prevent the instruction page from starting its own interview flow
                instructionPage.Tag = "launched-from-safebrowser";
                
                // Handle instruction page closing to start the actual interview
                instructionPage.Closed += async (s, args) =>
                {
                    // Start the actual interview when instruction page is closed
                    await StartActualInterview();
                };
                
                instructionPage.Show();
                instructionPage.Activate();
                instructionPage.Focus();
                
                // Force the instruction page to stay on top
                SetWindowPos(new WindowInteropHelper(instructionPage).Handle, 
                            (IntPtr)HWND_TOPMOST, 
                            0, 0, 0, 0, 
                            SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
                
                Console.WriteLine("Instruction page launched successfully in full screen.");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error launching instruction page: {ex.Message}");
                MessageBox.Show($"Error launching instruction page: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void MainWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {

            // ─────── STOP CAMERA ───────
            // cameraControl.StopCamera();
            // ───────────────────────────


            // Cleanup when closing
            if (_hookID != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookID);
                _hookID = IntPtr.Zero;
            }

            // Note: App check timer removed - now handled globally by SafeExamBrowser

            // Unregister the hotkey when the window is closing
            if (_source != null)
            {
                UnregisterHotKey(_source.Handle, HOTKEY_ID);
            }
        }

        // System check functionality - REMOVED: Now handled globally by SafeExamBrowser

        // StartExam_Click - REMOVED: No longer needed (authentication handled by SafeExamBrowser)

        // ShowLoginInterface - REMOVED: No longer needed

        // LoginButton_Click - REMOVED: Now handled by SafeExamBrowser

        // ShowLoginError - REMOVED: No longer needed

        // ShowCameraCaptureOverlay - REMOVED: Now handled by SafeExamBrowser

        // InitializeCameraPreview - REMOVED: Now handled by SafeExamBrowser

        // CapturePhotoButton_Click - REMOVED: Now handled by SafeExamBrowser

        // CancelCaptureButton_Click - REMOVED: Now handled by SafeExamBrowser

        // CheckUserStatusAndProceed - REMOVED: Now handled by SafeExamBrowser

        // ShowRound1NotCompletedMessage - REMOVED: Now handled by SafeExamBrowser

        // LaunchRound1 - REMOVED: Now handled by SafeExamBrowser

        // CheckIfUserPassedRound1 - REMOVED: Now handled by SafeExamBrowser

        // ShowRound1PassedConfirmation - REMOVED: Now handled by SafeExamBrowser

        // This method is no longer needed since we go directly to StartActualInterview
        // private void ShowTechnicalInterviewInterface()
        // {
        //     // Hide login and camera overlay
        //     loginStackPanel.Visibility = Visibility.Collapsed;
        //     cameraOverlay.Visibility = Visibility.Collapsed;
        //     
        //     // Show technical interview interface
        //     // interviewStackPanel.Visibility = Visibility.Visible;
        //     
        //     // Update status message
        //     statusText.Text = "Technical Interview interface ready. You can now start the interview.";
        //     statusText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4CAF50")); // Green
        //     
        //     // Bring the main window back to front
        //     this.WindowState = WindowState.Normal;
        //     this.ShowInTaskbar = true;
        //     this.Activate();
        //     this.Focus();
        // }

        // Window_KeyDown - REMOVED: Exam grid removed, creating blank slate

        // ExitExamMode - REMOVED: Exam grid removed, creating blank slate

        private void KillTaskManager()
        {
            foreach (var process in Process.GetProcessesByName("Taskmgr"))
            {
                try { process.Kill(); } catch { }
            }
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

                // Allow Ctrl+Shift+X combination
                if (isCtrlDown && isShiftDown && vkCode == 0x58) // 'X' key
                {
                    return CallNextHookEx(_hookID, nCode, wParam, lParam);
                }

                // Block Alt+Tab, Alt+Esc, Windows key, Print Screen, etc.
                if ((isAltDown && (vkCode == VK_TAB || vkCode == VK_ESCAPE)) || // Alt+Tab, Alt+Esc
                    vkCode == VK_LWIN || vkCode == VK_RWIN ||                    // Windows keys
                    vkCode == VK_SNAPSHOT)                                       // Print Screen key
                {
                    return (IntPtr)1;
                }
            }
            return CallNextHookEx(_hookID, nCode, wParam, lParam);
        }

        private IntPtr HwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_HOTKEY = 0x0312;
            
            if (msg == WM_HOTKEY && wParam.ToInt32() == HOTKEY_ID)
            {
                // Prevent Alt+Tab from showing the window switcher
                handled = true;
            }
            
            return IntPtr.Zero;
        }

        // ExitExam_Click - REMOVED: Exam grid removed, creating blank slate

        // StartInterviewButton_Click - REMOVED: Exam grid removed, creating blank slate

        // StartTechnicalInterviewFlow - REMOVED: Exam grid removed, creating blank slate

        // ShowInstructionPage - REMOVED: Exam grid removed, creating blank slate

        // private async Task ShowVoiceCheckPage()
        // {
        //     // Create and show voice check window
        //     var voiceCheckWindow = new VoiceCheckWindow();
        //     voiceCheckWindow.Owner = this;
        //     voiceCheckWindow.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            
        //     // Show the voice check window and wait for it to close
        //     voiceCheckWindow.ShowDialog();
        // }

        private async Task StartActualInterview()
        {
            try
            {
                Console.WriteLine("Starting actual Technical Interview...");
                
                // Camera capture already handled by SafeExamBrowser, so we go directly to the interview
                string username = ExtractUsernameFromArgs();
                
                // Hook keyboard to prevent Alt+Tab and other shortcuts
                HookKeyboard();

                // Background checking now handled by SafeExamBrowser
                
                // TODO: Launch the actual technical interview interface here
                // This could be a new window or page that contains the actual interview questions
                Console.WriteLine($"Technical Interview started for user: {username}");
                
                // For now, show a message that the interview is ready
                MessageBox.Show($"Technical Interview is ready to begin for user: {username}", 
                               "Interview Ready", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error starting actual interview: {ex.Message}");
                MessageBox.Show($"Error starting interview: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // InitializeExam - REMOVED: Exam grid removed, creating blank slate

        // StartTechnicalInterview - REMOVED: No longer needed (authentication handled by SafeExamBrowser)

        // AdminLogin_Click - REMOVED: Exam grid removed, creating blank slate

        // MainWindow_PreviewKeyDown - REMOVED: Exam grid removed, creating blank slate

        // OnClosing - REMOVED: Exam grid removed, creating blank slate

        // Window_StateChanged - REMOVED: Exam grid removed, creating blank slate



        // GetRunningProcesses - REMOVED: System check now handled by SafeExamBrowser

        // SubmitButton_Click - REMOVED: Exam grid removed, creating blank slate

        // ExamTimer_Tick - REMOVED: Exam grid removed, creating blank slate




    }

    // ScorePage - REMOVED: Exam grid removed, creating blank slate
}