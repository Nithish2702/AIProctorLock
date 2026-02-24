using System.Windows;

namespace SafeExamBrowser.Dialogs
{
    public static class CustomDialogHelper
    {
        public static CustomDialogResult ShowMessage(string message, string title = "Information")
        {
            var dialog = new CustomDialog(title, message, CustomDialogButtons.OK, CustomDialogIcon.Information);
            dialog.ShowDialog();
            return dialog.Result;
        }

        public static CustomDialogResult ShowWarning(string message, string title = "Warning")
        {
            var dialog = new CustomDialog(title, message, CustomDialogButtons.OK, CustomDialogIcon.Warning);
            dialog.ShowDialog();
            return dialog.Result;
        }

        public static CustomDialogResult ShowError(string message, string title = "Error")
        {
            var dialog = new CustomDialog(title, message, CustomDialogButtons.OK, CustomDialogIcon.Error);
            dialog.ShowDialog();
            return dialog.Result;
        }

        public static CustomDialogResult ShowQuestion(string message, string title = "Question")
        {
            var dialog = new CustomDialog(title, message, CustomDialogButtons.YesNo, CustomDialogIcon.Question);
            dialog.ShowDialog();
            return dialog.Result;
        }

        public static CustomDialogResult ShowConfirmation(string message, string title = "Confirm")
        {
            var dialog = new CustomDialog(title, message, CustomDialogButtons.YesNo, CustomDialogIcon.Question);
            dialog.ShowDialog();
            return dialog.Result;
        }
    }
} 
