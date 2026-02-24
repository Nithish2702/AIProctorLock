using System.Windows.Controls;
using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Highlighting;
using System.Collections.Generic;
using System.Runtime.Versioning;
using System.Runtime.InteropServices;
using System.Linq;
using System;
using System.Windows.Documents;
using System.Windows.Controls.Primitives;
using System.Threading.Tasks;
using System.Net.Http;
using SafeExamBrowser.Services;

namespace SafeExamBrowser
{
    public partial class CodingQuestionUserControl : UserControl
    {
        private TextEditor codeEditor;
        private CodingQuestion currentQuestion;
        private bool isDarkTheme = false;
        private CodingService _codingService;
        private System.Windows.Threading.DispatcherTimer _autoSaveTimer;
        private readonly SolidColorBrush darkBackground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1E1E1E"));
        private readonly SolidColorBrush darkForeground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#D4D4D4"));
        private readonly SolidColorBrush darkBorder = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3E3E42"));
        private readonly SolidColorBrush darkLineNumbers = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#858585"));
        private readonly SolidColorBrush lightBackground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFFFFF"));
        private readonly SolidColorBrush lightForeground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1E1E1E"));
        private readonly SolidColorBrush lightBorder = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E0E0E0"));
        private readonly SolidColorBrush lightLineNumbers = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#237893"));
        private readonly SolidColorBrush headerBackground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F8F9FA"));
        private readonly SolidColorBrush headerBorder = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E0E0E0"));
        private Dictionary<string, string> languageToDefinition = new Dictionary<string, string>
        {
            { "Python", "Python" },
            { "Java", "Java" },
            { "C", "C++" },
            { "C++", "C++" }
        };

        // Properties to track question position
        public int CurrentQuestionIndex { get; set; } = -1;
        public int TotalQuestions { get; set; } = 0;
        public bool IsLastQuestion => CurrentQuestionIndex >= 0 && TotalQuestions > 0 && CurrentQuestionIndex == TotalQuestions - 1;

        public CodingQuestionUserControl()
        {
            InitializeComponent();
            if (OperatingSystem.IsWindowsVersionAtLeast(7))
            {
                InitializeCodeEditor();
                languageSelector.SelectedIndex = 0; // Default to Python
                InitializeCodingService();
                InitializeAutoSaveTimer();
            }
            else
            {
                throw new PlatformNotSupportedException("Code editor is only supported on Windows 7.0 and later.");
            }
        }

        public void Dispose()
        {
            try
            {
                // Auto-save timer functionality disabled
                // if (_autoSaveTimer != null)
                // {
                //     _autoSaveTimer.Stop();
                //     _autoSaveTimer = null;
                // }

                if (codeEditor != null)
                {
                    // Clear the text to release memory
                    codeEditor.Text = string.Empty;
                    
                    // Remove from parent to release resources
                    if (codeEditorBorder != null && codeEditorBorder.Child == codeEditor)
                    {
                        codeEditorBorder.Child = null;
                    }
                    
                    // Clear the reference
                    codeEditor = null;
                }
                
                // Clear other references
                currentQuestion = null;
                examplesStackPanel?.Children.Clear();
                
                // Dispose coding service
                _codingService?.Dispose();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error disposing CodingQuestionUserControl: {ex.Message}");
            }
        }

        [SupportedOSPlatform("windows7.0")]
        private void InitializeCodeEditor()
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(7))
            {
                throw new PlatformNotSupportedException("Code editor is only supported on Windows 7.0 and later.");
            }

            // Create and configure the code editor
            codeEditor = new TextEditor
            {
                FontFamily = new FontFamily("Consolas"),
                FontSize = 14,
                ShowLineNumbers = true,
                SyntaxHighlighting = HighlightingManager.Instance.GetDefinition("C#"),
                WordWrap = true,
                Background = lightBackground,
                Foreground = lightForeground,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(10),
                Options = {
                    EnableEmailHyperlinks = false,
                    EnableHyperlinks = false,
                    EnableVirtualSpace = false,
                    ShowSpaces = false,
                    ShowTabs = false,
                    ShowEndOfLine = false,
                    EnableTextDragDrop = false
                }
            };

            // Add the editor to the named border
            codeEditorBorder.Child = codeEditor;
        }

        private void InitializeCodingService()
        {
            try
            {
                _codingService = new CodingService();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to initialize CodingService: {ex.Message}");
            }
        }

        private void InitializeAutoSaveTimer()
        {
            // Autosave functionality disabled
            _autoSaveTimer = new System.Windows.Threading.DispatcherTimer();
            _autoSaveTimer.Interval = TimeSpan.FromSeconds(15);
            // _autoSaveTimer.Tick += AutoSaveTimer_Tick; // Disabled
        }

        private async void AutoSaveTimer_Tick(object sender, EventArgs e)
        {
            // Autosave functionality disabled
            // This method is kept for potential future use but is not called
        }

        private string GetCurrentLanguage()
        {
            if (languageSelector.SelectedItem is ComboBoxItem selectedItem)
            {
                // Convert to lowercase to match backend expectations
                string language = selectedItem.Content.ToString().ToLower();
                
                // Handle special case for C++
                if (language == "c++")
                {
                    return "cpp";
                }
                
                return language;
            }
            return "python"; // Default fallback - lowercase
        }

        [SupportedOSPlatform("windows7.0")]
        public async Task LoadQuestion(CodingQuestion question, bool preserveCode = false, int questionIndex = -1, int totalQuestions = 0)
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(7))
            {
                throw new PlatformNotSupportedException("Code editor is only supported on Windows 7.0 and later.");
            }

            Console.WriteLine($"DEBUG: CodingQuestionUserControl.LoadQuestion - Starting to load question: {question?.Title}");
            Console.WriteLine($"DEBUG: CodingQuestionUserControl.LoadQuestion - Question is null: {question == null}");
            Console.WriteLine($"DEBUG: CodingQuestionUserControl.LoadQuestion - Preserve code: {preserveCode}");

            if (question != null)
            {
                // Auto-save timer functionality disabled
                // if (_autoSaveTimer != null && _autoSaveTimer.IsEnabled)
                // {
                //     _autoSaveTimer.Stop();
                // }
                
                currentQuestion = question;
                
                // Set question position information
                CurrentQuestionIndex = questionIndex;
                TotalQuestions = totalQuestions;
                
                Console.WriteLine($"LoadQuestion: Question {CurrentQuestionIndex + 1} of {TotalQuestions}, IsLastQuestion: {IsLastQuestion}");
                
                // Update question details text
                UpdateQuestionDetailsText();
                
                // Update submit button text based on question position
                UpdateSubmitButtonText();
                
                Console.WriteLine($"DEBUG: CodingQuestionUserControl.LoadQuestion - Setting current question: {question.Title}");
                Console.WriteLine($"DEBUG: CodingQuestionUserControl.LoadQuestion - Description length: {question.ProblemDescription?.Length ?? 0}");
                Console.WriteLine($"DEBUG: CodingQuestionUserControl.LoadQuestion - Examples count: {question.Examples?.Count ?? 0}");
                
                // Format the problem description with bold question number
                problemDescriptionTextBlock.Inlines.Clear();
                string description = question.ProblemDescription;
                int colonIndex = description.IndexOf(':');
                if (colonIndex > 0)
                {
                    string questionNumber = description.Substring(0, colonIndex + 1);
                    string restOfDescription = description.Substring(colonIndex + 1);
                    
                    var boldRun = new Run(questionNumber) { FontWeight = FontWeights.Bold };
                    var normalRun = new Run(restOfDescription);
                    
                    problemDescriptionTextBlock.Inlines.Add(boldRun);
                    problemDescriptionTextBlock.Inlines.Add(normalRun);
                }
                else
                {
                    problemDescriptionTextBlock.Text = description;
                }

                Console.WriteLine($"DEBUG: CodingQuestionUserControl.LoadQuestion - Set problem description");

                inputSpecificationTextBlock.Text = question.InputSpecification;
                outputSpecificationTextBlock.Text = question.OutputSpecification;

                Console.WriteLine($"DEBUG: CodingQuestionUserControl.LoadQuestion - Set input/output specifications");

                // Display examples
                examplesStackPanel.Children.Clear();
                Console.WriteLine($"DEBUG: CodingQuestionUserControl.LoadQuestion - Clearing examples panel");
                
                if (question.Examples != null && question.Examples.Any())
                {
                    Console.WriteLine($"DEBUG: CodingQuestionUserControl.LoadQuestion - Adding {question.Examples.Count} examples");
                    foreach (var example in question.Examples)
                    {
                        var examplePanel = new StackPanel();
                        examplePanel.Style = (Style)FindResource("ExamplePanelStyle");
                        
                        var inputBlock = new TextBlock 
                        { 
                            Text = $"Input: {example.Input}",
                            FontWeight = FontWeights.SemiBold,
                            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1976D2"))
                        };
                        
                        var outputBlock = new TextBlock 
                        { 
                            Text = $"Output: {example.Output}",
                            Margin = new Thickness(0, 5, 0, 0),
                            Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#388E3C"))
                        };

                        examplePanel.Children.Add(inputBlock);
                        examplePanel.Children.Add(outputBlock);
                        examplesStackPanel.Children.Add(examplePanel);
                    }
                }
                else
                {
                    Console.WriteLine($"DEBUG: CodingQuestionUserControl.LoadQuestion - No examples to display");
                }

                // Handle code editor - preserve current code if requested
                if (codeEditor != null)
                {
                    if (!preserveCode)
                    {
                        // Only load saved/initial code if not preserving current code
                        string codeToLoad = question.InitialCode;
                        if (!string.IsNullOrEmpty(question.BackendId) && _codingService != null)
                        {
                            try
                            {
                                string savedCode = await _codingService.GetSavedCodeAsync(question.BackendId);
                                if (!string.IsNullOrEmpty(savedCode))
                                {
                                    codeToLoad = savedCode;
                                    Console.WriteLine($"DEBUG: CodingQuestionUserControl.LoadQuestion - Loaded saved code ({savedCode.Length} characters)");
                                }
                                else
                                {
                                    Console.WriteLine($"DEBUG: CodingQuestionUserControl.LoadQuestion - No saved code found, using initial code");
                                }
                            }
                            catch (Exception ex)
                            {
                                Console.WriteLine($"DEBUG: CodingQuestionUserControl.LoadQuestion - Error loading saved code: {ex.Message}, using initial code");
                            }
                        }
                        
                        codeEditor.Text = codeToLoad;
                        Console.WriteLine($"DEBUG: CodingQuestionUserControl.LoadQuestion - Set code in editor");
                    }
                    else
                    {
                        Console.WriteLine($"DEBUG: CodingQuestionUserControl.LoadQuestion - Preserving current code in editor");
                    }
                    
                    codeEditor.Focus();
                }
                else
                {
                    Console.WriteLine($"DEBUG: CodingQuestionUserControl.LoadQuestion - Code editor is null");
                }

                // Auto-save timer functionality disabled
                // if (!string.IsNullOrEmpty(question.BackendId) && _autoSaveTimer != null)
                // {
                //     _autoSaveTimer.Start();
                //     Console.WriteLine($"DEBUG: CodingQuestionUserControl.LoadQuestion - Started auto-save timer");
                // }

                Console.WriteLine($"DEBUG: CodingQuestionUserControl.LoadQuestion - Question loaded successfully: {question.Title}");
            }
            else
            {
                Console.WriteLine($"DEBUG: CodingQuestionUserControl.LoadQuestion - Question is null, cannot load");
            }
        }

        [SupportedOSPlatform("windows7.0")]
        public string GetCurrentCode()
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(7))
            {
                throw new PlatformNotSupportedException("Code editor is only supported on Windows 7.0 and later.");
            }
            return codeEditor?.Text ?? string.Empty;
        }

        [SupportedOSPlatform("windows7.0")]
        private void LanguageSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (languageSelector.SelectedItem is ComboBoxItem selectedItem && codeEditor != null)
            {
                string language = selectedItem.Content.ToString();
                if (languageToDefinition.TryGetValue(language, out string definition))
                {
                    codeEditor.SyntaxHighlighting = HighlightingManager.Instance.GetDefinition(definition);
                }
            }
        }

        [SupportedOSPlatform("windows7.0")]
        private void WordWrapCheckBox_Click(object sender, RoutedEventArgs e)
        {
            if (codeEditor != null)
            {
                codeEditor.WordWrap = wordWrapCheckBox.IsChecked ?? false;
            }
        }

        [SupportedOSPlatform("windows7.0")]
        private void LineNumbersCheckBox_Click(object sender, RoutedEventArgs e)
        {
            if (codeEditor != null)
            {
                codeEditor.ShowLineNumbers = lineNumbersCheckBox.IsChecked ?? false;
            }
        }

        private void ApplyTheme()
        {
            if (OperatingSystem.IsWindowsVersionAtLeast(7))
            {
                if (isDarkTheme)
                {
                    // Editor styling
                    codeEditor.Background = darkBackground;
                    codeEditor.Foreground = darkForeground;
                    codeEditorBorder.Background = darkBackground;
                    codeEditorBorder.BorderBrush = darkBorder;
                    
                    // Keep header light
                    editorHeader.Background = headerBackground;
                    editorHeader.BorderBrush = headerBorder;
                    
                    // Update line number margins color for dark theme
                    if (codeEditor.TextArea?.TextView != null)
                    {
                        codeEditor.TextArea.TextView.LinkTextForegroundBrush = new SolidColorBrush(Colors.LightBlue);
                    }
                    codeEditor.LineNumbersForeground = darkLineNumbers;

                    // Update the selection colors
                    codeEditor.TextArea.SelectionBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#264F78"));
                    codeEditor.TextArea.SelectionForeground = darkForeground;

                    // Keep checkbox colors dark for contrast
                    wordWrapCheckBox.Foreground = lightForeground;
                    lineNumbersCheckBox.Foreground = lightForeground;
                }
                else
                {
                    // Editor styling
                    codeEditor.Background = lightBackground;
                    codeEditor.Foreground = lightForeground;
                    codeEditorBorder.Background = lightBackground;
                    codeEditorBorder.BorderBrush = lightBorder;
                    
                    // Header styling (same as dark theme)
                    editorHeader.Background = headerBackground;
                    editorHeader.BorderBrush = headerBorder;
                    
                    // Reset line number margins color for light theme
                    if (codeEditor.TextArea?.TextView != null)
                    {
                        codeEditor.TextArea.TextView.LinkTextForegroundBrush = new SolidColorBrush(Colors.Blue);
                    }
                    codeEditor.LineNumbersForeground = lightLineNumbers;

                    // Update the selection colors
                    codeEditor.TextArea.SelectionBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#ADD6FF"));
                    codeEditor.TextArea.SelectionForeground = lightForeground;

                    // Update checkbox colors
                    wordWrapCheckBox.Foreground = lightForeground;
                    lineNumbersCheckBox.Foreground = lightForeground;
                }
            }
        }

        private void DarkThemeToggle_Click(object sender, RoutedEventArgs e)
        {
            if (codeEditor != null)
            {
                isDarkTheme = darkThemeToggle.IsChecked ?? false;
                ApplyTheme();
            }
        }

        private async void CompileAndTestButton_Click(object sender, RoutedEventArgs e)
        {
            if (currentQuestion == null)
            {
                MessageBox.Show("No question loaded!", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

#if NET6_0_OR_GREATER
            if (!OperatingSystem.IsWindowsVersionAtLeast(7))
            {
                MessageBox.Show("This feature is only supported on Windows 7.0 and later.", "Platform Not Supported", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
#endif

            string userCode = GetCurrentCode();
            if (string.IsNullOrWhiteSpace(userCode))
            {
                MessageBox.Show("Please write some code before testing!", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // Disable the button to prevent multiple submissions
            compileAndTestButton.IsEnabled = false;
            compileAndTestButton.Content = "Compiling... (No timeout)";

            try
            {
                // Get current language
                string language = GetCurrentLanguage();
                
                // Debug information
                Console.WriteLine($"CompileAndTestButton_Click: Question Title: {currentQuestion.Title}");
                Console.WriteLine($"CompileAndTestButton_Click: Backend ID: '{currentQuestion.BackendId}'");
                Console.WriteLine($"CompileAndTestButton_Click: Language: {language}");
                Console.WriteLine($"CompileAndTestButton_Click: Code length: {userCode.Length} characters");
                
                // Check if we have a backend question ID
                if (string.IsNullOrEmpty(currentQuestion.BackendId))
                {
                    var errorMessage = $"This question is not connected to the backend. Cannot compile and test.\n\n";
                    errorMessage += $"Question: {currentQuestion.Title}\n";
                    errorMessage += $"Backend ID: '{currentQuestion.BackendId}'\n\n";
                    errorMessage += "Please ensure:\n";
                    errorMessage += "1. The backend server is running\n";
                    errorMessage += "2. You have passed the technical section\n";
                    errorMessage += "3. You are properly authenticated\n";
                    errorMessage += "4. Coding questions are available in the backend database";
                    
                    MessageBox.Show(errorMessage, "Backend Connection Required", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                Console.WriteLine($"Compiling and testing code for question {currentQuestion.BackendId} in {language}");
                Console.WriteLine($"User code length: {userCode.Length} characters");
                Console.WriteLine($"Language: {language}");
                
                // First, save the code to MongoDB (same pattern as aptitude/technical sections)
                Console.WriteLine($"💾 Saving code to MongoDB before compilation...");
                var saveSuccess = await _codingService.SaveCodeAsync(currentQuestion.BackendId, userCode, language);
                if (saveSuccess)
                {
                    Console.WriteLine($"✅ Code saved to MongoDB successfully");
                }
                else
                {
                    Console.WriteLine($"⚠️ Failed to save code to MongoDB, but continuing with compilation");
                }
                
                // Submit code to backend for compilation and testing
                var result = await _codingService.CompileAndRunCodeAsync(currentQuestion.BackendId, userCode, language);
                
                // Show results in the results area
                ShowCompilationResults(result);
                
                // If there's an error, also show it in a message box for immediate attention
                if (!string.IsNullOrEmpty(result.ErrorMessage))
                {
                    var errorMessage = $"Compilation Error:\n\n{result.ErrorMessage}\n\n";
                    errorMessage += $"Question ID: {currentQuestion?.BackendId ?? "null"}\n";
                    errorMessage += $"Language: {GetCurrentLanguage()}\n";
                    errorMessage += $"Code length: {GetCurrentCode()?.Length ?? 0} characters";
                    
                    MessageBox.Show(errorMessage, "Compilation Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (HttpRequestException httpEx)
            {
                Console.WriteLine($"HTTP Error during compilation: {httpEx.Message}");
                var errorMessage = $"HTTP Error: {httpEx.Message}\n\n";
                errorMessage += $"Question ID: {currentQuestion?.BackendId ?? "null"}\n";
                errorMessage += $"Language: {GetCurrentLanguage()}\n";
                errorMessage += $"Code length: {GetCurrentCode()?.Length ?? 0} characters\n\n";
                errorMessage += "This might be a network issue or the backend server might not be running.";
                MessageBox.Show(errorMessage, "HTTP Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (TaskCanceledException timeoutEx)
            {
                Console.WriteLine($"Request canceled during compilation: {timeoutEx.Message}");
                var errorMessage = $"Request was canceled: {timeoutEx.Message}\n\n";
                errorMessage += $"Question ID: {currentQuestion?.BackendId ?? "null"}\n";
                errorMessage += $"Language: {GetCurrentLanguage()}\n";
                errorMessage += $"Code length: {GetCurrentCode()?.Length ?? 0} characters\n\n";
                errorMessage += "The request was canceled. This might be due to Judge0 API issues or network problems.";
                MessageBox.Show(errorMessage, "Request Canceled", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error during compilation: {ex.Message}");
                Console.WriteLine($"Exception type: {ex.GetType().Name}");
                Console.WriteLine($"Stack trace: {ex.StackTrace}");
                
                var errorMessage = $"Compilation failed: {ex.Message}\n\n";
                errorMessage += $"Exception type: {ex.GetType().Name}\n";
                errorMessage += $"Question ID: {currentQuestion?.BackendId ?? "null"}\n";
                errorMessage += $"Language: {GetCurrentLanguage()}\n";
                errorMessage += $"Code length: {GetCurrentCode()?.Length ?? 0} characters\n\n";
                
                if (ex.InnerException != null)
                {
                    errorMessage += $"Inner exception: {ex.InnerException.Message}\n\n";
                }
                
                errorMessage += "Please check the console for more details.";
                MessageBox.Show(errorMessage, "Compilation Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                // Re-enable the button
                compileAndTestButton.IsEnabled = true;
                compileAndTestButton.Content = "Compile & Run";
            }
        }

        private void ShowCompilationResults(SubmitResponse result)
        {
            // Build the results text
            var resultsText = new System.Text.StringBuilder();
            
            // Check if there's an error
            bool hasError = !string.IsNullOrEmpty(result.ErrorMessage) || 
                           (result.Status?.ToLower().Contains("error") == true) ||
                           (result.Status?.ToLower().Contains("failed") == true) ||
                           (result.Status?.ToLower().Contains("exception") == true);
            
            // Add status with color coding
            if (hasError)
            {
                resultsText.AppendLine("❌ COMPILATION ERROR");
                resultsText.AppendLine(new string('=', 50));
                resultsText.AppendLine();
                
                // Add specific error type detection
                if (!string.IsNullOrEmpty(result.ErrorMessage))
                {
                    if (result.ErrorMessage.ToLower().Contains("syntax error"))
                    {
                        resultsText.AppendLine("🔍 ERROR TYPE: Syntax Error");
                        resultsText.AppendLine("💡 TIP: Check for missing brackets, semicolons, or typos");
                        resultsText.AppendLine();
                    }
                    else if (result.ErrorMessage.ToLower().Contains("compilation error"))
                    {
                        resultsText.AppendLine("🔍 ERROR TYPE: Compilation Error");
                        resultsText.AppendLine("💡 TIP: Check for syntax errors, missing imports, or language-specific issues");
                        resultsText.AppendLine();
                    }
                    else if (result.ErrorMessage.ToLower().Contains("runtime error"))
                    {
                        resultsText.AppendLine("🔍 ERROR TYPE: Runtime Error");
                        resultsText.AppendLine("💡 TIP: Check for division by zero, null references, or array bounds");
                        resultsText.AppendLine();
                    }
                    else if (result.ErrorMessage.ToLower().Contains("timeout"))
                    {
                        resultsText.AppendLine("🔍 ERROR TYPE: Timeout Error");
                        resultsText.AppendLine("💡 TIP: Your code may have an infinite loop or is too slow");
                        resultsText.AppendLine();
                    }
                    else if (result.ErrorMessage.ToLower().Contains("memory"))
                    {
                        resultsText.AppendLine("🔍 ERROR TYPE: Memory Error");
                        resultsText.AppendLine("💡 TIP: Your code may be using too much memory");
                        resultsText.AppendLine();
                    }
                    else if (result.ErrorMessage.ToLower().Contains("api error"))
                    {
                        resultsText.AppendLine("🔍 ERROR TYPE: External API Error");
                        resultsText.AppendLine("💡 TIP: This is a system error. Please try again or contact support");
                        resultsText.AppendLine();
                    }
                    else if (result.ErrorMessage.ToLower().Contains("network error"))
                    {
                        resultsText.AppendLine("🔍 ERROR TYPE: Network Error");
                        resultsText.AppendLine("💡 TIP: Check your internet connection and try again");
                        resultsText.AppendLine();
                    }
                    else if (result.ErrorMessage.ToLower().Contains("unsupported language"))
                    {
                        resultsText.AppendLine("🔍 ERROR TYPE: Language Not Supported");
                        resultsText.AppendLine("💡 TIP: Please select a supported programming language");
                        resultsText.AppendLine();
                    }
                }
            }
            else
            {
                resultsText.AppendLine("✅ COMPILATION SUCCESS");
                resultsText.AppendLine(new string('=', 50));
                resultsText.AppendLine();
            }
            
            resultsText.AppendLine($"Status: {result.Status}");
            resultsText.AppendLine();
            
            // Add error message if any - make it prominent
            if (!string.IsNullOrEmpty(result.ErrorMessage))
            {
                resultsText.AppendLine("🚨 ERROR DETAILS:");
                resultsText.AppendLine(new string('-', 30));
                resultsText.AppendLine(result.ErrorMessage);
                resultsText.AppendLine(new string('-', 30));
                resultsText.AppendLine();
            }
            
            // Add debug information if any
            if (result.DebugInfo != null && result.DebugInfo.Any())
            {
                resultsText.AppendLine("🔍 DEBUG INFORMATION:");
                resultsText.AppendLine(new string('-', 30));
                foreach (var debugInfo in result.DebugInfo)
                {
                    resultsText.AppendLine($"  {debugInfo}");
                }
                resultsText.AppendLine(new string('-', 30));
                resultsText.AppendLine();
            }
            
            // Add test results summary
            if (result.TotalTestCases > 0)
            {
                resultsText.AppendLine("📊 TEST RESULTS SUMMARY:");
                resultsText.AppendLine(new string('-', 30));
                resultsText.AppendLine($"Total Test Cases: {result.TotalTestCases}");
                resultsText.AppendLine($"Passed: {result.PassedTestCases}");
                resultsText.AppendLine($"Failed: {result.FailedTestCases}");
                resultsText.AppendLine($"Success Rate: {(result.TotalTestCases > 0 ? (result.PassedTestCases * 100.0 / result.TotalTestCases).ToString("F1") : "0")}%");
                resultsText.AppendLine(new string('-', 30));
                resultsText.AppendLine();
            }
            
            // Add sample test cases information
            if (result.SampleTestCases != null && result.SampleTestCases.Any())
            {
                resultsText.AppendLine("🧪 SAMPLE TEST CASES:");
                resultsText.AppendLine(new string('-', 30));
                
                for (int i = 0; i < result.SampleTestCases.Count; i++)
                {
                    var testCase = result.SampleTestCases[i];
                    resultsText.AppendLine($"Test Case {i + 1}:");
                    resultsText.AppendLine($"  Input: {testCase.Input}");
                    resultsText.AppendLine($"  Expected Output: {testCase.ExpectedOutput}");
                    
                    // Show actual output if available
                    if (!string.IsNullOrEmpty(testCase.Output))
                    {
                        resultsText.AppendLine($"  Your Output: {testCase.Output}");
                    }
                    else if (!string.IsNullOrEmpty(testCase.Stdout))
                    {
                        resultsText.AppendLine($"  Your Output: {testCase.Stdout}");
                    }
                    
                    // Show test case status
                    if (!string.IsNullOrEmpty(testCase.Status))
                    {
                        var statusIcon = testCase.Status.ToLower() == "passed" ? "✅" : "❌";
                        resultsText.AppendLine($"  Status: {statusIcon} {testCase.Status}");
                    }
                    
                    // Check if this test case has error information
                    if (!string.IsNullOrEmpty(testCase.Stderr))
                    {
                        resultsText.AppendLine($"  ❌ Error: {testCase.Stderr}");
                    }
                    else if (!string.IsNullOrEmpty(testCase.StatusDescription) && 
                             testCase.StatusDescription.ToLower().Contains("error"))
                    {
                        resultsText.AppendLine($"  ❌ Status: {testCase.StatusDescription}");
                    }
                    
                    resultsText.AppendLine();
                }
                resultsText.AppendLine(new string('-', 30));
                resultsText.AppendLine();
            }
            
            // Add hidden test cases information if available
            if (result.HiddenTestCasesPassed != null && result.HiddenTestCasesPassed.Any())
            {
                resultsText.AppendLine("🔒 HIDDEN TEST CASES PASSED:");
                resultsText.AppendLine(new string('-', 30));
                foreach (var hiddenCase in result.HiddenTestCasesPassed)
                {
                    resultsText.AppendLine($"  ✅ {hiddenCase}");
                }
                resultsText.AppendLine(new string('-', 30));
                resultsText.AppendLine();
            }
            
            // Display the results in the results area
            resultsTextBlock.Text = resultsText.ToString();
            resultsBorder.Visibility = Visibility.Visible;
            
            // Update header and styling based on error status
            if (hasError)
            {
                resultsHeaderText.Text = "❌ Compilation Error";
                resultsHeaderText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#D32F2F"));
                resultsBorder.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#D32F2F"));
                
                // Make the results area more prominent for errors
                resultsBorder.BorderThickness = new Thickness(3);
                
                // Add a subtle background color for errors
                resultsBorder.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FFF5F5"));
            }
            else
            {
                resultsHeaderText.Text = "✅ Compilation Results";
                resultsHeaderText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1976D2"));
                resultsBorder.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#E0E0E0"));
                
                // Reset styling for success
                resultsBorder.BorderThickness = new Thickness(2);
                resultsBorder.Background = new SolidColorBrush(Colors.White);
            }
            
            // Log the results for debugging
            Console.WriteLine($"ShowCompilationResults: Status={result.Status}, HasError={hasError}");
            if (!string.IsNullOrEmpty(result.ErrorMessage))
            {
                Console.WriteLine($"ShowCompilationResults: Error Message={result.ErrorMessage}");
            }
            
            // If there's an error, ensure the results area is visible and bring it into focus
            if (hasError)
            {
                // Ensure the results area is visible
                resultsBorder.Visibility = Visibility.Visible;
                
                // Try to bring the results area into view
                try
                {
                    resultsBorder.BringIntoView();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Could not bring results into view: {ex.Message}");
                }
            }
        }

        private void ClearResultsButton_Click(object sender, RoutedEventArgs e)
        {
            resultsTextBlock.Text = "";
            resultsBorder.Visibility = Visibility.Collapsed;
        }

        private void UpdateSubmitButtonText()
        {
            if (submitCodeButton != null)
            {
                if (IsLastQuestion)
                {
                    submitCodeButton.Content = "Submit Final";
                    submitCodeButton.ToolTip = "Submit and verify all coding answers (final question)";
                }
                else
                {
                    submitCodeButton.Content = "Submit";
                    submitCodeButton.ToolTip = "Save current code and continue to next question";
                }
            }
        }

        private void UpdateQuestionDetailsText()
        {
            if (questionDetailsTextBlock != null)
            {
                if (CurrentQuestionIndex >= 0 && TotalQuestions > 0)
                {
                    questionDetailsTextBlock.Text = $"Question Details: Question {CurrentQuestionIndex + 1} of {TotalQuestions}";
                }
                else
                {
                    questionDetailsTextBlock.Text = "Question Details";
                }
            }
        }

        private List<CodingExample> GetTestCases()
        {
            var testCases = new List<CodingExample>();
            
            // First, try to get test cases from the current question's backend data
            if (currentQuestion?.Examples != null && currentQuestion.Examples.Any())
            {
                Console.WriteLine($"DEBUG: GetTestCases - Found {currentQuestion.Examples.Count} examples in current question");
                foreach (var example in currentQuestion.Examples)
                {
                    testCases.Add(new CodingExample 
                    { 
                        Input = example.Input ?? "No input provided", 
                        Output = example.Output ?? "No output provided" 
                    });
                }
            }
            
            // If no examples found in current question, try to get from backend service
            if (!testCases.Any() && currentQuestion != null && !string.IsNullOrEmpty(currentQuestion.BackendId))
            {
                try
                {
                    Console.WriteLine($"DEBUG: GetTestCases - Attempting to fetch test cases from backend for question {currentQuestion.BackendId}");
                    
                    // Get test cases from backend service
                    var backendQuestions = _codingService?.GetCodingQuestionsAsync().Result;
                    if (backendQuestions != null)
                    {
                        var backendQuestion = backendQuestions.FirstOrDefault(q => q.Id == currentQuestion.BackendId);
                        if (backendQuestion?.TestCases != null && backendQuestion.TestCases.Any())
                        {
                            Console.WriteLine($"DEBUG: GetTestCases - Found {backendQuestion.TestCases.Count} test cases from backend");
                            
                            // Filter to show only sample test cases (is_sample = true)
                            var sampleTestCases = backendQuestion.TestCases.Where(tc => tc.IsSample).ToList();
                            
                            if (sampleTestCases.Any())
            {
                                foreach (var testCase in sampleTestCases)
                                {
                                    testCases.Add(new CodingExample 
                                    { 
                                        Input = testCase.Input ?? "No input provided", 
                                        Output = testCase.ExpectedOutput ?? "No output provided" 
                                    });
                                }
                            }
                            else
                            {
                                // If no sample test cases, show all test cases
                                foreach (var testCase in backendQuestion.TestCases)
                                {
                                    testCases.Add(new CodingExample 
                                    { 
                                        Input = testCase.Input ?? "No input provided", 
                                        Output = testCase.ExpectedOutput ?? "No output provided" 
                                    });
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"DEBUG: GetTestCases - Error fetching from backend: {ex.Message}");
                }
            }
            
            // If still no test cases, fall back to hardcoded ones based on problem description
            if (!testCases.Any())
            {
                Console.WriteLine($"DEBUG: GetTestCases - No test cases found, using fallback for: {currentQuestion?.ProblemDescription}");
                
                if (currentQuestion?.ProblemDescription?.Contains("Reverse a String") == true)
            {
                return new List<CodingExample>
                {
                    new CodingExample { Input = "s = \"hello123\"", Output = "\"321olleh\"" },
                    new CodingExample { Input = "s = \"OpenAI!\"", Output = "\"!IAnepO\"" },
                        new CodingExample { Input = "s = \"\"", Output = "\"\"" },
                        new CodingExample { Input = "s = \"a\"", Output = "\"a\"" },
                        new CodingExample { Input = "s = \"12345\"", Output = "\"54321\"" }
                    };
                }
                else if (currentQuestion?.ProblemDescription?.Contains("Pyramid Sum") == true)
            {
                return new List<CodingExample>
                {
                    new CodingExample { Input = "n = 3", Output = "17" },
                    new CodingExample { Input = "n = 4", Output = "36" },
                        new CodingExample { Input = "n = 1", Output = "1" },
                        new CodingExample { Input = "n = 2", Output = "6" },
                        new CodingExample { Input = "n = 5", Output = "65" }
                    };
                }
            }
            
            // If no test cases found at all, return a message
            if (!testCases.Any())
            {
                Console.WriteLine($"DEBUG: GetTestCases - No test cases available for question: {currentQuestion?.Title}");
                testCases.Add(new CodingExample { Input = "No test cases available", Output = "No test cases available" });
            }
            
            Console.WriteLine($"DEBUG: GetTestCases - Returning {testCases.Count} test cases");
            return testCases;
        }

        private async void SubmitCodeButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (currentQuestion == null || string.IsNullOrEmpty(currentQuestion.BackendId))
                {
                    MessageBox.Show(
                        "Cannot submit: No valid question loaded.",
                        "Error",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                    return;
                }

                string userCode = GetCurrentCode();
                if (string.IsNullOrWhiteSpace(userCode))
                {
                    MessageBox.Show("Please write some code before submitting!", "Error", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                string language = GetCurrentLanguage();
                
                // Disable submit button to prevent multiple submissions
                submitCodeButton.IsEnabled = false;
                
                try
                {
                    if (IsLastQuestion)
                    {
                        // For the last question, call verify-answers route
                        submitCodeButton.Content = "Verifying Final Answers...";
                        
                        Console.WriteLine($"SubmitCodeButton_Click: Last question detected, calling verify-answers route");
                        
                        // Show confirmation dialog for final verification
                        var confirmResult = MessageBox.Show(
                            "This is the last coding question. Are you sure you want to verify all your coding answers? This will evaluate all your coding submissions and calculate your final status.",
                            "Confirm Final Verification",
                            MessageBoxButton.OKCancel,
                            MessageBoxImage.Question);

                        if (confirmResult == MessageBoxResult.OK)
                        {
                            // Call verify_answers route
                            var response = await _codingService.VerifyAnswersAsync();
                            
                            // Show results
                            var resultMessage = $"Final Verification Results:\n\n" +
                                              $"Coding Status: {response.Round1.CodingStatus}\n" +
                                              $"Aptitude Status: {response.Round1.AptitudeStatus}\n" +
                                              $"Technical Status: {response.Round1.TechnicalStatus}\n" +
                                              $"Round 1 Progress: {response.Round1.Round1Progress}";
                            
                            MessageBox.Show(
                                resultMessage,
                                "Final Verification Complete",
                                MessageBoxButton.OK,
                                MessageBoxImage.Information);
                        }
                    }
                    else
                    {
                        // For regular questions, call auto-save route
                        submitCodeButton.Content = "Saving...";
                        
                        Console.WriteLine($"SubmitCodeButton_Click: Regular question detected, calling auto-save route");
                        Console.WriteLine($"SubmitCodeButton_Click: Question {CurrentQuestionIndex + 1} of {TotalQuestions}");
                        
                        // Call auto-save route
                        var autoSaveResponse = await _codingService.AutoSaveCodeAsync(currentQuestion.BackendId, userCode, language);
                        
                        if (autoSaveResponse?.Status == "draft_saved")
                        {
                            MessageBox.Show(
                                $"Code saved successfully for Question {CurrentQuestionIndex + 1}!\n\nYou can continue to the next question or make further changes.",
                                "Code Saved",
                                MessageBoxButton.OK,
                                MessageBoxImage.Information);
                        }
                        else
                        {
                            MessageBox.Show(
                                $"Code saved for Question {CurrentQuestionIndex + 1}, but there was an issue with the response.\n\nResponse: {autoSaveResponse?.Message ?? "Unknown"}",
                                "Code Saved with Warning",
                                MessageBoxButton.OK,
                                MessageBoxImage.Warning);
                        }
                    }
                }
                catch (Exception submitEx)
                {
                    Console.WriteLine($"Error in submit operation: {submitEx.Message}");
                    string operation = IsLastQuestion ? "verifying final answers" : "saving code";
                    MessageBox.Show(
                        $"Error {operation}: {submitEx.Message}",
                        "Submit Error",
                        MessageBoxButton.OK,
                        MessageBoxImage.Error);
                }
                finally
                {
                    // Re-enable submit button
                    submitCodeButton.IsEnabled = true;
                    submitCodeButton.Content = IsLastQuestion ? "Submit Final" : "Submit";
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error in SubmitCodeButton_Click: {ex.Message}");
                MessageBox.Show(
                    "An error occurred while submitting. Please try again.",
                    "Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                
                // Re-enable submit button
                submitCodeButton.IsEnabled = true;
                submitCodeButton.Content = IsLastQuestion ? "Submit Final" : "Submit";
            }
        }
    }
} 