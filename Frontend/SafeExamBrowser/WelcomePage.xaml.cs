using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using System.Threading.Tasks;
using System.Windows.Shapes;
using System.Windows.Controls;
using System.Collections.Generic;
using System.Linq;


namespace SafeExamBrowser
{
    public partial class WelcomePage : Window
    {
        private const int NeuralNodeCount = 80; // Increased from 30 to 80 for more coverage
private const int MaxConnectionsPerNode = 4; // Increased from 3 to 4 for denser connections
private List<Ellipse> neuralNodes = new();
private List<Line> neuralLines = new();
private List<Point> neuralNodePositions = new();
private List<(int, int)> neuralEdges = new();

       
        private const int WELCOME_DURATION_SECONDS = 12; // Total time to show welcome page

        // Animation and progress tracking
        private double progress = 0;
        private int currentStep = 0;
        private DispatcherTimer progressTimer;
        private DispatcherTimer stepTimer;
        private Random rand = new Random();

        // Step configuration
        private readonly StepInfo[] steps = new StepInfo[]
        {
            new StepInfo("Establishing encrypted data channel...", "M19,3H5C3.89,3 3,3.89 3,5V19A2,2 0 0,0 5,21H19A2,2 0 0,0 21,19V5C21,3.89 20.1,3 19,3M19,19H5V5H19V19M17,17H7V7H17V17M15,15H9V9H15V15M13,13H11V11H13V13Z"),
            new StepInfo("Initializing quantum security protocols...", "M12,1L3,5V11C3,16.55 6.84,21.74 12,23C17.16,21.74 21,16.55 21,11V5L12,1Z"),
            new StepInfo("Calibrating AI monitoring systems...", "M12,9A3,3 0 0,0 9,12A3,3 0 0,0 12,15A3,3 0 0,0 15,12A3,3 0 0,0 12,9M12,17A5,5 0 0,1 7,12A5,5 0 0,1 12,7A5,5 0 0,1 17,12A5,5 0 0,1 12,17M12,4.5C7,4.5 2.73,7.61 1,12C2.73,16.39 7,19.5 12,19.5C17,19.5 21.27,16.39 23,12C21.27,7.61 17,4.5 12,4.5Z"),
            new StepInfo("Verifying system integrity...", "M11,16.5L18,9.5L16.5,8L11,13.5L7.5,10L6,11.5L11,16.5Z"),
            new StepInfo("Establishing secure connection...", "M19,3H5C3.89,3 3,3.89 3,5V19A2,2 0 0,0 5,21H19A2,2 0 0,0 21,19V5C21,3.89 20.1,3 19,3M19,19H5V5H19V19M17,17H7V7H17V17M15,15H9V9H15V15M13,13H11V11H13V13Z"),
            new StepInfo("System ready - Welcome to secure mode", "M11,16.5L18,9.5L16.5,8L11,13.5L7.5,10L6,11.5L11,16.5Z")
        };

        public WelcomePage()
        {
            InitializeComponent();
            InitializeAnimations();
           
            Loaded += (s, e) => GenerateAndAnimateNeuralNetwork();


        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            StartNavigationTimer();
        }

        private void InitializeAnimations()
        {
            try
            {
                // Start all animations
                StartEnergyWaveAnimations();
                StartShimmerAnimation();
                StartProgressAnimation();
                StartStepAnimation();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error initializing animations: {ex.Message}",
                    "Animation Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        private void StartEnergyWaveAnimations()
        {
            // Wave 1 - Blue
            StartWaveAnimation(EnergyWave1, 8, 0);
            
            // Wave 2 - Cyan
            StartWaveAnimation(EnergyWave2, 12, 2);
            
            // Wave 3 - Purple
            StartWaveAnimation(EnergyWave3, 10, 4);
            
            // Wave 4 - Light Blue
            
        }

        private void StartWaveAnimation(Ellipse wave, double duration, double delay)
        {
            var waveStoryboard = new Storyboard
            {
                RepeatBehavior = RepeatBehavior.Forever
            };

            // Scale animation
            var scaleAnimation = new DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromSeconds(duration),
                BeginTime = TimeSpan.FromSeconds(delay)
            };

            scaleAnimation.KeyFrames.Add(new LinearDoubleKeyFrame(0.5, KeyTime.FromPercent(0)));
            scaleAnimation.KeyFrames.Add(new EasingDoubleKeyFrame(2, KeyTime.FromPercent(1)) 
            { 
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } 
            });

            // Rotation animation
            var rotateAnimation = new DoubleAnimation
            {
                From = 0,
                To = 360,
                Duration = TimeSpan.FromSeconds(duration),
                BeginTime = TimeSpan.FromSeconds(delay)
            };

            // Opacity animation
            var opacityAnimation = new DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromSeconds(duration),
                BeginTime = TimeSpan.FromSeconds(delay)
            };

            opacityAnimation.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(0)));
            opacityAnimation.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromPercent(0.5)));
            opacityAnimation.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromPercent(1)));

            // Set up transforms
            var transformGroup = new TransformGroup();
            transformGroup.Children.Add(new ScaleTransform());
            transformGroup.Children.Add(new RotateTransform());
            wave.RenderTransform = transformGroup;

            // Set animation targets
            Storyboard.SetTarget(scaleAnimation, wave);
            Storyboard.SetTargetProperty(scaleAnimation, new PropertyPath("RenderTransform.Children[0].ScaleX"));
            
            var scaleYAnimation = scaleAnimation.Clone();
            Storyboard.SetTarget(scaleYAnimation, wave);
            Storyboard.SetTargetProperty(scaleYAnimation, new PropertyPath("RenderTransform.Children[0].ScaleY"));

            Storyboard.SetTarget(rotateAnimation, wave);
            Storyboard.SetTargetProperty(rotateAnimation, new PropertyPath("RenderTransform.Children[1].Angle"));

            Storyboard.SetTarget(opacityAnimation, wave);
            Storyboard.SetTargetProperty(opacityAnimation, new PropertyPath("Opacity"));

            waveStoryboard.Children.Add(scaleAnimation);
            waveStoryboard.Children.Add(scaleYAnimation);
            waveStoryboard.Children.Add(rotateAnimation);
            waveStoryboard.Children.Add(opacityAnimation);

            waveStoryboard.Begin();
        }
            private async void GenerateAndAnimateNeuralNetwork()
{
    // 1. Generate structured grid-based node positions for consistent pattern
    neuralNodePositions.Clear();
    double width = NeuralNetworkCanvas.ActualWidth > 10 ? NeuralNetworkCanvas.ActualWidth : 1200;
    double height = NeuralNetworkCanvas.ActualHeight > 10 ? NeuralNetworkCanvas.ActualHeight : 700;

                // Create a denser grid pattern to cover more of the background
            int gridCols = 12; // Increased from 6 to 12
            int gridRows = 10; // Increased from 5 to 10
            double cellWidth = width / (gridCols + 1);
            double cellHeight = height / (gridRows + 1);
            
            var rand = new Random();
            for (int row = 0; row < gridRows; row++)
            {
                for (int col = 0; col < gridCols; col++)
                {
                    // Add some controlled randomness within each grid cell
                    double x = (col + 1) * cellWidth + (rand.NextDouble() - 0.5) * cellWidth * 0.7;
                    double y = (row + 1) * cellHeight + (rand.NextDouble() - 0.5) * cellHeight * 0.7;
                    
                                // Ensure nodes stay within bounds with smaller margins
            x = Math.Max(30, Math.Min(width - 30, x));
            y = Math.Max(30, Math.Min(height - 30, y));
            
            neuralNodePositions.Add(new Point(x, y));
        }
    }
    
    // Add additional random nodes to fill gaps and create more density
    int additionalNodes = 20;
    for (int i = 0; i < additionalNodes; i++)
    {
        double x = rand.Next(50, (int)(width - 50));
        double y = rand.Next(50, (int)(height - 50));
        neuralNodePositions.Add(new Point(x, y));
    }

    // 2. Create structured edges: connect nodes in a more organized pattern
    neuralEdges.Clear();
    int totalNodes = neuralNodePositions.Count;
    
    for (int i = 0; i < totalNodes; i++)
    {
        var ptA = neuralNodePositions[i];
        var connections = new List<(double dist, int j)>();
        
        // Connect to nearest neighbors but with more structure
        for (int j = 0; j < totalNodes; j++)
        {
            if (i == j) continue;
            var ptB = neuralNodePositions[j];
            double dist = Math.Sqrt(Math.Pow(ptA.X - ptB.X, 2) + Math.Pow(ptA.Y - ptB.Y, 2));
            
            // Prefer connections to nodes within a reasonable distance
            if (dist < Math.Min(width, height) * 0.25) // Reduced from 0.3 to 0.25 for tighter connections
            {
                connections.Add((dist, j));
            }
        }
        
        // Sort by distance and take the closest connections
        var sortedConnections = connections.OrderBy(x => x.dist).Take(MaxConnectionsPerNode);
        foreach (var (_, j) in sortedConnections)
        {
            var edge = (Math.Min(i, j), Math.Max(i, j));
            if (!neuralEdges.Contains(edge))
                neuralEdges.Add(edge);
        }
    }

    // 3. Add nodes and lines as children of the canvas
    NeuralNetworkCanvas.Children.Clear();
    neuralLines.Clear();
    neuralNodes.Clear();

   foreach (var e in neuralEdges)
{
 var line = new Line
 {
        Stroke = new SolidColorBrush(Color.FromArgb(70, 59, 130, 246)), // Reduced alpha from 90 to 70 for better density
         StrokeThickness = 1.8, // Reduced from 2.5 to 1.8 for cleaner look with more lines
        Opacity = 0 // will animate in
 };
 NeuralNetworkCanvas.Children.Add(line);
 neuralLines.Add(line);
}

    foreach (var pt in neuralNodePositions)
{
    // Create different node types for visual variety while maintaining consistency
    int nodeIndex = neuralNodes.Count;
    bool isMainNode = nodeIndex % 4 == 0; // Every 4th node is a main node (reduced frequency)
    bool isSecondaryNode = nodeIndex % 3 == 0; // Every 3rd node is a secondary node
    
    var ell = new Ellipse
    {
        Width = isMainNode ? 4.5 : (isSecondaryNode ? 3.2 : 2.8),  // Three sizes for variety
        Height = isMainNode ? 4.5 : (isSecondaryNode ? 3.2 : 2.8),
        Fill = new SolidColorBrush(Color.FromArgb(200, 59, 130, 246)), // Slightly reduced alpha for density
        Stroke = new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), // Reduced white glow
        StrokeThickness = isMainNode ? 0.6 : (isSecondaryNode ? 0.4 : 0.3),
        Opacity = 0, // fades in with animation
        Effect = new DropShadowEffect {
            BlurRadius = isMainNode ? 5 : (isSecondaryNode ? 3 : 2),
            ShadowDepth = 0,
            Color = Color.FromArgb(80, 59, 130, 246) // Reduced shadow intensity
        }
    };
    Canvas.SetLeft(ell, width / 2);
    Canvas.SetTop(ell, height / 2);
    NeuralNetworkCanvas.Children.Add(ell);
    neuralNodes.Add(ell);
}


    // 4. Animate nodes from center to positions, fade in
    int nodeAnimTotal = neuralNodes.Count;
    for (int i = 0; i < nodeAnimTotal; i++)
    {
        var pt = neuralNodePositions[i];
        var ell = neuralNodes[i];

        var animLeft = new DoubleAnimation(width / 2, pt.X - ell.Width/2, TimeSpan.FromMilliseconds(800)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, BeginTime = TimeSpan.FromMilliseconds(i * 40) };
        var animTop = new DoubleAnimation(height / 2, pt.Y - ell.Height/2, TimeSpan.FromMilliseconds(800)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, BeginTime = TimeSpan.FromMilliseconds(i * 40) };
        var animOpacity = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(500)) { BeginTime = TimeSpan.FromMilliseconds(i * 40 + 200) };
        ell.BeginAnimation(Canvas.LeftProperty, animLeft);
        ell.BeginAnimation(Canvas.TopProperty, animTop);
        ell.BeginAnimation(UIElement.OpacityProperty, animOpacity);
    }

    // 5. Animate lines one-by-one in sync with progress
    // Instead of fixed timing, reveal lines as the progress bar fills
    int linesCount = neuralLines.Count;
    double durationTotal = WELCOME_DURATION_SECONDS*1000; //12s default

    // Schedules edges to fade in as progress bar updates
    _ = AnimateLinesWithProgress(linesCount, durationTotal);
}

// Helper for lines animation driven by progress bar value
private async Task AnimateLinesWithProgress(int linesCount, double durationMs)
{
    // Wait a bit for nodes to arrive first
    await Task.Delay(1200);
    // Lines will appear at regular progress intervals
    double revealed = 0;
    while (revealed < linesCount)
    {
        // Calculate current progress (0-1)
        double progressRatio = Math.Min(1, progress / 100.0);
        int showLines = (int)(progressRatio * linesCount);
        showLines = Math.Max(showLines, (int)(revealed+1)); // reveal at least one more as bar moves

        for (int i = (int)revealed; i < showLines && i < linesCount; i++)
        {
            var line = neuralLines[i];
            // Set coordinates (only now, as nodes animated in)
            var a = neuralNodePositions[neuralEdges[i].Item1];
            var b = neuralNodePositions[neuralEdges[i].Item2];
            line.X1 = a.X;
            line.Y1 = a.Y;
            line.X2 = b.X;
            line.Y2 = b.Y;
            var animOpacity = new DoubleAnimation(0, 0.12, TimeSpan.FromMilliseconds(400)); // Reduced opacity from 0.17 to 0.12
            line.BeginAnimation(UIElement.OpacityProperty, animOpacity);
        }
        revealed = showLines;
        await Task.Delay(WELCOME_DURATION_SECONDS * 10); // Tune this for granularity
    }
}

        private void StartShimmerAnimation()
        {
            var shimmerAnimation = new DoubleAnimation
            {
                From = -200,
                To = 1400,
                Duration = TimeSpan.FromSeconds(3),
                RepeatBehavior = RepeatBehavior.Forever
            };

            ShimmerEffect.RenderTransform = new TranslateTransform();
            ShimmerEffect.BeginAnimation(TranslateTransform.XProperty, shimmerAnimation);
        }

        private void StartProgressAnimation()
        {
            progressTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(80)
            };

            progressTimer.Tick += (s, e) =>
            {
                progress += 0.8;
                if (progress >= 100)
                {
                    progress = 100;
                    progressTimer?.Stop();
                }

                ProgressBar.Width = (progress / 100.0) * 350;
                ProgressText.Text = $"{Math.Round(progress)}% Complete";
            };

            progressTimer.Start();
        }

        private void StartStepAnimation()
        {
            stepTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(2)
            };

            stepTimer.Tick += (s, e) =>
            {
                if (currentStep < steps.Length - 1)
                {
                    currentStep++;
                    UpdateCurrentStep();
                }
                else
                {
                    stepTimer?.Stop();
                }
            };

            // Initialize first step
            UpdateCurrentStep();
            stepTimer.Start();
        }

        private void UpdateCurrentStep()
        {
            if (currentStep < steps.Length)
            {
                StatusText.Text = steps[currentStep].Text;
                // Update status icon if needed
            }
        }

        private async void StartNavigationTimer()
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(WELCOME_DURATION_SECONDS));
                await Dispatcher.InvokeAsync(() => NavigateToMainWindow());
            }
            catch (Exception)
            {
                await Dispatcher.InvokeAsync(() => NavigateToMainWindow());
            }
        }

        private void NavigateToMainWindow()
        {
            try
            {
                // Stop all timers
                progressTimer?.Stop();
                stepTimer?.Stop();

                // Create and show the main window
                var mainWindow = new MainWindow();
                mainWindow.Show();
                
                // Close this welcome page
                this.Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Error navigating to main window: {ex.Message}",
                    "Navigation Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
                Application.Current.Shutdown();
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            // Clean up timers
            progressTimer?.Stop();
            stepTimer?.Stop();
            base.OnClosed(e);
        }
    }

    // Helper class for step information
    public class StepInfo
    {
        public string Text { get; set; }
        public string IconPath { get; set; }

        public StepInfo(string text, string iconPath)
        {
            Text = text;
            IconPath = iconPath;
        }
    }
} 