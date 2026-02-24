@echo off
echo Technical Interview Flow Testing
echo ================================
echo.
echo Choose a test scenario:
echo.
echo 1. Test as user who has passed Round 1 (launched from SafeExamBrowser)
echo 2. Test as user who has NOT passed Round 1 (normal launch)
echo 3. Test with simulated Round 1 passed (change code setting)
echo.
set /p choice="Enter your choice (1-3): "

if "%choice%"=="1" (
    echo.
    echo Testing: User who has passed Round 1
    echo This will launch the app as if it was started from SafeExamBrowser
    echo.
    echo Expected flow:
    echo 1. System check
    echo 2. Login
    echo 3. Camera capture overlay on login card
    echo 4. Status check (detects passed Round 1)
    echo 5. Confirmation dialog
    echo 6. Technical interview instructions
    echo 7. Voice check
    echo 8. Technical interview
    echo.
    pause
    start TechnicalInterview.exe --from-safebrowser
) else if "%choice%"=="2" (
    echo.
    echo Testing: User who has NOT passed Round 1
    echo This will launch the app normally
    echo.
    echo Expected flow:
    echo 1. System check
    echo 2. Login
    echo 3. Camera capture overlay on login card
    echo 4. Status check (detects NOT passed Round 1)
    echo 5. Redirect message
    echo 6. Launch SafeExamBrowser for Round 1
    echo.
    pause
    start TechnicalInterview.exe
) else if "%choice%"=="3" (
    echo.
    echo Testing: Simulated Round 1 passed
    echo You need to change the code setting first:
    echo.
    echo In MainWindow.xaml.cs, line ~820, change:
    echo bool simulatePassedRound1 = false;
    echo to:
    echo bool simulatePassedRound1 = true;
    echo.
    echo Then rebuild and run this test.
    echo.
    pause
    start TechnicalInterview.exe
) else (
    echo Invalid choice. Please run the script again.
    pause
)
