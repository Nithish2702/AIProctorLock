using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Windows.Interop;
using HRInterview.Services;

namespace HRInterview
{
    [SupportedOSPlatform("windows")]
    public partial class HRInterviewBreakPage : Window
    {
        private readonly string userId;
        private readonly string username;
        private readonly HRInterviewService _hrInterviewService;
        private readonly AuthenticationService _authService;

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

        [DllImport("user32.dll")]
        private static extern short GetKeyState(int nVirtKey);

        public HRInterviewBreakPage(string userId, string username, HRInterviewService hrInterviewService, AuthenticationService authService)
        {
            InitializeComponent();
            this.userId = userId;
            this.username = username;
            this._hrInterviewService = hrInterviewService;
            this._authService = authService;
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            // Set up keyboard hooking
            HookKeyboard();

            // Set up focus timer
            focusTimer = new DispatcherTimer();
            focusTimer.Interval = TimeSpan.FromMilliseconds(100);
            focusTimer.Tick += FocusTimer_Tick;
            focusTimer.Start();

            // Start evaluation in background
            StartEvaluationInBackground();
        }

        private async void StartEvaluationInBackground()
        {
            try
            {
                // Call evaluation silently in background
                Console.WriteLine($"HR interview completed. Calling evaluation in background...");
                var evaluationResult = await _hrInterviewService.EvaluateAnswersAsync(userId);
                Console.WriteLine($"HR interview evaluation completed in background. Average score: {evaluationResult?.average_score}");
            }
            catch (Exception ex)
            {
                // Log the error but don't show to user
                Console.WriteLine($"Error during HR interview evaluation: {ex.Message}");
            }
        }

        private void CompleteButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Set shutdown mode to allow all windows to close
                Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                
                // Close the application directly without any popups
                Application.Current.Shutdown();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error completing process: {ex.Message}");
                // Force close the application
                Application.Current.Shutdown();
            }
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            // Block Alt+Tab, Escape, Windows key, etc.
            if (e.Key == Key.Escape || e.Key == Key.Tab || e.Key == Key.LWin || e.Key == Key.RWin)
            {
                e.Handled = true;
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
            // Ensure window stays on top
            if (!this.IsActive)
            {
                this.Activate();
            }
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            // Clean up resources
            if (focusTimer != null)
            {
                focusTimer.Stop();
                focusTimer = null;
            }

            if (_hookID != IntPtr.Zero)
            {
                UnhookWindowsHookEx(_hookID);
                _hookID = IntPtr.Zero;
            }

            if (_source != null)
            {
                _source.RemoveHook(HwndSourceHook);
                _source = null;
            }
        }

        private IntPtr HwndSourceHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            // Handle window messages if needed
            return IntPtr.Zero;
        }
    }
} 