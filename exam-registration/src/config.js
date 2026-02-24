// Configuration file for exam-registration frontend
const config = {
  // Backend API base URL
  backendBaseUrl:
    process.env.REACT_APP_BACKEND_BASE_URL || "https://devapi.aiproctorlock.com",

  // API endpoints
  endpoints: {
    examSlots: "/round-1/exam-rounds/flattened",
    sendVerification: "/send-verification",
    verifyEmailCode: "/verify-email-code",
    register: "/register",
  },

  // Timeout settings
  timeout: 30000, // 30 seconds

  // Other settings
  enableLogging: true,
};

// Helper function to get full API URL
export const getApiUrl = (endpoint) => {
  return `${config.backendBaseUrl}${endpoint}`;
};

export default config;
