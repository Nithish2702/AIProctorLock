import React, { useState, useRef, useEffect, useCallback } from "react";
import axios from "axios";
import FileUpload from "./FileUpload";
import CameraCapture from "./CameraCapture";
import "./RegistrationForm.css";
import { getApiUrl } from "../config";

const RegistrationForm = () => {
  const [formData, setFormData] = useState({
    firstName: "",
    lastName: "",
    email: "",
    contact: "",
    dob: "",
    programmingLanguage: "",
    password: "",
    confirmPassword: "",
    experience: "",
    education: "",
    examDate: "",
    examTime: "",
  });

  const [errors, setErrors] = useState({});
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [resumeFile, setResumeFile] = useState(null);
  const [photoData, setPhotoData] = useState(null);
  const [showSuccess, setShowSuccess] = useState(false);
  const [passwordMatch, setPasswordMatch] = useState(true);
  const [registeredEmail, setRegisteredEmail] = useState("");

  // Email verification states
  const [emailVerificationSent, setEmailVerificationSent] = useState(false);
  const [isEmailVerified, setIsEmailVerified] = useState(false);
  const [verificationCode, setVerificationCode] = useState("");
  const [isSendingVerification, setIsSendingVerification] = useState(false);
  const [isVerifyingCode, setIsVerifyingCode] = useState(false);

  // Exam slots state
  const [availableSlots, setAvailableSlots] = useState([]);
  const [isLoadingSlots, setIsLoadingSlots] = useState(false);
  const [selectedSlot, setSelectedSlot] = useState(null);

  // Field validation states
  const [fieldValid, setFieldValid] = useState({
    firstName: false,
    lastName: false,
    email: false,
    contact: false,
    dob: false,
    programmingLanguage: false,
    password: false,
    confirmPassword: false,
    experience: false,
    education: false,
    examDate: false,
    examTime: false,
  });

  const dateInputRef = useRef(null);

  // Fetch available exam slots from API
  const fetchAvailableSlots = async () => {
    setIsLoadingSlots(true);
    try {
      const response = await axios.get(
        getApiUrl("/round-1/exam-rounds/flattened")
      );
      if (response.data.available_slots) {
        console.log("Received exam slots:", response.data.available_slots);
        setAvailableSlots(response.data.available_slots);
      }
    } catch (error) {
      console.error("Error fetching exam slots:", error);
      // Fallback to empty array if API fails
      setAvailableSlots([]);
    } finally {
      setIsLoadingSlots(false);
    }
  };

  // Validation functions
  const isNameValid = (name) => {
    return /^[A-Za-z\s]+$/.test(name) && name.trim().length >= 2;
  };

  const isEmailValid = (email) => {
    return /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(email);
  };

  const isContactValid = (contact) => {
    return /^\d{10}$/.test(contact);
  };

  const isPasswordValid = (password) => {
    return (
      password.length >= 12 &&
      /[A-Z]/.test(password) && // At least one uppercase letter
      /[a-z]/.test(password) && // At least one lowercase letter
      /\d/.test(password) && // At least one number
      /[!@#$%^&*(),.?":{}|<>]/.test(password)
    ); // At least one symbol
  };

  const getPasswordError = (password) => {
    if (!password) return "Password is required";

    const errors = [];
    if (password.length < 12) errors.push("at least 12 characters");
    if (!/[A-Z]/.test(password)) errors.push("at least one uppercase letter");
    if (!/[a-z]/.test(password)) errors.push("at least one lowercase letter");
    if (!/\d/.test(password)) errors.push("at least one number");
    if (!/[!@#$%^&*(),.?":{}|<>]/.test(password))
      errors.push("at least one symbol");

    if (errors.length > 0) {
      return `Password must contain ${errors.join(", ")}`;
    }

    return "";
  };

  const calculateAge = (dateOfBirth) => {
    const today = new Date();
    const birthDate = new Date(dateOfBirth);
    let age = today.getFullYear() - birthDate.getFullYear();
    const monthDiff = today.getMonth() - birthDate.getMonth();

    if (
      monthDiff < 0 ||
      (monthDiff === 0 && today.getDate() < birthDate.getDate())
    ) {
      age--;
    }

    return age;
  };

  const isAgeValid = (dateOfBirth) => {
    if (!dateOfBirth) return false;
    const age = calculateAge(dateOfBirth);
    return age >= 18;
  };

  const validateField = useCallback(
    (name, value) => {
      let isValid = false;

      switch (name) {
        case "firstName":
        case "lastName":
          isValid = isNameValid(value);
          break;
        case "email":
          isValid = isEmailValid(value);
          break;
        case "contact":
          isValid = isContactValid(value);
          break;
        case "dob":
          isValid = value.trim() !== "" && isAgeValid(value);
          break;
        case "programmingLanguage":
        case "experience":
        case "education":
          isValid = value.trim() !== "";
          break;
        case "examDate":
          isValid = value.trim() !== "";
          break;
        case "examTime":
          isValid = value.trim() !== "";
          break;
        case "password":
          isValid = isPasswordValid(value);
          break;
        case "confirmPassword":
          isValid = value === formData.password && value !== "";
          break;
        default:
          isValid = false;
      }

      setFieldValid((prev) => ({
        ...prev,
        [name]: isValid,
      }));

      return isValid;
    },
    [formData.password]
  );

  // Load exam slots on component mount
  useEffect(() => {
    fetchAvailableSlots();
  }, []);

  // Auto-select when only one option is available
  useEffect(() => {
    if (availableSlots.length > 0) {
      const uniqueDates = Array.from(
        new Set(availableSlots.map((slot) => slot.date))
      );
      const uniqueTimes = Array.from(
        new Set(availableSlots.map((slot) => slot.time))
      );

      // If only one date and one time available
      if (uniqueDates.length === 1 && uniqueTimes.length === 1) {
        const slot = availableSlots[0];
        setFormData((prev) => ({
          ...prev,
          examDate: slot.date,
          examTime: slot.time,
        }));
        setSelectedSlot(slot);
        validateField("examDate", slot.date);
        validateField("examTime", slot.time);
      }
      // If only one date available
      else if (uniqueDates.length === 1) {
        const date = uniqueDates[0];
        if (!formData.examDate || formData.examDate !== date) {
          setFormData((prev) => ({
            ...prev,
            examDate: date,
          }));
          validateField("examDate", date);
        }
      }
      // If only one time available
      else if (uniqueTimes.length === 1) {
        const time = uniqueTimes[0];
        if (!formData.examTime || formData.examTime !== time) {
          setFormData((prev) => ({
            ...prev,
            examTime: time,
          }));
          validateField("examTime", time);
        }
      }
    }
  }, [availableSlots, formData.examDate, formData.examTime, validateField]);

  const handleInputChange = (e) => {
    const { name, value } = e.target;

    // Special handling for name fields - only allow alphabets and spaces
    if (name === "firstName" || name === "lastName") {
      const alphabetOnly = value.replace(/[^A-Za-z\s]/g, "");
      setFormData((prev) => ({
        ...prev,
        [name]: alphabetOnly,
      }));
      validateField(name, alphabetOnly);
    } else {
      setFormData((prev) => ({
        ...prev,
        [name]: value,
      }));
      validateField(name, value);
    }

    // Real-time password validation and matching
    if (name === "password") {
      const newConfirmPassword = formData.confirmPassword;
      setPasswordMatch(
        value === newConfirmPassword || newConfirmPassword === ""
      );

      // Show password requirements in real-time
      const passwordError = getPasswordError(value);
      if (passwordError) {
        setErrors((prev) => ({
          ...prev,
          password: passwordError,
        }));
      } else {
        setErrors((prev) => ({
          ...prev,
          password: "",
        }));
      }

      // Re-validate confirm password if it exists
      if (newConfirmPassword) {
        validateField("confirmPassword", newConfirmPassword);
      }
    } else if (name === "confirmPassword") {
      setPasswordMatch(value === formData.password);
      validateField("confirmPassword", value);
    }

    // Reset email verification if email changes
    if (name === "email") {
      setEmailVerificationSent(false);
      setIsEmailVerified(false);
      setVerificationCode("");

      // Real-time email validation
      if (value && !isEmailValid(value)) {
        setErrors((prev) => ({
          ...prev,
          email: "Please enter a valid email address",
        }));
      } else {
        setErrors((prev) => ({
          ...prev,
          email: "",
        }));
      }
    }

    // Real-time age validation for DOB
    if (name === "dob") {
      if (value && !isAgeValid(value)) {
        const age = calculateAge(value);
        setErrors((prev) => ({
          ...prev,
          dob: `You must be at least 18 years old to register. Current age: ${age}`,
        }));
      } else {
        setErrors((prev) => ({
          ...prev,
          dob: "",
        }));
      }
    }

    // Clear error when user starts typing (except for password and dob which have real-time validation)
    if (errors[name] && name !== "password" && name !== "dob") {
      setErrors((prev) => ({
        ...prev,
        [name]: "",
      }));
    }
  };

  const handleDateClick = () => {
    if (dateInputRef.current) {
      dateInputRef.current.showPicker();
    }
  };

  const sendEmailVerification = async () => {
    if (!formData.email.trim()) {
      setErrors({ email: "Email is required" });
      return;
    }

    if (!isEmailValid(formData.email)) {
      setErrors({ email: "Please enter a valid email address" });
      return;
    }

    setIsSendingVerification(true);
    setErrors({});

    try {
      const response = await axios.post(
        getApiUrl("/send-verification"),
        { email: formData.email },
        {
          headers: {
            "Content-Type": "application/x-www-form-urlencoded",
          },
        }
      );

      if (response.data.success) {
        setEmailVerificationSent(true);
        setErrors({});
      }
    } catch (error) {
      console.error("Email verification error:", error);
      const errorMessage =
        error.response?.data?.detail || "Failed to send verification email";
      setErrors({ email: errorMessage });
    } finally {
      setIsSendingVerification(false);
    }
  };

  const verifyEmailCode = async () => {
    if (!verificationCode.trim()) {
      setErrors({ verificationCode: "Verification code is required" });
      return;
    }

    setIsVerifyingCode(true);
    setErrors({});

    try {
      const formDataToSend = new FormData();
      formDataToSend.append("email", formData.email);
      formDataToSend.append("verification_code", verificationCode);

      const response = await axios.post(
        getApiUrl("/verify-email-code"),
        formDataToSend,
        {
          headers: {
            "Content-Type": "multipart/form-data",
          },
        }
      );

      if (response.data.success) {
        setIsEmailVerified(true);
        setErrors({});
        // Mark email as valid after verification
        setFieldValid((prev) => ({
          ...prev,
          email: true,
        }));
      }
    } catch (error) {
      console.error("Code verification error:", error);
      const errorMessage =
        error.response?.data?.detail || "Invalid verification code";
      setErrors({ verificationCode: errorMessage });
    } finally {
      setIsVerifyingCode(false);
    }
  };

  const validateForm = () => {
    const newErrors = {};

    if (!formData.firstName.trim()) {
      newErrors.firstName = "First name is required";
    } else if (!isNameValid(formData.firstName)) {
      newErrors.firstName =
        "First name should only contain alphabets and be at least 2 characters";
    }

    if (!formData.lastName.trim()) {
      newErrors.lastName = "Last name is required";
    } else if (!isNameValid(formData.lastName)) {
      newErrors.lastName =
        "Last name should only contain alphabets and be at least 2 characters";
    }

    if (!formData.email.trim()) {
      newErrors.email = "Email is required";
    } else if (!isEmailValid(formData.email)) {
      newErrors.email = "Please enter a valid email address";
    }

    if (!isEmailVerified) {
      newErrors.email = "Please verify your email first";
    }

    if (!formData.contact.trim()) {
      newErrors.contact = "Contact number is required";
    } else if (!isContactValid(formData.contact)) {
      newErrors.contact = "Contact number must be exactly 10 digits";
    }

    if (!formData.dob) {
      newErrors.dob = "Date of birth is required";
    } else if (!isAgeValid(formData.dob)) {
      const age = calculateAge(formData.dob);
      newErrors.dob = `You must be at least 18 years old to register. Current age: ${age}`;
    }

    if (!formData.programmingLanguage) {
      newErrors.programmingLanguage = "Programming language is required";
    }

    if (!formData.experience.trim()) {
      newErrors.experience = "Experience is required";
    }

    if (!formData.education.trim()) {
      newErrors.education = "Education is required";
    }

    if (!formData.examDate) {
      newErrors.examDate = "Exam date is required";
    }

    if (!formData.examTime) {
      newErrors.examTime = "Exam time is required";
    }

    if (!formData.password) {
      newErrors.password = "Password is required";
    } else {
      const passwordError = getPasswordError(formData.password);
      if (passwordError) {
        newErrors.password = passwordError;
      }
    }

    if (!formData.confirmPassword) {
      newErrors.confirmPassword = "Confirm password is required";
    } else if (formData.password !== formData.confirmPassword) {
      newErrors.confirmPassword = "Passwords do not match";
    }

    if (!photoData) {
      newErrors.photo = "Photo capture is required";
    }

    setErrors(newErrors);
    return Object.keys(newErrors).length === 0;
  };

  const handleSubmit = async (e) => {
    e.preventDefault();

    if (!validateForm()) {
      return;
    }

    setIsSubmitting(true);

    try {
      const formDataToSend = new FormData();

      // Map frontend fields to backend expected fields
      const fullName = `${formData.firstName} ${formData.lastName}`;
      formDataToSend.append("name", fullName);
      formDataToSend.append("email", formData.email);
      formDataToSend.append("password", formData.password);
      formDataToSend.append("phone", formData.contact);
      formDataToSend.append("experience", formData.experience);
      formDataToSend.append(
        "programmingLanguage",
        formData.programmingLanguage
      );
      formDataToSend.append("education", formData.education);
      formDataToSend.append("dob", formData.dob);
      formDataToSend.append("exam_date", formData.examDate);
      formDataToSend.append("exam_time", formData.examTime);
      if (resumeFile) {
        formDataToSend.append("resume", resumeFile);
      }
      formDataToSend.append("capturedPhoto", photoData);

      // Debug: Log all data being sent
      console.log("Sending registration data:", {
        name: fullName,
        email: formData.email,
        phone: formData.contact,
        experience: formData.experience,
        programmingLanguage: formData.programmingLanguage,
        education: formData.education,
        dob: formData.dob,
        exam_date: formData.examDate,
        exam_time: formData.examTime,
        resume: resumeFile?.name || "not uploaded",
        photo: photoData ? "captured" : "none",
      });

      const response = await axios.post(
        getApiUrl("/register"),
        formDataToSend,
        {
          headers: {
            "Content-Type": "multipart/form-data",
          },
        }
      );

      if (response.status === 201) {
        // Store the registered email before resetting form data
        setRegisteredEmail(formData.email);
        setShowSuccess(true);
        // Reset form
        setFormData({
          firstName: "",
          lastName: "",
          email: "",
          contact: "",
          dob: "",
          programmingLanguage: "",
          password: "",
          confirmPassword: "",
          experience: "",
          education: "",
          examDate: "",
          examTime: "",
        });
        setResumeFile(null);
        setPhotoData(null);
        setPasswordMatch(true);
        setEmailVerificationSent(false);
        setIsEmailVerified(false);
        setVerificationCode("");
        setFieldValid({
          firstName: false,
          lastName: false,
          email: false,
          contact: false,
          dob: false,
          programmingLanguage: false,
          password: false,
          confirmPassword: false,
          experience: false,
          education: false,
          examDate: false,
          examTime: false,
        });
        setSelectedSlot(null);
      }
    } catch (error) {
      console.error("Registration error:", error);

      // Handle FastAPI error response format
      if (error.response && error.response.data) {
        const errorMessage =
          error.response.data.detail ||
          error.response.data.message ||
          "Registration failed";
        setErrors({
          general: errorMessage,
        });
      } else {
        setErrors({
          general: "An error occurred during registration. Please try again.",
        });
      }
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleContactChange = (e) => {
    const value = e.target.value.replace(/\D/g, "");
    if (value.length <= 10) {
      setFormData((prev) => ({
        ...prev,
        contact: value,
      }));
      validateField("contact", value);
    }
  };

  const isFormValid = () => {
    return (
      fieldValid.firstName &&
      fieldValid.lastName &&
      fieldValid.email &&
      fieldValid.contact &&
      fieldValid.dob &&
      fieldValid.programmingLanguage &&
      fieldValid.experience &&
      fieldValid.education &&
      fieldValid.examDate &&
      fieldValid.examTime &&
      fieldValid.password &&
      fieldValid.confirmPassword &&
      formData.password === formData.confirmPassword &&
      photoData &&
      isEmailVerified
    );
  };

  if (showSuccess) {
    return (
      <div className="app-container">
        <main className="main-content">
          <div className="success-dialog">
            <div className="success-icon">✓</div>
            <h2>Registration Successful!</h2>
            <p style={{ color: "green", fontWeight: "bold" }}>
              Thank you for registering for the exam.
            </p>
            <div className="email-note">
              <strong>
                Your account has been created with email: {registeredEmail}
              </strong>
            </div>
            <div className="verification-note">
              You can now log in and access your account.
            </div>
          </div>
        </main>
      </div>
    );
  }

  return (
    <div className="app-container">
      <main className="main-content">
        <div className="form-container">
          <h1 className="form-title">Register for Exam</h1>

          <form className="registration-form" onSubmit={handleSubmit}>
            <div className="form-row">
              <div className="form-group">
                <label>
                  First Name
                  <span
                    className={`required-star ${
                      fieldValid.firstName ? "valid" : "invalid"
                    }`}
                  >
                    *
                  </span>
                </label>
                <input
                  type="text"
                  name="firstName"
                  placeholder="Enter your first name"
                  value={formData.firstName}
                  onChange={handleInputChange}
                  required
                />
                {errors.firstName && (
                  <small className="error">{errors.firstName}</small>
                )}
              </div>

              <div className="form-group">
                <label>
                  Last Name
                  <span
                    className={`required-star ${
                      fieldValid.lastName ? "valid" : "invalid"
                    }`}
                  >
                    *
                  </span>
                </label>
                <input
                  type="text"
                  name="lastName"
                  placeholder="Enter your last name"
                  value={formData.lastName}
                  onChange={handleInputChange}
                  required
                />
                {errors.lastName && (
                  <small className="error">{errors.lastName}</small>
                )}
              </div>
            </div>

            <div className="form-group">
              <label>
                Email
                <span
                  className={`required-star ${
                    fieldValid.email && isEmailVerified ? "valid" : "invalid"
                  }`}
                >
                  *
                </span>
              </label>
              <input
                type="email"
                name="email"
                placeholder="Enter your email"
                value={formData.email}
                onChange={handleInputChange}
                required
              />
              {errors.email && <small className="error">{errors.email}</small>}

              {/* Email Verification Section */}
              <div className="email-verification-section">
                {!isEmailVerified &&
                  formData.email &&
                  isEmailValid(formData.email) && (
                    <button
                      type="button"
                      className="send-verification-btn"
                      onClick={sendEmailVerification}
                      disabled={isSendingVerification}
                    >
                      {isSendingVerification
                        ? "Sending..."
                        : "Send Verification Code"}
                    </button>
                  )}

                {emailVerificationSent && !isEmailVerified && (
                  <div className="verification-code-section">
                    <div className="verification-info">
                      <span className="email-icon">📧</span>
                      <span>Verification code sent to {formData.email}</span>
                    </div>
                    <div className="code-input-group">
                      <input
                        type="text"
                        placeholder="Enter 6-digit code"
                        value={verificationCode}
                        onChange={(e) => setVerificationCode(e.target.value)}
                        maxLength="6"
                        className="verification-code-input"
                      />
                      <button
                        type="button"
                        className="verify-code-btn"
                        onClick={verifyEmailCode}
                        disabled={isVerifyingCode}
                      >
                        {isVerifyingCode ? "Verifying..." : "Verify"}
                      </button>
                    </div>
                    {errors.verificationCode && (
                      <small className="error">{errors.verificationCode}</small>
                    )}
                    <button
                      type="button"
                      className="resend-code-btn"
                      onClick={sendEmailVerification}
                    >
                      Resend Code
                    </button>
                  </div>
                )}

                {isEmailVerified && (
                  <div className="email-verified-badge">
                    <span className="verified-icon">✓</span>
                    <span>Email verified successfully</span>
                  </div>
                )}
              </div>
            </div>

            <div className="form-group">
              <label>
                Contact Number
                <span
                  className={`required-star ${
                    fieldValid.contact ? "valid" : "invalid"
                  }`}
                >
                  *
                </span>
              </label>
              <input
                type="text"
                name="contact"
                placeholder="Enter your contact number"
                value={formData.contact}
                onChange={handleContactChange}
                maxLength="10"
                required
              />
              {errors.contact && (
                <small className="error">{errors.contact}</small>
              )}
            </div>

            <div className="form-group">
              <label>
                Date of Birth
                <span
                  className={`required-star ${
                    fieldValid.dob ? "valid" : "invalid"
                  }`}
                >
                  *
                </span>
              </label>
              <input
                ref={dateInputRef}
                type="date"
                name="dob"
                placeholder="Select your date of birth"
                value={formData.dob}
                onChange={handleInputChange}
                onClick={handleDateClick}
                required
                className="date-input"
              />
              {errors.dob && <small className="error">{errors.dob}</small>}
            </div>

            <div className="form-group">
              <label>
                Programming Language
                <span
                  className={`required-star ${
                    fieldValid.programmingLanguage ? "valid" : "invalid"
                  }`}
                >
                  *
                </span>
              </label>
              <select
                name="programmingLanguage"
                value={formData.programmingLanguage}
                onChange={handleInputChange}
                required
              >
                <option value="">Select your programming language</option>
                <option value="C#">C#</option>
                <option value="Java">Java</option>
                <option value="Python">Python</option>
                <option value="JavaScript">JavaScript</option>
                <option value="C++">C++</option>
                <option value="React">React</option>
                <option value="Angular">Angular</option>
                <option value="Vue.js">Vue.js</option>
              </select>
              {errors.programmingLanguage && (
                <small className="error">{errors.programmingLanguage}</small>
              )}
            </div>

            <div className="form-group">
              <label>
                Experience
                <span
                  className={`required-star ${
                    fieldValid.experience ? "valid" : "invalid"
                  }`}
                >
                  *
                </span>
              </label>
              <select
                name="experience"
                value={formData.experience}
                onChange={handleInputChange}
                required
              >
                <option value="">Select your experience level</option>
                <option value="Fresh Graduate">Fresh Graduate</option>
                <option value="0-1 years">0-1 years</option>
                <option value="1-2 years">1-2 years</option>
                <option value="2-5 years">2-5 years</option>
                <option value="5+ years">5+ years</option>
              </select>
              {errors.experience && (
                <small className="error">{errors.experience}</small>
              )}
            </div>

            <div className="form-group">
              <label>
                Education
                <span
                  className={`required-star ${
                    fieldValid.education ? "valid" : "invalid"
                  }`}
                >
                  *
                </span>
              </label>
              <select
                name="education"
                value={formData.education}
                onChange={handleInputChange}
                required
              >
                <option value="">Select your education level</option>
                <option value="High School">High School</option>
                <option value="Diploma">Diploma</option>
                <option value="Bachelor's Degree">Bachelor's Degree</option>
                <option value="Master's Degree">Master's Degree</option>
                <option value="PhD">PhD</option>
              </select>
              {errors.education && (
                <small className="error">{errors.education}</small>
              )}
            </div>

            <div className="form-section">
              <h3>
                Exam Slot Selection{" "}
                <span
                  className={`required-star ${
                    fieldValid.examDate && fieldValid.examTime
                      ? "valid"
                      : "invalid"
                  }`}
                >
                  *
                </span>
              </h3>

              {isLoadingSlots ? (
                <div className="loading-slots">
                  <p>Loading available exam slots...</p>
                </div>
              ) : (
                <div className="exam-slots-container">
                  <div className="slots-info">
                    <p>Select your preferred exam date and time:</p>
                  </div>

                  <div className="exam-slot-selection">
                    {(() => {
                      const uniqueDates = Array.from(
                        new Set(availableSlots.map((slot) => slot.date))
                      );
                      const uniqueTimes = Array.from(
                        new Set(availableSlots.map((slot) => slot.time))
                      );

                      // If only one date and one time available
                      if (
                        uniqueDates.length === 1 &&
                        uniqueTimes.length === 1
                      ) {
                        const slot = availableSlots[0];
                        return (
                          <div className="single-slot-display">
                            <div className="slot-info">
                              <strong>Available Exam Slot:</strong>
                              <div className="slot-details">
                                <span className="slot-date">{slot.date}</span>
                                <span className="slot-time">{slot.time}</span>
                                <span className="slot-seats">
                                  ({slot.available_seats} seats available)
                                </span>
                              </div>
                            </div>
                          </div>
                        );
                      }

                      // If only one date available
                      if (uniqueDates.length === 1) {
                        const date = uniqueDates[0];
                        const dateSlots = availableSlots.filter(
                          (slot) => slot.date === date
                        );

                        return (
                          <div className="single-date-selection">
                            <div className="form-group">
                              <label>Exam Date</label>
                              <div className="fixed-date">{date}</div>
                            </div>

                            <div className="form-group">
                              <label>Exam Time</label>
                              <select
                                value={formData.examTime}
                                onChange={(e) => {
                                  const selectedTime = e.target.value;
                                  setFormData((prev) => ({
                                    ...prev,
                                    examTime: selectedTime,
                                  }));

                                  const slot = availableSlots.find(
                                    (slot) =>
                                      slot.date === date &&
                                      slot.time === selectedTime
                                  );

                                  if (slot) {
                                    setSelectedSlot(slot);
                                  }

                                  validateField("examTime", selectedTime);
                                }}
                                required
                              >
                                <option value="">Select exam time</option>
                                {dateSlots.map((slot) => (
                                  <option
                                    key={slot.slot_datetime}
                                    value={slot.time}
                                  >
                                    {slot.time} ({slot.available_seats} seats
                                    available)
                                  </option>
                                ))}
                              </select>
                              {errors.examTime && (
                                <small className="error">
                                  {errors.examTime}
                                </small>
                              )}
                            </div>
                          </div>
                        );
                      }

                      // If only one time available
                      if (uniqueTimes.length === 1) {
                        const time = uniqueTimes[0];
                        const timeSlots = availableSlots.filter(
                          (slot) => slot.time === time
                        );

                        return (
                          <div className="single-time-selection">
                            <div className="form-group">
                              <label>Exam Date</label>
                              <select
                                value={formData.examDate}
                                onChange={(e) => {
                                  const selectedDate = e.target.value;
                                  setFormData((prev) => ({
                                    ...prev,
                                    examDate: selectedDate,
                                  }));

                                  const slot = availableSlots.find(
                                    (slot) =>
                                      slot.date === selectedDate &&
                                      slot.time === time
                                  );

                                  if (slot) {
                                    setSelectedSlot(slot);
                                  }

                                  validateField("examDate", selectedDate);
                                }}
                                required
                              >
                                <option value="">Select exam date</option>
                                {timeSlots.map((slot) => (
                                  <option
                                    key={slot.slot_datetime}
                                    value={slot.date}
                                  >
                                    {slot.date} ({slot.available_seats} seats
                                    available)
                                  </option>
                                ))}
                              </select>
                              {errors.examDate && (
                                <small className="error">
                                  {errors.examDate}
                                </small>
                              )}
                            </div>

                            <div className="form-group">
                              <label>Exam Time</label>
                              <div className="fixed-time">{time}</div>
                            </div>
                          </div>
                        );
                      }

                      // Multiple dates and times available - show both dropdowns
                      return (
                        <div className="exam-slot-dropdowns">
                          <div className="form-group">
                            <label>Exam Date</label>
                            <select
                              value={formData.examDate}
                              onChange={(e) => {
                                const selectedDate = e.target.value;
                                setFormData((prev) => ({
                                  ...prev,
                                  examDate: selectedDate,
                                  examTime: "", // Reset time when date changes
                                }));
                                setSelectedSlot(null);
                                validateField("examDate", selectedDate);
                                validateField("examTime", "");
                              }}
                              required
                            >
                              <option value="">Select exam date</option>
                              {uniqueDates.map((date) => (
                                <option key={date} value={date}>
                                  {date}
                                </option>
                              ))}
                            </select>
                            {errors.examDate && (
                              <small className="error">{errors.examDate}</small>
                            )}
                          </div>

                          <div className="form-group">
                            <label>Exam Time</label>
                            <select
                              value={formData.examTime}
                              onChange={(e) => {
                                const selectedTime = e.target.value;
                                setFormData((prev) => ({
                                  ...prev,
                                  examTime: selectedTime,
                                }));

                                const slot = availableSlots.find(
                                  (slot) =>
                                    slot.date === formData.examDate &&
                                    slot.time === selectedTime
                                );

                                if (slot) {
                                  setSelectedSlot(slot);
                                }

                                validateField("examTime", selectedTime);
                              }}
                              disabled={!formData.examDate}
                              required
                            >
                              <option value="">Select exam time</option>
                              {formData.examDate &&
                                availableSlots
                                  .filter(
                                    (slot) => slot.date === formData.examDate
                                  )
                                  .map((slot) => (
                                    <option
                                      key={slot.slot_datetime}
                                      value={slot.time}
                                    >
                                      {slot.time} ({slot.available_seats} seats
                                      available)
                                    </option>
                                  ))}
                            </select>
                            {errors.examTime && (
                              <small className="error">{errors.examTime}</small>
                            )}
                          </div>
                        </div>
                      );
                    })()}
                  </div>

                  {selectedSlot && (
                    <div className="selected-slot-info">
                      <strong>Selected Slot:</strong> {selectedSlot.date} at{" "}
                      {selectedSlot.time}
                      <div className="slot-details">
                        <small>
                          Available seats: {selectedSlot.available_seats}
                        </small>
                      </div>
                    </div>
                  )}
                </div>
              )}
            </div>

            <div className="form-group">
              <label>
                Password
                <span
                  className={`required-star ${
                    fieldValid.password ? "valid" : "invalid"
                  }`}
                >
                  *
                </span>
              </label>
              <input
                type="password"
                name="password"
                placeholder="Enter your password"
                value={formData.password}
                onChange={handleInputChange}
                required
              />
              {errors.password && (
                <small className="error">{errors.password}</small>
              )}
            </div>

            <div className="form-group">
              <label>
                Confirm Password
                <span
                  className={`required-star ${
                    fieldValid.confirmPassword ? "valid" : "invalid"
                  }`}
                >
                  *
                </span>
              </label>
              <input
                type="password"
                name="confirmPassword"
                placeholder="Confirm your password"
                value={formData.confirmPassword}
                onChange={handleInputChange}
                required
              />
              {!passwordMatch && formData.confirmPassword && (
                <small className="error">Passwords do not match</small>
              )}
              {errors.confirmPassword && (
                <small className="error">{errors.confirmPassword}</small>
              )}
            </div>

            <div className="form-section">
              <h3>Resume Upload</h3>
              <FileUpload
                onFileSelect={setResumeFile}
                error={errors.resume}
                isValid={!!resumeFile}
              />
            </div>

            <div className="form-section">
              <h3>
                Photo Capture{" "}
                <span
                  className={`required-star ${photoData ? "valid" : "invalid"}`}
                >
                  *
                </span>
              </h3>
              <CameraCapture
                onPhotoCapture={setPhotoData}
                error={errors.photo}
              />
            </div>

            {!isEmailVerified && formData.email && (
              <div className="warning-message">
                <span className="warning-icon">⚠️</span>
                <span>
                  Please verify your email before completing registration
                </span>
              </div>
            )}

            {errors.general && (
              <div className="error general-error">{errors.general}</div>
            )}

            <button
              type="submit"
              className="register-button"
              disabled={!isFormValid() || isSubmitting}
            >
              {isSubmitting ? "Processing..." : "Register"}
            </button>
          </form>
        </div>
      </main>
    </div>
  );
};

export default RegistrationForm;
