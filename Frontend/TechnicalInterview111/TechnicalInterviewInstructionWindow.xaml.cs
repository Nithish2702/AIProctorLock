using System.Windows;

namespace TechnicalInterview111
{
    public partial class TechnicalInterviewInstructionWindow : Window
    {
        public TechnicalInterviewInstructionWindow()
        {
            InitializeComponent();
        }

        private void ProceedButton_Click(object sender, RoutedEventArgs e)
        {
            // Close this window and proceed to voice check
            this.DialogResult = true;
            this.Close();
        }
    }
}
