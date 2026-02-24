using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SafeExamBrowser.Dialogs
{
    public partial class CustomDialog : Window
    {
        public string Message { get; set; }
        public CustomDialogResult Result { get; private set; }

        // New dependency property for StatusMessage
        public static readonly DependencyProperty StatusMessageProperty = 
            DependencyProperty.Register("StatusMessage", typeof(string), typeof(CustomDialog), new PropertyMetadata(null));

        public string StatusMessage
        {
            get { return (string)GetValue(StatusMessageProperty); }
            set { SetValue(StatusMessageProperty, value); }
        }

        public CustomDialog()
        {
            InitializeComponent();
            this.Owner = Application.Current.MainWindow;
            this.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        public CustomDialog(string title, string message, CustomDialogButtons buttons, CustomDialogIcon icon, string statusMessage = null)
        {
            InitializeComponent();
            
            this.Title = title;
            Message = message;
            StatusMessage = statusMessage;
            DataContext = this;
            this.Owner = Application.Current.MainWindow;
            this.WindowStartupLocation = WindowStartupLocation.CenterOwner;

            SetIcon(icon);
            SetBorderStyle(icon);
            AddButtons(buttons);

            // Show or hide status text block
            StatusTextBlock.Visibility = string.IsNullOrEmpty(StatusMessage) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void SetIcon(CustomDialogIcon icon)
        {
            // You would typically use different icons based on the type of message.
            // For simplicity, I'll just set the text for now.
            switch (icon)
            {
                case CustomDialogIcon.Information:
                    IconTextBlock.Text = "â„¹ï¸"; // Information icon
                    break;
                case CustomDialogIcon.Warning:
                    IconTextBlock.Text = "âš ï¸"; // Warning icon
                    break;
                case CustomDialogIcon.Error:
                    IconTextBlock.Text = "âŒ"; // Error icon
                    break;
                case CustomDialogIcon.Question:
                    IconTextBlock.Text = "â“"; // Question icon
                    break;
                default:
                    IconTextBlock.Text = ""; // No icon
                    break;
            }
        }

        private void SetBorderStyle(CustomDialogIcon icon)
        {
            Style borderStyle = (Style)this.FindResource("CardStyle");
            if (icon == CustomDialogIcon.Warning || icon == CustomDialogIcon.Error)
            {
                borderStyle = (Style)this.FindResource("WarningCardStyle");
            }
            MainBorder.Style = borderStyle;
        }

        private void AddButtons(CustomDialogButtons buttons)
        {
            ButtonsPanel.Children.Clear();

            if (buttons == CustomDialogButtons.OK || buttons == CustomDialogButtons.OKCancel)
        {
                AddButton("OK", CustomDialogResult.OK, isPrimary: true);
            }
            if (buttons == CustomDialogButtons.YesNo || buttons == CustomDialogButtons.YesNoCancel)
            {
                AddButton("Yes", CustomDialogResult.Yes, isPrimary: true);
                AddButton("No", CustomDialogResult.No, isPrimary: false);
            }
            if (buttons == CustomDialogButtons.OKCancel || buttons == CustomDialogButtons.YesNoCancel)
            {
                AddButton("Cancel", CustomDialogResult.Cancel, isPrimary: false);
            }
        }

        private void AddButton(string content, CustomDialogResult result, bool isPrimary)
        {
            var button = new Button
            {
                Content = content,
                Tag = result,
                Style = (Style)this.FindResource(isPrimary ? "PrimaryDialogButton" : "DangerDialogButton")
            };
            button.Click += Button_Click;
            ButtonsPanel.Children.Add(button);
        }

        private void Button_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.Tag is CustomDialogResult)
            {
                Result = (CustomDialogResult)button.Tag;
                DialogResult = true; // This will close the window
            }
        }

        // Static method to show dialog with optional status message
        public static CustomDialogResult Show(string message, string title = "", CustomDialogButtons buttons = CustomDialogButtons.OK, CustomDialogIcon icon = CustomDialogIcon.None, string statusMessage = null)
        {
            var dialog = new CustomDialog(title, message, buttons, icon, statusMessage);
            dialog.ShowDialog();
            return dialog.Result;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            // Ensure the dialog is always on top of its owner
            if (Owner != null)
            {
                this.Topmost = true;
            }
        }
    }

    public enum CustomDialogResult
    {
        None,
        OK,
        Cancel,
        Yes,
        No
    }

    public enum CustomDialogButtons
    {
        OK,
        OKCancel,
        YesNo,
        YesNoCancel
    }

    public enum CustomDialogIcon
    {
        None,
        Information,
        Warning,
        Error,
        Question
    }
} 
