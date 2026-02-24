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
using SafeExamBrowser.Services;
using System.Windows.Media.Animation;
using System.Windows.Data;
using SafeExamBrowser.Models;
using System.Net.Http;

namespace SafeExamBrowser
{
    public partial class MainWindow : Window
    {
        // Delegate for the keyboard hook
        private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        // Whitelist of allowed processes - only these will be allowed to run
        private readonly HashSet<string> allowedProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            // System processes
            "System", "smss", "csrss", "wininit", "services", "lsass", "svchost",
            "winlogon", "fontdrvhost", "dwm", "TextInputHost", "explorer", "SearchHost",
            "ShellExperienceHost", "ApplicationFrameHost", "RuntimeBroker",
            "sihost", "taskhostw", "conhost", "dllhost", "ctfmon","msvsmon", "visual Studio",
            // .NET and Visual Studio related (for development)
            "devenv", "vshost", "MSBuild", "ServiceHub", "PerfWatson2","Cursor", "dotnet","Code",
            // Database tools
            "MongoDBCompass",
            // All exam applications - these will be allowed to run globally
            "SafeExamBrowser", "TechnicalInterview", "TechnicalInterview111", "HRInterview"
           
            // Our own process - will be filled in at runtime
            // "SafeExamBrowser" or actual executable name
        };

        // Background periodic checking
        private DispatcherTimer appCheckTimer;
        private DispatcherTimer examTimer;
        private DispatcherTimer taskViewMonitorTimer;
        private bool examModeActive = false;
        private const int CHECK_INTERVAL_MS = 5000; // Check every 5 seconds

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
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        private const int HWND_TOPMOST = -1;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_SHOWWINDOW = 0x0040;

        [DllImport("user32.dll")]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        // Mouse/Touchpad hook delegate and function
        public delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);
       
        [DllImport("user32.dll")]
        private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        // Gesture-related functions for blocking touchpad gestures
        [DllImport("user32.dll")]
        private static extern bool SetGestureConfig(IntPtr hwnd, uint dwReserved, uint cIDs, IntPtr pGestureConfig, uint cbSize);

        [DllImport("user32.dll")]
        private static extern bool GetGestureInfo(IntPtr hGestureInfo, IntPtr pGestureInfo);

        [DllImport("user32.dll")]
        private static extern bool CloseGestureInfoHandle(IntPtr hGestureInfo);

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

        [DllImport("user32.dll")]
        private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);

        [DllImport("user32.dll")]
        private static extern bool GetSystemMetrics(int nIndex);

        [DllImport("user32.dll")]
        private static extern bool BlockInput(bool fBlockIt);

        [DllImport("user32.dll")]
        private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool EnableWindow(IntPtr hWnd, bool bEnable);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDesktopWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        [DllImport("user32.dll")]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("advapi32.dll")]
        private static extern int RegCreateKeyEx(IntPtr hKey, string lpSubKey, uint Reserved, string lpClass, uint dwOptions, uint samDesired, IntPtr lpSecurityAttributes, out IntPtr phkResult, out uint lpdwDisposition);

        [DllImport("advapi32.dll")]
        private static extern int RegSetValueEx(IntPtr hKey, string lpValueName, uint Reserved, uint dwType, byte[] lpData, uint cbData);

        [DllImport("advapi32.dll")]
        private static extern int RegCloseKey(IntPtr hKey);

        [DllImport("advapi32.dll")]
        private static extern int RegDeleteValue(IntPtr hKey, string lpValueName);

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        private static extern bool SetThreadDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("user32.dll")]
        private static extern IntPtr GetDpiForWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint dwAffinity);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool MoveWindow(IntPtr hWnd, int X, int Y, int nWidth, int nHeight, bool bRepaint);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        private const int WH_KEYBOARD_LL = 13;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int VK_ESCAPE = 0x1B;
       
        // Mouse/Touchpad hook constants for blocking gestures
        private const int WH_MOUSE_LL = 14;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_LBUTTONUP = 0x0202;
        private const int WM_MOUSEMOVE = 0x0200;
        private const int WM_MOUSEWHEEL = 0x020A;
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_RBUTTONUP = 0x0205;
        private const int WM_MBUTTONDOWN = 0x0207;
        private const int WM_MBUTTONUP = 0x0208;
       
        // Touchpad gesture detection constants
        private const int WM_GESTURE = 0x0119;
        private const int WM_GESTURENOTIFY = 0x011A;
        private const int VK_LWIN = 0x5B;
        private const int VK_RWIN = 0x5C;
        private const int VK_LMENU = 0xA4;
        private const int VK_RMENU = 0xA5;

        // Task View and gesture constants
        private const uint SPI_SETGESTUREVISUALIZATION = 0x0094;
        private const uint SPIF_UPDATEINIFILE = 0x01;
        private const uint SPIF_SENDCHANGE = 0x02;
        private const int SM_TABLETPC = 86;
        private const int SW_HIDE = 0;
        private const int SW_SHOW = 5;
        private const uint GW_HWNDNEXT = 2;
        private const uint WM_CLOSE = 0x0010;
        private const uint WM_DESTROY = 0x0002;
       
        // Registry constants
        private const uint REG_DWORD = 4;
        private const uint KEY_SET_VALUE = 0x0002;
        private const uint KEY_CREATE_SUB_KEY = 0x0004;
        private const uint REG_OPTION_NON_VOLATILE = 0;

        // Display affinity constants
        private const uint WDA_NONE = 0x00000000;
        private const uint WDA_MONITOR = 0x00000001;
        private const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

        private static IntPtr _hookID = IntPtr.Zero;
        private static IntPtr _mouseHookID = IntPtr.Zero;
        private static LowLevelKeyboardProc _proc = HookCallback;
        private static LowLevelMouseProc _mouseProc = MouseHookCallback;

        private AuthenticationService _authService;
        private CameraCaptureWindow _currentCameraWindow;

        public MainWindow()
        {
            InitializeComponent();
            _authService = new AuthenticationService();

            // Initialize exam timer
            examTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            examTimer.Tick += ExamTimer_Tick;

            // this.Closing += (s, e) => cameraControl.StopCamera();

            // Add our own process name to the allowed list
            string currentProcessName = Process.GetCurrentProcess().ProcessName;
            allowedProcesses.Add(currentProcessName);

            // Setup the background app checking timer
            appCheckTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(CHECK_INTERVAL_MS)
            };
            appCheckTimer.Tick += AppCheckTimer_Tick;

            // Setup Task View monitoring timer
            taskViewMonitorTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(1000) // Check every second
            };
            taskViewMonitorTimer.Tick += TaskViewMonitorTimer_Tick;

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

            // Disable Task View immediately when application starts
            DisableTaskViewOnStartup();

            // Initial detection
            DetectRunningApps();

            this.Loaded += MainWindow_Loaded;
            this.PreviewKeyDown += MainWindow_PreviewKeyDown;
            this.SourceInitialized += MainWindow_SourceInitialized;
        }

        private void MainWindow_SourceInitialized(object sender, EventArgs e)
        {
            // Get the window handle
            IntPtr handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle)?.AddHook(WindowProc);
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

        private void MainWindow_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {

            // ─────── STOP CAMERA ───────
            // cameraControl.StopCamera();
            // ───────────────────────────

            // Re-enable Task View when application is closing
            EnableTaskView();

            // Unblock touchpad gestures when application is closing
            UnblockTouchpadGestures();

            // Cleanup when closing
            if (_hookID != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookID);
                _hookID = IntPtr.Zero;
            }

            // Stop the timers
            appCheckTimer.Stop();
            taskViewMonitorTimer.Stop();

            // Unregister the hotkey when the window is closing
            if (_source != null)
            {
                UnregisterHotKey(_source.Handle, HOTKEY_ID);
            }
        }

        private void AppCheckTimer_Tick(object sender, EventArgs e)
        {
            if (examModeActive)
            {
                // When in exam mode, automatically close unauthorized processes
                CloseUnauthorizedProcesses(true);
                KillTaskManager();
            }
            else
            {
                // When in system check mode, automatically update the list
                DetectRunningApps();
            }
        }

        private void TaskViewMonitorTimer_Tick(object sender, EventArgs e)
        {
            // ENHANCED TARGETED Task View monitoring - only disable Task View, not other system functions
            try
            {
                // METHOD 1: Hide Task View windows if they appear
                HideTaskViewWindows();
               
                // METHOD 2: Ensure Task View is disabled via registry
                DisableTaskViewViaRegistry();
               
                // METHOD 3: Ensure Task View button is disabled
                DisableTaskViewButton();
               
                // METHOD 4: Kill any Task View processes that might have started
                KillTaskViewProcessesTargeted();
               
                // METHOD 5: Ensure three-finger gesture is disabled
                DisableThreeFingerGesture();
               
                // METHOD 6: Ensure touchpad gestures are disabled
                DisableTouchpadTaskViewGestures();
               
                // METHOD 7: Ensure keyboard shortcuts are disabled
                DisableTaskViewKeyboardShortcuts();
               
                // METHOD 8: Check for and hide any Task View windows that might have appeared
                string[] taskViewWindowClasses = {
                    "TaskListThumbnailWnd",
                    "TaskListHostWnd",
                    "TaskListOverlayWnd"
                };

                foreach (string className in taskViewWindowClasses)
                {
                    IntPtr window = FindWindow(className, null);
                    if (window != IntPtr.Zero && IsWindowVisible(window))
                    {
                        ShowWindow(window, SW_HIDE);
                        EnableWindow(window, false);
                    }
                }
               
                Console.WriteLine("TaskViewMonitorTimer: ENHANCED TARGETED Task View monitoring completed");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in ENHANCED Task View monitoring: {ex.Message}");
            }
        }

        private void DetectRunningApps()
        {
            runningAppsList.Items.Clear();

            // Get list of unauthorized processes
            List<Process> unauthorizedProcesses = GetUnauthorizedProcesses();

            Console.WriteLine($"Found {unauthorizedProcesses.Count} unauthorized processes");

            foreach (var process in unauthorizedProcesses)
            {
                try
                {
                    ListBoxItem item = new ListBoxItem();
                   
                    // Get process details
                    string processTitle = process.MainWindowTitle;
                    string processName = process.ProcessName;
                   
                    // Special handling for browsers
                    if (IsBrowserProcess(process))
                    {
                        processName = GetBrowserKey(process);
                        processTitle = "Browser Window";
                    }

                    TextBlock appName = new TextBlock
                    {
                        Text = !string.IsNullOrEmpty(processTitle)
                               ? $"{processName} - {processTitle}"
                               : processName,
                        VerticalAlignment = VerticalAlignment.Center
                    };

                    item.Content = appName;
                    item.Tag = process.Id;

                    runningAppsList.Items.Add(item);
                    Console.WriteLine($"Added to list: {processName} - {processTitle}");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error adding {process.ProcessName} to list: {ex.Message}");
                }
            }

            UpdateWarningMessage();
        }

        private void UpdateWarningMessage()
        {
            if (runningAppsList.Items.Count == 0)
            {
                warningMessage.Text = "No background applications detected. You can start the exam.";
                warningMessage.Foreground = Brushes.Green;
                startExamButton.IsEnabled = true;
            }
            else
            {
                warningMessage.Text = $"{runningAppsList.Items.Count} background applications detected. Please click the 'Close All Apps' button to close these applications before starting the exam.";
                warningMessage.Foreground = Brushes.Red;
                startExamButton.IsEnabled = false;
            }
        }

        private List<Process> GetUnauthorizedProcesses()
        {
            Dictionary<string, Process> unauthorizedProcesses = new Dictionary<string, Process>();
            Process[] allProcesses = Process.GetProcesses();

            Console.WriteLine($"Total processes found: {allProcesses.Length}");

            foreach (var process in allProcesses)
            {
                try
                {
                    // Debug: Print process information
                    Console.WriteLine($"Checking process: {process.ProcessName} - Title: {process.MainWindowTitle}");

                    // Skip allowed processes
                    if (allowedProcesses.Contains(process.ProcessName))
                    {
                        Console.WriteLine($"Skipping allowed process: {process.ProcessName}");
                        continue;
                    }

                    // Special handling for browsers
                    if (IsBrowserProcess(process))
                    {
                        // For browsers, we only want to add the main process
                        if (IsMainBrowserProcess(process))
                        {
                            string key = GetBrowserKey(process);
                            if (!unauthorizedProcesses.ContainsKey(key))
                            {
                                Console.WriteLine($"Adding main browser process: {process.ProcessName}");
                                unauthorizedProcesses.Add(key, process);
                            }
                        }
                        continue;
                    }

                    // Skip processes without a main window title
                    if (string.IsNullOrEmpty(process.MainWindowTitle))
                    {
                        Console.WriteLine($"Skipping process without window title: {process.ProcessName}");
                        continue;
                    }

                    // Skip processes with empty window titles
                    if (process.MainWindowTitle.Trim() == "")
                    {
                        Console.WriteLine($"Skipping process with empty window title: {process.ProcessName}");
                        continue;
                    }

                    // Skip system processes
                    if (IsSystemProcess(process))
                    {
                        Console.WriteLine($"Skipping system process: {process.ProcessName}");
                        continue;
                    }

                    // Get process path
                    string processPath = "";
                    try
                    {
                        processPath = process.MainModule?.FileName ?? string.Empty;
                    }
                    catch
                    {
                        processPath = "Access denied";
                    }

                    // Skip processes from system directories
                    if (processPath.StartsWith(@"C:\Windows\", StringComparison.OrdinalIgnoreCase) ||
                        processPath.StartsWith(@"C:\Program Files\", StringComparison.OrdinalIgnoreCase) ||
                        processPath.StartsWith(@"C:\Program Files (x86)\", StringComparison.OrdinalIgnoreCase))
                    {
                        Console.WriteLine($"Skipping system directory process: {process.ProcessName} from {processPath}");
                        continue;
                    }

                    // Add to the unauthorized list
                    Console.WriteLine($"Adding unauthorized process: {process.ProcessName} - {process.MainWindowTitle}");
                    unauthorizedProcesses.Add(process.ProcessName, process);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error processing {process.ProcessName}: {ex.Message}");
                }
            }

            return unauthorizedProcesses.Values.ToList();
        }

        private bool IsBrowserProcess(Process process)
        {
            string[] browserProcesses = new[]
            {
                "msedge", "chrome", "firefox", "iexplore", "opera",
                "MicrosoftEdge", "MicrosoftEdgeCP", "MicrosoftEdgeUpdate"
            };

            return browserProcesses.Contains(process.ProcessName, StringComparer.OrdinalIgnoreCase);
        }

        private bool IsMainBrowserProcess(Process process)
        {
            // For Edge, the main process is usually the one with the window title
            if (process.ProcessName.Equals("msedge", StringComparison.OrdinalIgnoreCase) ||
                process.ProcessName.Equals("MicrosoftEdge", StringComparison.OrdinalIgnoreCase))
            {
                return !string.IsNullOrEmpty(process.MainWindowTitle) &&
                       !process.ProcessName.Contains("CP") &&
                       !process.ProcessName.Contains("Update");
            }

            // For other browsers, similar logic can be added
            return true;
        }

        private string GetBrowserKey(Process process)
        {
            // Create a unique key for the browser
            if (process.ProcessName.Equals("msedge", StringComparison.OrdinalIgnoreCase) ||
                process.ProcessName.Equals("MicrosoftEdge", StringComparison.OrdinalIgnoreCase))
            {
                return "Microsoft Edge";
            }
            // Add other browsers as needed
            return process.ProcessName;
        }

        private bool IsSystemProcess(Process process)
        {
            try
            {
                // Skip processes with specific names that are typically system services
                string[] systemProcessNames = new[]
                {
                    "ServiceHub", "svchost", "RuntimeBroker", "dllhost", "conhost",
                    "csrss", "wininit", "services", "lsass", "smss", "winlogon",
                    "fontdrvhost", "dwm", "TextInputHost", "SearchHost", "ShellExperienceHost",
                    "ApplicationFrameHost", "sihost", "taskhostw", "ctfmon", "msvsmon",
                    "explorer", "System", "Registry", "Memory Compression", "WmiPrvSE",
                    "spoolsv", "WUDFHost", "WmiApSrv", "WmiPrvSE", "WmiPrvSE",
                    "WmiPrvSE", "WmiPrvSE", "WmiPrvSE", "WmiPrvSE", "WmiPrvSE"
                };

                if (systemProcessNames.Contains(process.ProcessName, StringComparer.OrdinalIgnoreCase))
                {
                    Console.WriteLine($"Process {process.ProcessName} is in system process list");
                    return true;
                }

               

                // Skip processes with minimal resource usage
                if (process.WorkingSet64 < 5 * 1024 * 1024) // Less than 5MB of RAM
                {
                    Console.WriteLine($"Process {process.ProcessName} has low memory usage: {process.WorkingSet64 / 1024 / 1024}MB");
                    return true;
                }

                return false;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error checking if {process.ProcessName} is system process: {ex.Message}");
                return true;
            }
        }

        private void CloseUnauthorizedProcesses(bool automatic = false)
        {
            List<Process> unauthorizedProcesses = GetUnauthorizedProcesses();
            int closedCount = 0;

            foreach (var process in unauthorizedProcesses)
            {
                try
                {
                    process.Kill();
                    closedCount++;
                }
                catch { }
            }

            if (automatic && closedCount > 0)
            {
                // Show notification that processes were closed (but don't disrupt the exam)
                statusText.Text = $"Closed {closedCount} unauthorized application(s)";
                statusMessage.Visibility = Visibility.Visible;

                // Hide the message after a few seconds
                DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                timer.Tick += (s, e) =>
                {
                    statusMessage.Visibility = Visibility.Collapsed;
                    (s as DispatcherTimer).Stop();
                };
                timer.Start();
            }

            // If not in exam mode, refresh the UI list
            if (!examModeActive)
            {
                DetectRunningApps();
            }
        }

        private void KillApp_Click(object sender, RoutedEventArgs e)
        {
            Button button = sender as Button;
            int processId = (int)button.Tag;

            try
            {
                Process process = Process.GetProcessById(processId);
                process.Kill();
               
                // Remove the item from the list
                var listBoxItem = FindParent<ListBoxItem>(button);
                if (listBoxItem != null && listBoxItem.Parent != null)
                {
                    runningAppsList.Items.Remove(listBoxItem.DataContext);
                }
               
                // Update warning message
                UpdateWarningMessage();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error closing application: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private T FindParent<T>(DependencyObject child) where T : DependencyObject
        {
            DependencyObject parent = VisualTreeHelper.GetParent(child);
            if (parent == null) return null;

            if (parent is T parentOfType)
                return parentOfType;

            return FindParent<T>(parent);
        }

        private void CloseAllButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var processes = GetRunningProcesses();
               
                // Kill all processes
                foreach (var process in processes)
                {
                    try
                    {
                        process.Kill();
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Error closing process {process.ProcessName}: {ex.Message}");
                    }
                }

                // Clear the list and update UI
                runningAppsList.Items.Clear();
                UpdateWarningMessage();
                startExamButton.IsEnabled = runningAppsList.Items.Count == 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error closing applications: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            DetectRunningApps();
        }

        private void StartExam_Click(object sender, RoutedEventArgs e)
        {
            // examModeActive is still needed for logic
            examModeActive = true;

            // Disable Task View to prevent three-finger swipe up gesture
            DisableTaskView();

            // Close all unauthorized processes
            CloseUnauthorizedProcesses();

            // Smooth fade out of preExamGrid, then show examGrid
            var fadeOut = (Storyboard)FindResource("FadeOutStoryboard");
            fadeOut.Completed += (s, args) =>
            {
                preExamGrid.Visibility = Visibility.Collapsed;
                examGrid.Opacity = 1;
                examGrid.Visibility = Visibility.Visible;

                // Start the background checking timer
                appCheckTimer.Start();
               
                // Start Task View monitoring timer
                taskViewMonitorTimer.Start();
               
                HookKeyboard();
                statusMessage.Visibility = Visibility.Visible;
                statusText.Text = "Exam mode activated. All unauthorized applications have been closed.";
                statusText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4CAF50"));

            };
            Storyboard.SetTarget(fadeOut, preExamGrid);
            fadeOut.Begin();
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            // Set up the window hook for hotkey registration
            _source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            _source.AddHook(HwndHook);

            // Register Alt+Tab hotkey
            RegisterHotKey(_source.Handle, HOTKEY_ID, MOD_ALT, VK_TAB);

            // Initial detection of running apps
            DetectRunningApps();
           
            // Start the background checking timer for system check mode
            appCheckTimer.Start();
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            // ESC key to close application completely
            if (e.Key == Key.Escape)
            {
                e.Handled = true; // Prevent the key from being processed further
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        // Show confirmation dialog
                        var result = MessageBox.Show(
                            "Are you sure you want to exit the application completely?",
                            "Exit Application",
                            MessageBoxButton.YesNo,
                            MessageBoxImage.Question);

                        if (result == MessageBoxResult.Yes)
                        {
                            // Close the application completely
                            Application.Current.Shutdown();
                        }
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Error closing application: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }));
                return;
            }

            if (!examModeActive) return;



            // Block other Ctrl/Alt combos
            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control ||
                (Keyboard.Modifiers & ModifierKeys.Alt) == ModifierKeys.Alt)
            {
                e.Handled = true;
            }
        }



        private void EmergencyShutdown()
        {
            try
            {
                // Re-enable Task View before emergency shutdown
                EnableTaskView();

                MessageBox.Show("Emergency shutdown initiated. All processes will be force-closed.",
                              "Emergency Shutdown", MessageBoxButton.OK, MessageBoxImage.Warning);

                // Force close all TechnicalInterview processes immediately
                CloseTechnicalInterviewProcesses();

                // Force close any remaining exam-related processes
                var processesToKill = new[] { "TechnicalInterview", "TechnicalInterview111", "SafeExamBrowser" };
                foreach (var processName in processesToKill)
                {
                    try
                    {
                        var processes = Process.GetProcessesByName(processName);
                        foreach (var process in processes)
                        {
                            try
                            {
                                Console.WriteLine($"Emergency killing process: {processName} (PID: {process.Id})");
                                process.Kill();
                            }
                            catch (Exception ex)
                            {
                                Console.WriteLine($"Error killing {processName}: {ex.Message}");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Error finding {processName} processes: {ex.Message}");
                    }
                }

                // Exit immediately
                Environment.Exit(0);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error during emergency shutdown: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                Environment.Exit(1);
            }
        }

        // private void AdminPasswordBox_KeyDown(object sender, KeyEventArgs e)
        // {
        //     if (e.Key == Key.Enter)
        //     {
        //         ExitButton_Click(sender, e);
        //     }
        // }

        private async void ExitExamMode()
        {
            try
            {
                // Re-enable Task View before exiting
                EnableTaskView();

                // Logout from the backend API
                await _authService.LogoutAsync();
               
                // Stop the periodic checking
                appCheckTimer.Stop();
               
                // Stop Task View monitoring timer
                taskViewMonitorTimer.Stop();

                // Remove keyboard hook
                if (_hookID != IntPtr.Zero)
                {
                    UnhookWindowsHookEx(_hookID);
                    _hookID = IntPtr.Zero;
                }

                // Close TechnicalInterview processes before shutting down
                CloseTechnicalInterviewProcesses();

                // Set shutdown mode to prevent window closing events
                Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;

                // Close all windows
                foreach (Window window in Application.Current.Windows)
                {
                    window.Close();
                }

                // Exit the application
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error exiting exam mode: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void CloseTechnicalInterviewProcesses()
        {
            try
            {
                // Find and close all TechnicalInterview processes
                var technicalInterviewProcesses = Process.GetProcessesByName("TechnicalInterview");
                foreach (var process in technicalInterviewProcesses)
                {
                    try
                    {
                        Console.WriteLine($"Closing TechnicalInterview process: {process.Id}");
                        process.Kill();
                        process.WaitForExit(5000); // Wait up to 5 seconds
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Error closing TechnicalInterview process {process.Id}: {ex.Message}");
                    }
                }

                // Also check for any remaining TechnicalInterview111 processes
                var technicalInterview111Processes = Process.GetProcessesByName("TechnicalInterview111");
                foreach (var process in technicalInterview111Processes)
                {
                    try
                    {
                        Console.WriteLine($"Closing TechnicalInterview111 process: {process.Id}");
                        process.Kill();
                        process.WaitForExit(5000); // Wait up to 5 seconds
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Error closing TechnicalInterview111 process {process.Id}: {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in CloseTechnicalInterviewProcesses: {ex.Message}");
            }
        }

        private void KillTaskManager()
        {
            foreach (var process in Process.GetProcessesByName("Taskmgr"))
            {
                try { process.Kill(); } catch { }
            }
        }

        private void KillTaskViewProcesses()
        {
            try
            {
                // Kill any Task View related processes
                string[] taskViewProcesses = {
                    "SearchHost",
                    "ShellExperienceHost",
                    "RuntimeBroker"
                };

                foreach (string processName in taskViewProcesses)
                {
                    foreach (var process in Process.GetProcessesByName(processName))
                    {
                        try
                        {
                            // Check if this process is related to Task View
                            if (process.MainWindowTitle.ToLower().Contains("task view") ||
                                process.MainWindowTitle.ToLower().Contains("virtual desktop"))
                            {
                                process.Kill();
                                Console.WriteLine($"Killed Task View process: {processName}");
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"Error killing Task View process {processName}: {ex.Message}");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in KillTaskViewProcesses: {ex.Message}");
            }
        }

        private void ForceTaskViewWindowsOffScreen()
        {
            try
            {
                // Force Task View windows to move off-screen
                string[] taskViewWindowClasses = {
                    "TaskListThumbnailWnd",
                    "TaskListHostWnd",
                    "TaskListOverlayWnd"
                };

                foreach (string className in taskViewWindowClasses)
                {
                    IntPtr window = FindWindow(className, null);
                    if (window != IntPtr.Zero)
                    {
                        // Move window far off-screen (-10000, -10000)
                        MoveWindow(window, -10000, -10000, 1, 1, false);
                        ShowWindow(window, SW_HIDE);
                        EnableWindow(window, false);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in ForceTaskViewWindowsOffScreen: {ex.Message}");
            }
        }

        private void DisableTaskView()
        {
            try
            {
                Console.WriteLine("Starting ENHANCED TARGETED Task View disabling method...");
               
                // METHOD 1: Disable Task View via registry (most effective)
                DisableTaskViewViaRegistry();
               
                // METHOD 2: Hide Task View windows
                HideTaskViewWindows();
               
                // METHOD 3: Disable Task View gesture visualization
                SystemParametersInfo(SPI_SETGESTUREVISUALIZATION, 0, IntPtr.Zero, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
               
                // METHOD 4: Disable Task View via Group Policy (more aggressive)
                DisableTaskViewViaGroupPolicy();
               
                // METHOD 5: Disable Task View button in taskbar
                DisableTaskViewButton();
               
                // METHOD 6: Kill Task View related processes (targeted)
                KillTaskViewProcessesTargeted();
               
                // METHOD 7: Disable three-finger gesture specifically for Task View
                DisableThreeFingerGesture();
               
                // METHOD 8: Disable touchpad gestures that trigger Task View
                DisableTouchpadTaskViewGestures();
               
                // METHOD 9: Disable keyboard shortcuts that trigger Task View
                DisableTaskViewKeyboardShortcuts();
               
                // METHOD 10: Block Task View gestures at hardware level (preserves normal touchpad functionality)
                BlockTouchpadGestures();
               
                Console.WriteLine("ENHANCED TARGETED Task View disabling completed");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in Task View disabling: {ex.Message}");
            }
        }

        private void DisableTaskViewOnStartup()
        {
            try
            {
                // ENHANCED TARGETED Task View disabling immediately when application starts
                Console.WriteLine("Starting ENHANCED TARGETED Task View disabling on application startup...");
               
                // METHOD 1: Disable Task View via registry immediately
                DisableTaskViewViaRegistry();
               
                // METHOD 2: Hide Task View windows immediately
                HideTaskViewWindows();
               
                // METHOD 3: Disable Task View gesture visualization immediately
                SystemParametersInfo(SPI_SETGESTUREVISUALIZATION, 0, IntPtr.Zero, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
               
                // METHOD 4: Disable Task View via Group Policy immediately
                DisableTaskViewViaGroupPolicy();
               
                // METHOD 5: Disable Task View button immediately
                DisableTaskViewButton();
               
                // METHOD 6: Kill Task View processes immediately
                KillTaskViewProcessesTargeted();
               
                // METHOD 7: Disable three-finger gesture immediately
                DisableThreeFingerGesture();
               
                // METHOD 8: Disable touchpad gestures immediately
                DisableTouchpadTaskViewGestures();
               
                        // METHOD 9: Disable keyboard shortcuts immediately
        DisableTaskViewKeyboardShortcuts();
       
        // METHOD 10: Block Task View gestures at hardware level (preserves normal touchpad functionality)
        BlockTouchpadGestures();
               
                Console.WriteLine("ENHANCED TARGETED Task View disabling on startup completed");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in Task View disabling on startup: {ex.Message}");
            }
        }

        private void HideTaskViewWindows()
        {
            try
            {
                // Hide Task View windows
                string[] taskViewWindowClasses = {
                    "TaskListThumbnailWnd",
                    "TaskListHostWnd",
                    "TaskListOverlayWnd"
                };

                foreach (string className in taskViewWindowClasses)
                {
                    IntPtr window = FindWindow(className, null);
                    if (window != IntPtr.Zero)
                    {
                        ShowWindow(window, SW_HIDE);
                        EnableWindow(window, false);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in HideTaskViewWindows: {ex.Message}");
            }
        }

        private void DisableTaskViewViaRegistry()
        {
            try
            {
                // TARGETED: Only disable Task View via registry, not other system functions
                string registryPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
                IntPtr hKey;
                uint disposition;
               
                int result = RegCreateKeyEx(IntPtr.Zero, registryPath, 0, null, REG_OPTION_NON_VOLATILE,
                    KEY_SET_VALUE | KEY_CREATE_SUB_KEY, IntPtr.Zero, out hKey, out disposition);
               
                if (result == 0)
                {
                    // Delete TaskViewEnabled value to disable Task View (proper method)
                    RegDeleteValue(hKey, "TaskViewEnabled");
                    RegDeleteValue(hKey, "AllowTaskView");
                   
                    RegCloseKey(hKey);
                    Console.WriteLine("Task View disabled via registry (TARGETED method)");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error disabling Task View via registry: {ex.Message}");
            }
        }

        private void EnableTaskView()
        {
            try
            {
                // TARGETED: Only re-enable Task View, not other system functions
               
                // Method 1: Re-enable gesture visualization
                SystemParametersInfo(SPI_SETGESTUREVISUALIZATION, 1, IntPtr.Zero, SPIF_UPDATEINIFILE | SPIF_SENDCHANGE);
               
                // Method 2: Re-enable Task View via registry
                EnableTaskViewViaRegistry();
               
                // Method 3: Re-enable Task View windows if they exist
                IntPtr taskViewWindow = FindWindow("TaskListThumbnailWnd", null);
                if (taskViewWindow != IntPtr.Zero)
                {
                    ShowWindow(taskViewWindow, SW_SHOW);
                    EnableWindow(taskViewWindow, true);
                }
               
                // Method 4: Re-enable Task View host window
                IntPtr taskViewHost = FindWindow("TaskListHostWnd", null);
                if (taskViewHost != IntPtr.Zero)
                {
                    ShowWindow(taskViewHost, SW_SHOW);
                    EnableWindow(taskViewHost, true);
                }
               
                // Method 5: Re-enable Task View overlay window
                IntPtr taskViewOverlay = FindWindow("TaskListOverlayWnd", null);
                if (taskViewOverlay != IntPtr.Zero)
                {
                    ShowWindow(taskViewOverlay, SW_SHOW);
                    EnableWindow(taskViewOverlay, true);
                }
               
                Console.WriteLine("Task View re-enabled using TARGETED methods");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error re-enabling Task View: {ex.Message}");
            }
        }

        private void EnableTaskViewViaRegistry()
        {
            try
            {
                // TARGETED: Only re-enable Task View via registry, not other system functions
                string registryPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
                IntPtr hKey;
                uint disposition;
               
                int result = RegCreateKeyEx(IntPtr.Zero, registryPath, 0, null, REG_OPTION_NON_VOLATILE,
                    KEY_SET_VALUE | KEY_CREATE_SUB_KEY, IntPtr.Zero, out hKey, out disposition);
               
                if (result == 0)
                {
                    // Set TaskViewEnabled to 1 to enable Task View
                    byte[] value = BitConverter.GetBytes(1);
                    RegSetValueEx(hKey, "TaskViewEnabled", 0, REG_DWORD, value, (uint)value.Length);
                   
                    // Set AllowTaskView to 1
                    RegSetValueEx(hKey, "AllowTaskView", 0, REG_DWORD, value, (uint)value.Length);
                   
                    RegCloseKey(hKey);
                    Console.WriteLine("Task View re-enabled via registry (TARGETED method)");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error re-enabling Task View via registry: {ex.Message}");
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

                // Emergency shutdown: Ctrl+Shift+E
                if (isCtrlDown && isShiftDown && vkCode == 0x45) // 'E' key
                {
                    // Dispatch to UI thread for emergency shutdown
                    Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        var result = MessageBox.Show(
                            "Emergency shutdown requested!\n\nThis will force-close all exam processes.\n\nContinue?",
                            "Emergency Shutdown",
                            MessageBoxButton.YesNo,
                            MessageBoxImage.Warning);
                       
                        if (result == MessageBoxResult.Yes)
                        {
                            // Force close all TechnicalInterview processes immediately
                            try
                            {
                                var processesToKill = new[] { "TechnicalInterview", "TechnicalInterview111", "SafeExamBrowser" };
                                foreach (var processName in processesToKill)
                                {
                                    try
                                    {
                                        var processes = Process.GetProcessesByName(processName);
                                        foreach (var process in processes)
                                        {
                                            try
                                            {
                                                Console.WriteLine($"Emergency killing process: {processName} (PID: {process.Id})");
                                                process.Kill();
                                            }
                                            catch (Exception ex)
                                            {
                                                Console.WriteLine($"Error killing {processName}: {ex.Message}");
                                            }
                                        }
                                    }
                                    catch (Exception ex)
                                    {
                                        Console.WriteLine($"Error finding {processName} processes: {ex.Message}");
                                    }
                                }
                                Environment.Exit(0);
                            }
                            catch (Exception ex)
                            {
                                MessageBox.Show($"Error during emergency shutdown: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                                Environment.Exit(1);
                            }
                        }
                    }));
                    return (IntPtr)1; // Block the key combination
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

        private void ExitExam_Click(object sender, RoutedEventArgs e)
        {
            ExitExamMode();
        }

        private async void LoginButton_Click(object sender, RoutedEventArgs e)
        {
            // Clear any previous error messages at the start of each login attempt
            errorMessage.Text = "";
            errorMessageBorder.Visibility = Visibility.Collapsed;
            
            // Validate before disabling the button
            var loginButton = sender as Button;

            string email = userIdTextBox.Text?.Trim();
            string password = (passwordBox.Visibility == Visibility.Visible ? passwordBox.Password : passwordTextBox.Text) ?? string.Empty;

            if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
            {
                errorMessage.Text = "Please enter both email and password.";
                errorMessageBorder.Visibility = Visibility.Visible;
                userIdTextBox.Focus();
                return;
            }

            // Now disable the button and show progress
            if (loginButton != null)
            {
                loginButton.IsEnabled = false;
                loginButton.Content = "Signing In...";
                loginButton.Opacity = 0.7;
            }

            try
            {
                Console.WriteLine($"🔍 Attempting login for email: {email}");
                // Use the updated authentication service with detailed error messages
                var (isValid, authErrorMessage) = await _authService.ValidateUserWithErrorAsync(email, password);
                Console.WriteLine($"🔍 Login result - Valid: {isValid}, Error: '{authErrorMessage}'");
                if (isValid)
                {
                    errorMessageBorder.Visibility = Visibility.Collapsed;

                    // Set credentials for all services after login
                    var userId = _authService.GetCurrentUserId();
                    var token = _authService.GetCurrentToken();
                   
                                         // Set up exam mode first
                     examModeActive = true;
                     
                     // Pass AuthenticationService to ExamPage
                     ExamPage.SetAuthenticationService(_authService);
                     
                     // Show camera capture for face verification
                     // User round checking will happen AFTER successful face comparison
                    {
                        // Show the camera window immediately after successful login
                        if (OperatingSystem.IsWindows())
                        {
                            // Check if a camera window is already open
                            if (_currentCameraWindow != null && _currentCameraWindow.IsVisible)
                            {
                                // Bring existing window to front
                                _currentCameraWindow.Activate();
                                _currentCameraWindow.Focus();
                                return;
                            }

                            _currentCameraWindow = new CameraCaptureWindow(email, _authService);
                            _currentCameraWindow.Owner = this;
                            _currentCameraWindow.WindowStartupLocation = WindowStartupLocation.CenterScreen; // Center the window
                           
                            // Handle window closing to clear the reference and reset error state
                            _currentCameraWindow.Closed += (s, args) => 
                            {
                                _currentCameraWindow = null;
                                // Reset error message state when camera window is closed
                                Dispatcher.Invoke(() =>
                                {
                                    errorMessage.Text = "";
                                    errorMessageBorder.Visibility = Visibility.Collapsed;
                                });
                            };
                           
                            _currentCameraWindow.Show();
                        }
                        else
                        {
                            MessageBox.Show("Camera capture is only supported on Windows.",
                                          "Platform Not Supported",
                                          MessageBoxButton.OK,
                                          MessageBoxImage.Warning);
                        }
                    }

                    // Move exam mode setup to background to avoid blocking UI
                    _ = Task.Run(async () =>
                    {
                        try
                        {
                            // Hook keyboard to prevent Alt+Tab and other shortcuts
                            await Dispatcher.InvokeAsync(() => HookKeyboard());

                            // Make window topmost
                            await Dispatcher.InvokeAsync(() => this.Topmost = true);

                            // Show status message
                            await Dispatcher.InvokeAsync(() =>
                            {
                                statusMessage.Visibility = Visibility.Visible;
                                statusText.Text = "Exam mode activated. All unauthorized applications have been closed.";
                                statusText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#4CAF50")); // Material Design Green
                            });



                            // Force the window to stay on top and update its state
                            await Dispatcher.InvokeAsync(() =>
                            {
                                SetWindowPos(new WindowInteropHelper(this).Handle,
                                            (IntPtr)HWND_TOPMOST,
                                            0, 0, 0, 0,
                                            SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
                            });

                            // Ensure the admin section is visible and accessible
                            await Dispatcher.InvokeAsync(() =>
                            {
                                var adminBorder = this.FindName("adminBorder") as Border;
                                if (adminBorder != null)
                                {
                                    adminBorder.Visibility = Visibility.Visible;
                                    adminBorder.IsEnabled = true;
                                    Canvas.SetZIndex(adminBorder, 1000);
                                }
                            });

                            // Force a UI refresh
                            await Dispatcher.InvokeAsync(() => this.UpdateLayout());

                            // Ensure the window is activated and focused
                            await Dispatcher.InvokeAsync(() =>
                            {
                                this.Activate();
                                this.Focus();
                                SetForegroundWindow(new WindowInteropHelper(this).Handle);
                            });

                            // Ensure main window stays on top after camera window is shown
                            await Dispatcher.InvokeAsync(() =>
                            {
                                this.Activate();
                                this.Focus();
                                SetForegroundWindow(new WindowInteropHelper(this).Handle);
                                SetWindowPos(new WindowInteropHelper(this).Handle,
                                            (IntPtr)HWND_TOPMOST,
                                            0, 0, 0, 0,
                                            SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW);
                            });
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"Error in background exam setup: {ex.Message}");
                        }
                    });
                }
                else
                {
                    string displayMessage = authErrorMessage ?? "Invalid email or password. Please try again.";
                   
                    // Ensure we never have an empty error message
                    if (string.IsNullOrWhiteSpace(displayMessage))
                    {
                        displayMessage = "Invalid email or password. Please try again.";
                    }
                   
                    Console.WriteLine($"Setting error message: '{displayMessage}'");
                    Console.WriteLine($"Error message length: {displayMessage?.Length ?? 0}");
                   
                    errorMessage.Text = displayMessage;
                    errorMessageBorder.Visibility = Visibility.Visible;
                   
                    Console.WriteLine($"Error message set to: '{errorMessage.Text}'");
                    Console.WriteLine($"Error border visibility: {errorMessageBorder.Visibility}");
                   
                    // Clear the password field for security
                    passwordBox.Password = "";
                   
                    // Focus back to the password field for easy retry
                    passwordBox.Focus();
                }
            }
            catch (Exception ex)
            {
                // Provide more specific error messages based on the exception type
                string errorMessageText;
                if (ex is HttpRequestException)
                {
                    errorMessageText = "Unable to connect to the server. Please check your internet connection and try again.";
                }
                else if (ex is TaskCanceledException)
                {
                    errorMessageText = "Login request timed out. Please try again.";
                }
                else
                {
                    errorMessageText = "An error occurred during login. Please try again.";
                }
               
                errorMessage.Text = errorMessageText;
                errorMessageBorder.Visibility = Visibility.Visible;
                Console.WriteLine($"Login error: {ex.Message}");
            }
            finally
            {
                // Restore the button state
                if (loginButton != null)
                {
                    loginButton.IsEnabled = true;
                    loginButton.Content = "Sign In";
                    loginButton.Opacity = 1.0;
                }
            }
        }

        private void InitializeExam()
        {
            // Minimal build: just show a message
            MessageBox.Show("Exam initialization (UI panels skipped in minimal build)");
            // examModePanel.Visibility = Visibility.Visible;
            // loginPanel.Visibility = Visibility.Collapsed;
            // ... rest of your exam initialization code
        }

        private void AdminLogin_Click(object sender, RoutedEventArgs e)
        {
            // Create a simple password dialog for admin login
            var passwordBox = new PasswordBox();
            var stackPanel = new StackPanel();
            stackPanel.Children.Add(new TextBlock { Text = "Enter admin password:", Margin = new Thickness(0, 0, 0, 10) });
            stackPanel.Children.Add(passwordBox);

            var dialog = new Window
            {
                Title = "Admin Login",
                Content = stackPanel,
                SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                ResizeMode = ResizeMode.NoResize,
                Width = 300,
                Padding = new Thickness(20)
            };

            var buttonPanel = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            var loginButton = new Button { Content = "Login", Width = 80, Height = 30, Margin = new Thickness(0, 0, 10, 0) };
            var cancelButton = new Button { Content = "Cancel", Width = 80, Height = 30 };

            loginButton.Click += async (s, args) =>
            {
                // Use the authentication service to validate admin password
                bool isValid = await _authService.ValidateAdminAsync(passwordBox.Password);
                if (isValid)
                {
                    dialog.DialogResult = true;
                    dialog.Close();
                    MessageBox.Show("Admin access granted!", "Success", MessageBoxButton.OK, MessageBoxImage.Information);
                    // Handle admin access here
                }
                else
                {
                    MessageBox.Show("Invalid password!", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            };

            cancelButton.Click += (s, args) =>
            {
                dialog.DialogResult = false;
                dialog.Close();
            };

            buttonPanel.Children.Add(loginButton);
            buttonPanel.Children.Add(cancelButton);
            stackPanel.Children.Add(buttonPanel);

            dialog.ShowDialog();
        }

        private void MainWindow_PreviewKeyDown(object sender, KeyEventArgs e)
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

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            // Only show popup if not shutting down
            if (!Application.Current.ShutdownMode.HasFlag(ShutdownMode.OnExplicitShutdown))
            {
                if (examModeActive)
                {
                    e.Cancel = true;
                    MessageBox.Show("You cannot close the exam window during the exam.");
                }
                else
                {
                    // If not in exam mode, minimize to system tray instead of closing
                    e.Cancel = true;
                    this.WindowState = WindowState.Minimized;
                    this.ShowInTaskbar = false;
                    MessageBox.Show("SafeExamBrowser has been minimized to system tray. It will continue monitoring in the background.\n\nTo completely exit, use the Exit button in the application.",
                                  "Application Minimized", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            base.OnClosing(e);
        }

        private void Window_StateChanged(object sender, EventArgs e)
        {
            // Allow minimizing - don't auto-close
            // if (this.WindowState == WindowState.Minimized)
            //     this.Close();
        }

        private void UserIdTextBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                passwordBox.Focus();
                e.Handled = true;
            }
        }

        private List<Process> GetRunningProcesses()
        {
            return GetUnauthorizedProcesses();
        }

        private void SubmitButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Show confirmation dialog
                var result = MessageBox.Show(
                    "Are you sure you want to submit your exam? This action cannot be undone.",
                    "Confirm Submission",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);

                if (result == MessageBoxResult.Yes)
                {
                    // Stop the exam timer
                    if (examTimer != null)
                    {
                        examTimer.Stop();
                    }

                    // Show completion message and shutdown application
                    MessageBox.Show(
                        "Your exam has been submitted successfully!\n\nThank you for completing the exam.",
                        "Exam Complete",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                   
                        // Exit exam mode and close the application
                        ExitExamMode();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    $"Error submitting exam: {ex.Message}",
                    "Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void ExamTimer_Tick(object sender, EventArgs e)
        {
            // Timer tick logic will be handled in ExamPage
        }

        private void TogglePasswordButton_Click(object sender, RoutedEventArgs e)
        {
            var button = (Button)sender;
            var iconImage = (Image)button.Content;
            int caretIndex = 0;
           
            if (passwordBox.Visibility == Visibility.Visible)
            {
                // Show password (currently masked, will become visible)
                // Since PasswordBox doesn't expose CaretIndex, we'll use the length
                caretIndex = passwordBox.Password?.Length ?? 0;
                
                passwordTextBox.Text = passwordBox.Password;
                passwordBox.Visibility = Visibility.Collapsed;
                passwordTextBox.Visibility = Visibility.Visible;
                passwordTextBox.Focus();
                
                // Set cursor position to the end (best we can do for PasswordBox)
                passwordTextBox.CaretIndex = Math.Min(caretIndex, passwordTextBox.Text.Length);
               
                // Update icon to show "hide" state (open eye - because password is now visible)
                iconImage.Source = new BitmapImage(new Uri("pack://application:,,,/Assets/icons8-eye-50.png"));
                button.ToolTip = "Hide password";
            }
            else
            {
                // Hide password (currently visible, will become masked)
                // Capture caret index before switching
                caretIndex = passwordTextBox.CaretIndex;
                
                passwordBox.Password = passwordTextBox.Text;
                passwordTextBox.Visibility = Visibility.Collapsed;
                passwordBox.Visibility = Visibility.Visible;
                passwordBox.Focus();
                
                // Update icon to show "show" state (closed eye - because password is now hidden)
                iconImage.Source = new BitmapImage(new Uri("pack://application:,,,/Assets/icons8-closed-eye-50.png"));
                button.ToolTip = "Show password";
            }
        }

        private void PasswordTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            // Keep the password box in sync with the text box
            passwordBox.Password = passwordTextBox.Text;
        }

        private void ForgotPassword_Click(object sender, RoutedEventArgs e)
        {
            // Create a dialog window for password reset
            var dialog = new Window
            {
                Title = "Reset Password",
                Width = 400,
                Height = 200,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                ResizeMode = ResizeMode.NoResize
            };

            var panel = new StackPanel
            {
                Margin = new Thickness(20)
            };

            var emailLabel = new TextBlock
            {
                Text = "Enter your registered email:",
                Margin = new Thickness(0, 0, 0, 10)
            };

            var emailBox = new TextBox
            {
                Width = 250,
                Height = 30,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 20)
            };

            var buttonPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            var submitButton = new Button
            {
                Content = "Submit",
                Width = 80,
                Height = 30,
                Margin = new Thickness(0, 0, 10, 0),
                Style = (Style)FindResource("ActionButton")
            };

            var cancelButton = new Button
            {
                Content = "Cancel",
                Width = 80,
                Height = 30,
                Style = (Style)FindResource("DangerButton")
            };

            submitButton.Click += (s, args) =>
            {
                if (string.IsNullOrWhiteSpace(emailBox.Text))
                {
                    MessageBox.Show("Please enter your email address.", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    return;
                }

                // Here you would typically call your password reset service
                MessageBox.Show("Password reset instructions have been sent to your email.",
                              "Password Reset",
                              MessageBoxButton.OK,
                              MessageBoxImage.Information);
                dialog.Close();
            };

            cancelButton.Click += (s, args) => dialog.Close();

            buttonPanel.Children.Add(submitButton);
            buttonPanel.Children.Add(cancelButton);

            panel.Children.Add(emailLabel);
            panel.Children.Add(emailBox);
            panel.Children.Add(buttonPanel);

            dialog.Content = panel;
            dialog.ShowDialog();
        }

        private void CopyAppName_Click(object sender, RoutedEventArgs e)
        {
            if (runningAppsList.SelectedItem != null)
            {
                string appName = runningAppsList.SelectedItem.ToString();
                Clipboard.SetText(appName);
            }
        }

        private void CopyAllApps_Click(object sender, RoutedEventArgs e)
        {
            var allApps = new StringBuilder();
            foreach (var item in runningAppsList.Items)
            {
                allApps.AppendLine(item.ToString());
            }
           
            if (allApps.Length > 0)
            {
                Clipboard.SetText(allApps.ToString());
            }
        }

        // Test method to manually test TechnicalInterview111 launch
        private void TestTechnicalInterviewLaunch_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string directPath = @"..\TechnicalInterview111\bin\Debug\net8.0-windows\TechnicalInterview.exe";
               
                if (File.Exists(directPath))
                {
                    Console.WriteLine($"Testing launch of: {directPath}");
                   
                    var startInfo = new ProcessStartInfo
                    {
                        FileName = directPath,
                        UseShellExecute = true,
                        Arguments = "--from-safebrowser"
                    };
                   
                    var process = Process.Start(startInfo);
                   
                    if (process != null)
                    {
                        Console.WriteLine($"Technical Interview process started successfully with ID: {process.Id}");
                        MessageBox.Show("Technical Interview launched successfully!", "Test Success", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                    else
                    {
                        Console.WriteLine("Failed to start Technical Interview process");
                        MessageBox.Show("Failed to start Technical Interview process", "Test Failed", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
                else
                {
                    Console.WriteLine($"Direct path does not exist: {directPath}");
                    MessageBox.Show($"Technical Interview executable not found at: {directPath}", "File Not Found", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Test launch error: {ex.Message}");
                Console.WriteLine($"Stack trace: {ex.StackTrace}");
                MessageBox.Show($"Test launch error: {ex.Message}", "Test Error", MessageBoxButton.OK, MessageBoxImage.Error);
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

        // Simple method to test TechnicalInterview111 launch - call this from anywhere
        public static void TestLaunchTechnicalInterview()
        {
            try
            {
                string directPath = @"..\TechnicalInterview111\bin\Debug\net8.0-windows\TechnicalInterview.exe";
               
                if (File.Exists(directPath))
                {
                    Console.WriteLine($"Testing launch of: {directPath}");
                   
                    var startInfo = new ProcessStartInfo
                    {
                        FileName = directPath,
                        UseShellExecute = true,
                        Arguments = "--from-safebrowser"
                    };
                   
                    var process = Process.Start(startInfo);
                   
                    if (process != null)
                    {
                        Console.WriteLine($"Technical Interview process started successfully with ID: {process.Id}");
                        // Don't show message box - just let it run silently
                    }
                    else
                    {
                        Console.WriteLine("Failed to start Technical Interview process");
                        MessageBox.Show("Failed to start Technical Interview process", "Test Failed", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                }
                else
                {
                    Console.WriteLine($"Direct path does not exist: {directPath}");
                    MessageBox.Show($"Technical Interview executable not found at: {directPath}", "File Not Found", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Test launch error: {ex.Message}");
                Console.WriteLine($"Stack trace: {ex.StackTrace}");
                MessageBox.Show($"Test launch error: {ex.Message}", "Test Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // NEW AGGRESSIVE TASK VIEW DISABLING METHODS

        private void DisableWindowsKeyCombinations()
        {
            try
            {
                // Disable Windows key combinations that could trigger Task View
                string[] registryPaths = {
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer",
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System"
                };

                foreach (string path in registryPaths)
                {
                    IntPtr hKey;
                    uint disposition;
                   
                    int result = RegCreateKeyEx(IntPtr.Zero, path, 0, null, REG_OPTION_NON_VOLATILE,
                        KEY_SET_VALUE | KEY_CREATE_SUB_KEY, IntPtr.Zero, out hKey, out disposition);
                   
                    if (result == 0)
                    {
                        // Disable Windows key
                        byte[] disableWinKey = BitConverter.GetBytes(1);
                        RegSetValueEx(hKey, "NoWinKeys", 0, REG_DWORD, disableWinKey, (uint)disableWinKey.Length);
                       
                        // Disable Alt+Tab
                        byte[] disableAltTab = BitConverter.GetBytes(1);
                        RegSetValueEx(hKey, "NoAltTab", 0, REG_DWORD, disableAltTab, (uint)disableAltTab.Length);
                       
                        // Disable Task Manager
                        byte[] disableTaskMgr = BitConverter.GetBytes(1);
                        RegSetValueEx(hKey, "DisableTaskMgr", 0, REG_DWORD, disableTaskMgr, (uint)disableTaskMgr.Length);
                       
                        RegCloseKey(hKey);
                    }
                }
               
                Console.WriteLine("Windows key combinations disabled");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error disabling Windows key combinations: {ex.Message}");
            }
        }

        private void DisableTaskViewViaGroupPolicy()
        {
            try
            {
                // Use Group Policy approach to disable Task View
                string[] groupPolicyPaths = {
                    @"SOFTWARE\Policies\Microsoft\Windows\Explorer",
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer"
                };

                foreach (string path in groupPolicyPaths)
                {
                    IntPtr hKey;
                    uint disposition;
                   
                    int result = RegCreateKeyEx(IntPtr.Zero, path, 0, null, REG_OPTION_NON_VOLATILE,
                        KEY_SET_VALUE | KEY_CREATE_SUB_KEY, IntPtr.Zero, out hKey, out disposition);
                   
                    if (result == 0)
                    {
                        // Disable Task View via Group Policy
                        byte[] disableTaskView = BitConverter.GetBytes(0);
                        RegSetValueEx(hKey, "DisableTaskView", 0, REG_DWORD, disableTaskView, (uint)disableTaskView.Length);
                       
                        // Disable Timeline
                        RegSetValueEx(hKey, "DisableTimeline", 0, REG_DWORD, disableTaskView, (uint)disableTaskView.Length);
                       
                        // Disable People
                        RegSetValueEx(hKey, "DisablePeople", 0, REG_DWORD, disableTaskView, (uint)disableTaskView.Length);
                       
                        RegCloseKey(hKey);
                    }
                }
               
                Console.WriteLine("Task View disabled via Group Policy");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error disabling Task View via Group Policy: {ex.Message}");
            }
        }

        private void DisableExplorerFeatures()
        {
            try
            {
                // Disable Explorer features that enable Task View
                string explorerPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
                IntPtr hKey;
                uint disposition;
               
                int result = RegCreateKeyEx(IntPtr.Zero, explorerPath, 0, null, REG_OPTION_NON_VOLATILE,
                    KEY_SET_VALUE | KEY_CREATE_SUB_KEY, IntPtr.Zero, out hKey, out disposition);
               
                if (result == 0)
                {
                    // Disable Task View button
                    byte[] disableTaskViewButton = BitConverter.GetBytes(0);
                    RegSetValueEx(hKey, "TaskViewButton", 0, REG_DWORD, disableTaskViewButton, (uint)disableTaskViewButton.Length);
                   
                    // Disable Timeline
                    RegSetValueEx(hKey, "Timeline", 0, REG_DWORD, disableTaskViewButton, (uint)disableTaskViewButton.Length);
                   
                    // Disable People
                    RegSetValueEx(hKey, "People", 0, REG_DWORD, disableTaskViewButton, (uint)disableTaskViewButton.Length);
                   
                    // Disable Task View via deletion
                    RegDeleteValue(hKey, "TaskViewEnabled");
                    RegDeleteValue(hKey, "AllowTaskView");
                   
                    RegCloseKey(hKey);
                }
               
                Console.WriteLine("Explorer features disabled");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error disabling Explorer features: {ex.Message}");
            }
        }

        private void SetSystemWidePolicies()
        {
            try
            {
                // Set system-wide policies to disable Task View
                string[] systemPaths = {
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System",
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer"
                };

                foreach (string path in systemPaths)
                {
                    IntPtr hKey;
                    uint disposition;
                   
                    int result = RegCreateKeyEx(IntPtr.Zero, path, 0, null, REG_OPTION_NON_VOLATILE,
                        KEY_SET_VALUE | KEY_CREATE_SUB_KEY, IntPtr.Zero, out hKey, out disposition);
                   
                    if (result == 0)
                    {
                        // Disable Task Manager
                        byte[] disableTaskMgr = BitConverter.GetBytes(1);
                        RegSetValueEx(hKey, "DisableTaskMgr", 0, REG_DWORD, disableTaskMgr, (uint)disableTaskMgr.Length);
                       
                        // Disable Registry Editor
                        byte[] disableRegEdit = BitConverter.GetBytes(1);
                        RegSetValueEx(hKey, "DisableRegistryTools", 0, REG_DWORD, disableRegEdit, (uint)disableRegEdit.Length);
                       
                        // Disable Command Prompt
                        byte[] disableCmd = BitConverter.GetBytes(1);
                        RegSetValueEx(hKey, "DisableCMD", 0, REG_DWORD, disableCmd, (uint)disableCmd.Length);
                       
                        RegCloseKey(hKey);
                    }
                }
               
                Console.WriteLine("System-wide policies set");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error setting system-wide policies: {ex.Message}");
            }
        }

        private void KillTaskViewProcessesAggressively()
        {
            try
            {
                // Kill Task View related processes more aggressively
                string[] taskViewProcesses = {
                    "SearchHost",
                    "ShellExperienceHost",
                    "ApplicationFrameHost",
                    "RuntimeBroker",
                    "explorer"
                };

                foreach (string processName in taskViewProcesses)
                {
                    try
                    {
                        var processes = Process.GetProcessesByName(processName);
                        foreach (var process in processes)
                        {
                            try
                            {
                                Console.WriteLine($"Aggressively killing Task View process: {processName} (PID: {process.Id})");
                                process.Kill();
                            }
                            catch (Exception ex)
                            {
                                Console.WriteLine($"Error killing {processName}: {ex.Message}");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Error finding {processName} processes: {ex.Message}");
                    }
                }
               
                Console.WriteLine("Task View processes killed aggressively");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error killing Task View processes aggressively: {ex.Message}");
            }
        }

        private void DisableTouchpadGestures()
        {
            try
            {
                // Disable touchpad gestures that could trigger Task View
                string[] touchpadPaths = {
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\PrecisionTouchPad",
                    @"SOFTWARE\Synaptics\SynTPEnh",
                    @"SOFTWARE\Alps\Apoint"
                };

                foreach (string path in touchpadPaths)
                {
                    IntPtr hKey;
                    uint disposition;
                   
                    int result = RegCreateKeyEx(IntPtr.Zero, path, 0, null, REG_OPTION_NON_VOLATILE,
                        KEY_SET_VALUE | KEY_CREATE_SUB_KEY, IntPtr.Zero, out hKey, out disposition);
                   
                    if (result == 0)
                    {
                        // Disable three-finger gestures
                        byte[] disableGestures = BitConverter.GetBytes(0);
                        RegSetValueEx(hKey, "ThreeFingerGesture", 0, REG_DWORD, disableGestures, (uint)disableGestures.Length);
                        RegSetValueEx(hKey, "FourFingerGesture", 0, REG_DWORD, disableGestures, (uint)disableGestures.Length);
                       
                        // Disable swipe gestures
                        RegSetValueEx(hKey, "SwipeGesture", 0, REG_DWORD, disableGestures, (uint)disableGestures.Length);
                       
                        RegCloseKey(hKey);
                    }
                }
               
                Console.WriteLine("Touchpad gestures disabled");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error disabling touchpad gestures: {ex.Message}");
            }
        }

        private void ForceTaskViewWindowsOffScreenPermanently()
        {
            try
            {
                // Force all Task View windows off-screen permanently
                string[] taskViewWindowClasses = {
                    "TaskListThumbnailWnd",
                    "TaskListHostWnd",
                    "TaskListOverlayWnd",
                    "TaskListThumbnailWnd",
                    "TaskListHostWnd",
                    "TaskListOverlayWnd"
                };

                foreach (string className in taskViewWindowClasses)
                {
                    IntPtr window = FindWindow(className, null);
                    if (window != IntPtr.Zero)
                    {
                        // Move window far off-screen
                        MoveWindow(window, -10000, -10000, 1, 1, false);
                        ShowWindow(window, SW_HIDE);
                        EnableWindow(window, false);
                        PostMessage(window, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    }
                }

                // Enumerate all windows and move Task View related ones off-screen
                IntPtr desktopWindow = GetDesktopWindow();
                IntPtr currentWindow = GetWindow(desktopWindow, GW_HWNDNEXT);
               
                while (currentWindow != IntPtr.Zero)
                {
                    try
                    {
                        StringBuilder className = new StringBuilder(256);
                        GetClassName(currentWindow, className, className.Capacity);
                       
                        StringBuilder windowText = new StringBuilder(256);
                        GetWindowText(currentWindow, windowText, windowText.Capacity);
                       
                        string classNameStr = className.ToString().ToLower();
                        string windowTextStr = windowText.ToString().ToLower();
                       
                        // Check for Task View related windows
                        if ((classNameStr.Contains("task") ||
                             classNameStr.Contains("list") ||
                             classNameStr.Contains("thumbnail") ||
                             classNameStr.Contains("overlay") ||
                             windowTextStr.Contains("task view") ||
                             windowTextStr.Contains("virtual desktop")) &&
                            IsWindowVisible(currentWindow))
                        {
                            // Move window far off-screen permanently
                            MoveWindow(currentWindow, -10000, -10000, 1, 1, false);
                            ShowWindow(currentWindow, SW_HIDE);
                            EnableWindow(currentWindow, false);
                            PostMessage(currentWindow, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                        }
                    }
                    catch (Exception ex)
                    {
                        // Ignore errors for individual windows
                    }
                   
                    currentWindow = GetWindow(currentWindow, GW_HWNDNEXT);
                }
               
                Console.WriteLine("Task View windows moved off-screen permanently");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error moving Task View windows off-screen: {ex.Message}");
            }
        }

        private void DisableTimelineAndPeople()
        {
            try
            {
                // Disable Windows Timeline and People features
                string[] timelinePaths = {
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced\People",
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced\People\PeopleBand"
                };

                foreach (string path in timelinePaths)
                {
                    IntPtr hKey;
                    uint disposition;
                   
                    int result = RegCreateKeyEx(IntPtr.Zero, path, 0, null, REG_OPTION_NON_VOLATILE,
                        KEY_SET_VALUE | KEY_CREATE_SUB_KEY, IntPtr.Zero, out hKey, out disposition);
                   
                    if (result == 0)
                    {
                        // Disable People/Timeline features
                        byte[] disableValue = BitConverter.GetBytes(0);
                        RegSetValueEx(hKey, "PeopleBand", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                        RegSetValueEx(hKey, "Timeline", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                       
                        RegCloseKey(hKey);
                    }
                }
               
                Console.WriteLine("Timeline and People features disabled");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error disabling Timeline and People: {ex.Message}");
            }
        }

        private void DisableTaskViewButton()
        {
            try
            {
                // Disable Task View button in taskbar
                string registryPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
                IntPtr hKey;
                uint disposition;
               
                int result = RegCreateKeyEx(IntPtr.Zero, registryPath, 0, null, REG_OPTION_NON_VOLATILE,
                    KEY_SET_VALUE | KEY_CREATE_SUB_KEY, IntPtr.Zero, out hKey, out disposition);
               
                if (result == 0)
                {
                    // Disable Task View button
                    byte[] disableValue = BitConverter.GetBytes(0);
                    RegSetValueEx(hKey, "TaskViewButton", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                   
                    RegCloseKey(hKey);
                    Console.WriteLine("Task View button disabled");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error disabling Task View button: {ex.Message}");
            }
        }

        private void KillTaskViewProcessesTargeted()
        {
            try
            {
                // Kill only Task View related processes (targeted approach)
                string[] taskViewProcesses = {
                    "SearchHost",
                    "ShellExperienceHost"
                };

                foreach (string processName in taskViewProcesses)
                {
                    try
                    {
                        var processes = Process.GetProcessesByName(processName);
                        foreach (var process in processes)
                        {
                            try
                            {
                                // Check if this process is specifically related to Task View
                                if (process.MainWindowTitle.ToLower().Contains("task view") ||
                                    process.MainWindowTitle.ToLower().Contains("virtual desktop"))
                                {
                                    process.Kill();
                                    Console.WriteLine($"Killed Task View process: {processName}");
                                }
                            }
                            catch (Exception ex)
                            {
                                Console.WriteLine($"Error killing {processName}: {ex.Message}");
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"Error finding {processName} processes: {ex.Message}");
                    }
                }
               
                Console.WriteLine("Task View processes killed (targeted)");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error killing Task View processes: {ex.Message}");
            }
        }

        private void DisableThreeFingerGesture()
        {
            try
            {
                // COMPREHENSIVE three-finger gesture disabling using correct registry keys
               
                // METHOD 1: Disable Task View gesture specifically
                string[] taskViewGestureKeys = {
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\MultitaskingView\AllUpView",
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\MultitaskingView"
                };

                foreach (string registryPath in taskViewGestureKeys)
                {
                    IntPtr hKey;
                    uint disposition;
                   
                    int result = RegCreateKeyEx(IntPtr.Zero, registryPath, 0, null, REG_OPTION_NON_VOLATILE,
                        KEY_SET_VALUE | KEY_CREATE_SUB_KEY, IntPtr.Zero, out hKey, out disposition);
                   
                    if (result == 0)
                    {
                        // Disable Task View gestures
                        byte[] disableValue = BitConverter.GetBytes(0);
                        RegSetValueEx(hKey, "TaskViewSwipeUp", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                        RegSetValueEx(hKey, "TaskViewThreeFingerSwipe", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                        RegSetValueEx(hKey, "EnableTaskSwipe", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                        RegSetValueEx(hKey, "TaskViewGesture", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                       
                        RegCloseKey(hKey);
                    }
                }
               
                // METHOD 2: Disable Windows touchpad gestures system-wide
                string[] touchpadGestureKeys = {
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\PrecisionTouchPad",
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\PrecisionTouchPad\Status"
                };

                foreach (string registryPath in touchpadGestureKeys)
                {
                    IntPtr hKey;
                    uint disposition;
                   
                    int result = RegCreateKeyEx(IntPtr.Zero, registryPath, 0, null, REG_OPTION_NON_VOLATILE,
                        KEY_SET_VALUE | KEY_CREATE_SUB_KEY, IntPtr.Zero, out hKey, out disposition);
                   
                    if (result == 0)
                    {
                        // Disable specific touchpad gestures
                        byte[] disableValue = BitConverter.GetBytes(0);
                        RegSetValueEx(hKey, "ThreeFingerSwipeUp", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                        RegSetValueEx(hKey, "ThreeFingerGestureEnabled", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                        RegSetValueEx(hKey, "TouchpadGestures", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                       
                        RegCloseKey(hKey);
                    }
                }
               
                // METHOD 3: Disable Edge gestures that can trigger Task View
                string edgeGestureKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\EdgeGesture";
                IntPtr hEdgeKey;
                uint edgeDisposition;
               
                int edgeResult = RegCreateKeyEx(IntPtr.Zero, edgeGestureKey, 0, null, REG_OPTION_NON_VOLATILE,
                    KEY_SET_VALUE | KEY_CREATE_SUB_KEY, IntPtr.Zero, out hEdgeKey, out edgeDisposition);
               
                if (edgeResult == 0)
                {
                    byte[] disableValue = BitConverter.GetBytes(0);
                    RegSetValueEx(hEdgeKey, "DisableEdgeGestures", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                    RegSetValueEx(hEdgeKey, "DisableCornerGestures", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                   
                    RegCloseKey(hEdgeKey);
                }
               
                Console.WriteLine("COMPREHENSIVE three-finger gesture for Task View disabled");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error disabling three-finger gesture: {ex.Message}");
            }
        }

        private void DisableTouchpadTaskViewGestures()
        {
            try
            {
                // COMPREHENSIVE touchpad gesture disabling using multiple methods
               
                // METHOD 1: Disable Windows 10/11 touchpad gestures via system registry
                string[] systemTouchpadKeys = {
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Narrator\NoRoam",
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Narrator\QuickStart",
                    @"SOFTWARE\Microsoft\TabletTip\1.7",
                    @"SOFTWARE\Microsoft\Input\Settings\ControllerProcessor\CursorSpeed",
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Gestures",
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Gestures\NUI"
                };

                foreach (string registryPath in systemTouchpadKeys)
                {
                    IntPtr hKey;
                    uint disposition;
                   
                    int result = RegCreateKeyEx(IntPtr.Zero, registryPath, 0, null, REG_OPTION_NON_VOLATILE,
                        KEY_SET_VALUE | KEY_CREATE_SUB_KEY, IntPtr.Zero, out hKey, out disposition);
                   
                    if (result == 0)
                    {
                        // Disable various gesture settings
                        byte[] disableValue = BitConverter.GetBytes(0);
                        RegSetValueEx(hKey, "ThreeFingerSwipeUp", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                        RegSetValueEx(hKey, "ThreeFingerSwipeDown", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                        RegSetValueEx(hKey, "FourFingerSwipeUp", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                        RegSetValueEx(hKey, "FourFingerSwipeDown", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                        RegSetValueEx(hKey, "EnableGestures", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                        RegSetValueEx(hKey, "TaskSwitchingEnabled", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                       
                        RegCloseKey(hKey);
                    }
                }
               
                // METHOD 2: Disable specific HKEY_CURRENT_USER touchpad settings
                string[] userTouchpadKeys = {
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\PrecisionTouchPad\Gestures",
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\PrecisionTouchPad\Gestures\SwipeUp",
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\PrecisionTouchPad\Gestures\SwipeDown"
                };

                foreach (string registryPath in userTouchpadKeys)
                {
                    IntPtr hKey;
                    uint disposition;
                   
                    int result = RegCreateKeyEx(IntPtr.Zero, registryPath, 0, null, REG_OPTION_NON_VOLATILE,
                        KEY_SET_VALUE | KEY_CREATE_SUB_KEY, IntPtr.Zero, out hKey, out disposition);
                   
                    if (result == 0)
                    {
                        // Disable user-specific touchpad gestures
                        byte[] disableValue = BitConverter.GetBytes(0);
                        RegSetValueEx(hKey, "Enabled", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                        RegSetValueEx(hKey, "ThreeFingerSwipeEnabled", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                        RegSetValueEx(hKey, "SwipeUpAction", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                       
                        RegCloseKey(hKey);
                    }
                }
               
                // METHOD 3: Disable Shell gestures (Windows key combinations)
                string shellGestureKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
                IntPtr hShellKey;
                uint shellDisposition;
               
                int shellResult = RegCreateKeyEx(IntPtr.Zero, shellGestureKey, 0, null, REG_OPTION_NON_VOLATILE,
                    KEY_SET_VALUE | KEY_CREATE_SUB_KEY, IntPtr.Zero, out hShellKey, out shellDisposition);
               
                if (shellResult == 0)
                {
                    byte[] disableValue = BitConverter.GetBytes(0);
                    RegSetValueEx(hShellKey, "EnableShellShortcuts", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                    RegSetValueEx(hShellKey, "DisablePreviewDesktop", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                   
                    RegCloseKey(hShellKey);
                }
               
                Console.WriteLine("COMPREHENSIVE touchpad Task View gestures disabled");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error disabling touchpad Task View gestures: {ex.Message}");
            }
        }

        private void DisableTaskViewKeyboardShortcuts()
        {
            try
            {
                // COMPREHENSIVE keyboard shortcut disabling for Task View
               
                // METHOD 1: Disable Windows+Tab and other Task View shortcuts via registry
                string[] keyboardShortcutKeys = {
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced",
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer",
                    @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System"
                };

                foreach (string registryPath in keyboardShortcutKeys)
                {
                    IntPtr hKey;
                    uint disposition;
                   
                    int result = RegCreateKeyEx(IntPtr.Zero, registryPath, 0, null, REG_OPTION_NON_VOLATILE,
                        KEY_SET_VALUE | KEY_CREATE_SUB_KEY, IntPtr.Zero, out hKey, out disposition);
                   
                    if (result == 0)
                    {
                        // Disable keyboard shortcuts that trigger Task View
                        byte[] disableValue = BitConverter.GetBytes(0);
                        RegSetValueEx(hKey, "EnableTaskSwitcher", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                        RegSetValueEx(hKey, "EnableAltTab", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                        RegSetValueEx(hKey, "TaskSwitchingEnabled", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                        RegSetValueEx(hKey, "DisableWindowsKey", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                       
                        // Specifically disable Windows+Tab
                        RegSetValueEx(hKey, "NoWinTabHotkey", 0, REG_DWORD, BitConverter.GetBytes(1), 4);
                        RegSetValueEx(hKey, "DisableTaskSwitcher", 0, REG_DWORD, BitConverter.GetBytes(1), 4);
                       
                        RegCloseKey(hKey);
                    }
                }
               
                // METHOD 2: Disable specific hotkey registrations
                string hotkeyRegistryPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Hotkey";
                IntPtr hHotkeyKey;
                uint hotkeyDisposition;
               
                int hotkeyResult = RegCreateKeyEx(IntPtr.Zero, hotkeyRegistryPath, 0, null, REG_OPTION_NON_VOLATILE,
                    KEY_SET_VALUE | KEY_CREATE_SUB_KEY, IntPtr.Zero, out hHotkeyKey, out hotkeyDisposition);
               
                if (hotkeyResult == 0)
                {
                    byte[] disableValue = BitConverter.GetBytes(0);
                    RegSetValueEx(hHotkeyKey, "TaskView", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                    RegSetValueEx(hHotkeyKey, "WindowsTab", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                    RegSetValueEx(hHotkeyKey, "SwitchApplication", 0, REG_DWORD, disableValue, (uint)disableValue.Length);
                   
                    RegCloseKey(hHotkeyKey);
                }
               
                Console.WriteLine("COMPREHENSIVE Task View keyboard shortcuts disabled");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error disabling Task View keyboard shortcuts: {ex.Message}");
            }
        }

        // Mouse hook callback to intercept touchpad gestures
        private static IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0)
                {
                    // Only block specific three-finger gestures that trigger Task View
                    // Allow normal mouse/touchpad functionality
                    switch (wParam.ToInt32())
                    {
                        case WM_GESTURE:
                        case WM_GESTURENOTIFY:
                            // Block gesture messages that could trigger Task View
                            Console.WriteLine("Blocked Task View gesture");
                            return (IntPtr)1; // Block the message
                           
                        default:
                            // Allow all other mouse/touchpad input (including two-finger gestures)
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in mouse hook: {ex.Message}");
            }
           
            return CallNextHookEx(_mouseHookID, nCode, wParam, lParam);
        }

        // Gesture blocking method - only for Task View gestures
        private void BlockTouchpadGestures()
        {
            try
            {
                // Install mouse hook to intercept only Task View gesture messages
                using (Process curProcess = Process.GetCurrentProcess())
                using (ProcessModule curModule = curProcess.MainModule)
                {
                    _mouseHookID = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc,
                        GetModuleHandle(curModule.ModuleName), 0);
                }
               
                // Note: We're not using SetGestureConfig to disable all gestures
                // This allows normal touchpad functionality while blocking Task View gestures
               
                Console.WriteLine("Task View gesture blocking enabled (normal touchpad functionality preserved)");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error setting up Task View gesture blocking: {ex.Message}");
            }
        }

        // Unblock Task View gesture blocking when application closes
        private void UnblockTouchpadGestures()
        {
            try
            {
                if (_mouseHookID != IntPtr.Zero)
                {
                    UnhookWindowsHookEx(_mouseHookID);
                    _mouseHookID = IntPtr.Zero;
                }
               
                Console.WriteLine("Task View gesture blocking disabled");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error removing Task View gesture blocking: {ex.Message}");
            }
        }
    }


}