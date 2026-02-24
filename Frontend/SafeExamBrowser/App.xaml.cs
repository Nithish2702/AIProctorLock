using System;
using System.Collections.Generic;
using System.Configuration;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace SafeExamBrowser
{
    /// <summary>
    /// Interaction logic for App.xaml
    /// </summary>
    public partial class App : Application
    {
        private bool isShuttingDown = false;

        protected override void OnStartup(StartupEventArgs e)
        {
            try
            {
                base.OnStartup(e);
                
                // Show WelcomePage first instead of MainWindow
                if (Application.Current.MainWindow == null && !isShuttingDown)
                {
                    var welcomePage = new WelcomePage();
                    welcomePage.Show();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error starting application: {ex.Message}\n\nStack Trace:\n{ex.StackTrace}", 
                    "Startup Error", 
                    MessageBoxButton.OK, 
                    MessageBoxImage.Error);
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            isShuttingDown = true;
            ExamPage.StopAnyCamera();
            InstructionPage.StopAnyCamera();
            base.OnExit(e);
        }
    }
}
