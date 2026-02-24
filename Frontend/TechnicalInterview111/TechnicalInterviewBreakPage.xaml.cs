using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Windows.Interop;
using System.Threading.Tasks;
using HRInterview;
using TechnicalInterview111.Services;
using TechnicalInterview111.Config;

namespace TechnicalInterview111
{
    [SupportedOSPlatform("windows")]
    public partial class TechnicalInterviewBreakPage : Window
    {
        private readonly string userId;
        private readonly string username;
        private readonly TechnicalInterview111.Services.AuthenticationService _authService;
        private readonly TechnicalInterview111.Services.TechnicalInterviewService _technicalInterviewService;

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

        public TechnicalInterviewBreakPage(string userId, string username, TechnicalInterview111.Services.AuthenticationService authService, TechnicalInterview111.Services.TechnicalInterviewService technicalInterviewService)
        {
            InitializeComponent();
            this.userId = userId;
            this.username = username;
            this._authService = authService;
            this._technicalInterviewService = technicalInterviewService;
            
            // Ensure the button is properly initialized
            this.Loaded += Window_Loaded;
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            // Ensure the continue button is enabled and clickable
            if (ContinueButton != null)
            {
                ContinueButton.IsEnabled = true;
                ContinueButton.Focusable = true;
                ContinueButton.Click += ContinueButton_Click;
            }
            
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
                Console.WriteLine($"Technical interview completed. Calling evaluation in background...");
                var evaluationResult = await _technicalInterviewService.EvaluateAnswersAsync(userId);
                Console.WriteLine($"Technical interview evaluation completed in background. Average score: {evaluationResult?.average_score}");
            }
            catch (Exception ex)
            {
                // Log the error but don't show to user
                Console.WriteLine($"Error during technical interview evaluation: {ex.Message}");
            }
        }

        private void ContinueButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // Temporarily disable keyboard hook to ensure button works
                if (_hookID != IntPtr.Zero)
                {
                    UnhookWindowsHookEx(_hookID);
                    _hookID = IntPtr.Zero;
                }
                
                // Stop focus timer to prevent interference
                if (focusTimer != null)
                {
                    focusTimer.Stop();
                }
                
                // Immediately show HR interview instruction page
                var hrInstructionPage = new HRInterview.InstructionPage(username);
                hrInstructionPage.Show();
                
                // Close the break page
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
                    Console.WriteLine("Error proceeding to HR interview. Please contact support.");
                }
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
            // Ensure window stays on top, but don't interfere with button clicks
            if (!this.IsActive && !this.IsMouseOver)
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