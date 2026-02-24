import smtplib
import os
from email.mime.text import MIMEText
from email.mime.multipart import MIMEMultipart
from datetime import datetime
import logging
from typing import Optional

# Configure logging
logging.basicConfig(level=logging.INFO)
logger = logging.getLogger(__name__)

class HREmailService:
    def __init__(self):
        self.smtp_server = os.getenv("EMAIL_HOST", "smtp.gmail.com")
        self.smtp_port = int(os.getenv("EMAIL_PORT", "587"))
        self.smtp_username = os.getenv("EMAIL_USER")
        self.smtp_password = os.getenv("EMAIL_PASS")
        self.sender_email = os.getenv("EMAIL_USER")  # Use EMAIL_USER as sender email too
        
        if not all([self.smtp_username, self.smtp_password]):
            logger.warning("Email service not fully configured. Set EMAIL_USER and EMAIL_PASS environment variables.")
    
    def send_hr_interview_results_email(self, user_email: str, user_name: str, evaluation_results: dict, round2_status: str = None) -> bool:
        """
        Send HR interview evaluation results email to user with comprehensive Round 2 and Round 3 status
        
        Args:
            user_email: User's email address
            user_name: User's full name
            evaluation_results: Dictionary containing evaluation results
            round2_status: Status of Round 2 (Technical Interview) - pass/fail/None
            
        Returns:
            bool: True if email sent successfully, False otherwise
        """
        try:
            if not all([self.smtp_username, self.smtp_password]):
                logger.error("Email service not configured. Cannot send email.")
                return False
            
            # Extract results from evaluation_results
            average_score = evaluation_results.get("average_score", 0)
            performance_level = evaluation_results.get("performance_level", "Unknown")
            hr_interview_status = evaluation_results.get("hr_interview_status", "unknown")
            total_questions = evaluation_results.get("total_questions_evaluated", 0)
            detailed_scores = evaluation_results.get("detailed_scores", {})
            
            # Determine overall result
            if round2_status and hr_interview_status:
                if round2_status == "pass" and hr_interview_status == "pass":
                    overall_result = "pass"
                    overall_message = "🎉 CONGRATULATIONS! You have successfully passed all rounds of the interview process!"
                else:
                    overall_result = "fail"
                    overall_message = "📋 Thank you for your participation in our interview process."
            else:
                # If we don't have Round 2 status, just focus on HR interview
                overall_result = hr_interview_status
                if hr_interview_status == "pass":
                    overall_message = "🎉 Congratulations on passing the HR interview!"
                else:
                    overall_message = "📋 Thank you for participating in our HR interview process."
            
            # Determine subject and styling based on overall result
            if overall_result == "pass":
                subject = "🎉 Interview Results - Congratulations!"
                header_color = "linear-gradient(135deg, #28a745 0%, #20c997 100%)"
                status_color = "#28a745"
                status_text = "✅ PASSED"
            else:
                subject = "📋 Interview Results - Thank You for Your Participation"
                header_color = "linear-gradient(135deg, #dc3545 0%, #fd7e14 100%)"
                status_color = "#dc3545"
                status_text = "❌ DID NOT PASS"
            
            # Create email content
            html_content = f"""
            <!DOCTYPE html>
            <html>
            <head>
                <meta charset="UTF-8">
                <meta name="viewport" content="width=device-width, initial-scale=1.0">
                <title>Interview Results</title>
                <style>
                    body {{
                        font-family: Arial, sans-serif;
                        line-height: 1.6;
                        color: #333;
                        max-width: 600px;
                        margin: 0 auto;
                        padding: 20px;
                    }}
                    .header {{
                        background: {header_color};
                        color: white;
                        padding: 30px;
                        text-align: center;
                        border-radius: 10px 10px 0 0;
                    }}
                    .content {{
                        background: #f9f9f9;
                        padding: 30px;
                        border-radius: 0 0 10px 10px;
                    }}
                    .result-card {{
                        background: white;
                        border: 2px solid {status_color};
                        border-radius: 8px;
                        padding: 20px;
                        margin: 20px 0;
                    }}
                    .round-details {{
                        background: #f8f9fa;
                        border-left: 4px solid {status_color};
                        padding: 15px;
                        margin: 10px 0;
                        border-radius: 4px;
                    }}
                    .status-pass {{
                        color: #28a745;
                        font-weight: bold;
                    }}
                    .status-fail {{
                        color: #dc3545;
                        font-weight: bold;
                    }}
                    .overall-result {{
                        font-size: 20px;
                        font-weight: bold;
                        text-align: center;
                        margin: 20px 0;
                        padding: 15px;
                        border-radius: 8px;
                    }}
                    .overall-pass {{
                        background: #d4edda;
                        color: #155724;
                        border: 1px solid #c3e6cb;
                    }}
                    .overall-fail {{
                        background: #f8d7da;
                        color: #721c24;
                        border: 1px solid #f5c6cb;
                    }}
                    .performance-level {{
                        font-size: 18px;
                        font-weight: bold;
                        text-align: center;
                        margin: 15px 0;
                        padding: 10px;
                        border-radius: 5px;
                        background: {status_color};
                        color: white;
                    }}
                    .score-breakdown {{
                        display: grid;
                        grid-template-columns: repeat(auto-fit, minmax(150px, 1fr));
                        gap: 10px;
                        margin: 15px 0;
                    }}
                    .score-item {{
                        background: white;
                        padding: 10px;
                        border-radius: 5px;
                        text-align: center;
                        border: 1px solid #dee2e6;
                    }}
                    .footer {{
                        margin-top: 30px;
                        padding-top: 20px;
                        border-top: 1px solid #dee2e6;
                        font-size: 14px;
                        color: #6c757d;
                    }}
                </style>
            </head>
            <body>
                <div class="header">
                    <h1>Interview Results</h1>
                    <p>Dear {user_name},</p>
                </div>
                
                <div class="content">
                    <div class="result-card">
                        <h2>Your Interview Results</h2>
                        <p>Thank you for participating in our comprehensive interview process. Here are your results:</p>
                        
                        {self._get_round2_details(round2_status) if round2_status else ""}
                        
                        <div class="round-details">
                            <h3>Round 3 - HR Interview</h3>
                            <p><span class="status-{hr_interview_status}">{status_text}</span></p>
                            <div class="performance-level">
                                Performance Level: {performance_level}
                            </div>
                            <p><strong>Average Score:</strong> {average_score}/10</p>
                            <p><strong>Questions Evaluated:</strong> {total_questions}</p>
                        </div>
                        
                        <div class="score-breakdown">
                            <div class="score-item">
                                <strong>Excellent Answers</strong><br>
                                {detailed_scores.get('excellent_answers', 0)}
                            </div>
                            <div class="score-item">
                                <strong>Good Answers</strong><br>
                                {detailed_scores.get('good_answers', 0)}
                            </div>
                            <div class="score-item">
                                <strong>Fair Answers</strong><br>
                                {detailed_scores.get('fair_answers', 0)}
                            </div>
                            <div class="score-item">
                                <strong>Poor Answers</strong><br>
                                {detailed_scores.get('poor_answers', 0)}
                            </div>
                        </div>
                        
                        <div class="overall-result overall-{overall_result}">
                            {overall_message}
                        </div>
                    </div>
                    
                    {self._get_next_steps_message(overall_result)}
                    
                    <div class="footer">
                        <p><strong>Best regards,</strong><br>
                        The Interview Team</p>
                        <p><em>This is an automated message. Please do not reply to this email.</em></p>
                    </div>
                </div>
            </body>
            </html>
            """
            
            # Create message
            msg = MIMEMultipart('alternative')
            msg['Subject'] = subject
            msg['From'] = self.sender_email
            msg['To'] = user_email
            
            # Attach HTML content
            html_part = MIMEText(html_content, 'html')
            msg.attach(html_part)
            
            # Send email
            with smtplib.SMTP(self.smtp_server, self.smtp_port) as server:
                server.starttls()
                server.login(self.smtp_username, self.smtp_password)
                server.send_message(msg)
            
            logger.info(f"HR interview results email sent successfully to {user_email}")
            return True
            
        except Exception as e:
            logger.error(f"Failed to send HR interview results email to {user_email}: {str(e)}")
            return False

    def _get_round2_details(self, round2_status: str) -> str:
        """Get Round 2 details if available"""
        if not round2_status:
            return ""
        
        status_text = "✅ PASSED" if round2_status == "pass" else "❌ DID NOT PASS"
        status_class = "status-pass" if round2_status == "pass" else "status-fail"
        
        return f"""
        <div class="round-details">
            <h3>Round 2 - Technical Interview</h3>
            <p><span class="{status_class}">{status_text}</span></p>
            <p>You have completed the technical interview round of our interview process.</p>
        </div>
        """

    def _get_next_steps_message(self, overall_result: str) -> str:
        """Get next steps message based on overall result"""
        if overall_result == "pass":
            return """
            <div class="result-card">
                <h3>Next Steps</h3>
                <p>We are excited to move forward with your application! You will receive additional information about the next steps in the hiring process within the next few business days.</p>
                <p>If you have any questions, please don't hesitate to reach out to our team.</p>
            </div>
            """
        else:
            return """
            <div class="result-card">
                <h3>Next Steps</h3>
                <p>While you were not selected for this position, we appreciate your interest in our company and the time you invested in our interview process.</p>
                <p>We encourage you to apply for future opportunities that match your skills and experience.</p>
            </div>
            """

# Create a singleton instance
email_service = HREmailService() 