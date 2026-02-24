namespace TechnicalInterview111.Config
{
    public static class BackendSettings
    {
        public static string BaseUrl { get; set; } = "http://127.0.0.1:5000";
        
        // You can also add other backend-related settings here if needed
        public static int TimeoutSeconds { get; set; } = 30;
        public static bool EnableLogging { get; set; } = true;
    }
}
