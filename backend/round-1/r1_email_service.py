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

class EmailService:
    def __init__(self):
        self.smtp_server = os.getenv("EMAIL_HOST", "smtp.gmail.com")
        self.smtp_port = int(os.getenv("EMAIL_PORT", "587"))
        self.smtp_username = os.getenv("EMAIL_USER")
        self.smtp_password = os.getenv("EMAIL_PASS")
        self.sender_email = os.getenv("EMAIL_USER")  # Use EMAIL_USER as sender email too
        
        if not all([self.smtp_username, self.smtp_password]):
            logger.warning("Email service not fully configured. Set EMAIL_USER and EMAIL_PASS environment variables.")
    
    def send_round2_assignment_email(self, user_email: str, user_name: str, slot_date: str, slot_time: str, slot_id: str) -> bool:
        """
        Send email notification to user about their Round 2 slot assignment
        
        Args:
            user_email: User's email address
            user_name: User's full name
            slot_date: Date of the slot (YYYY-MM-DD)
            slot_time: Time of the slot (HH:MM:SS)
            slot_id: Slot identifier
            
        Returns:
            bool: True if email sent successfully, False otherwise
        """
        try:
            if not all([self.smtp_username, self.smtp_password]):
                logger.error("Email service not configured. Cannot send email.")
                return False
            
            # Format the date and time for display
            try:
                date_obj = datetime.strptime(slot_date, "%Y-%m-%d")
                time_obj = datetime.strptime(slot_time, "%H:%M:%S")
                formatted_date = date_obj.strftime("%B %d, %Y")
                formatted_time = time_obj.strftime("%I:%M %p")
            except ValueError as e:
                logger.error(f"Error formatting date/time: {e}")
                formatted_date = slot_date
                formatted_time = slot_time
            
            # Create email content
            subject = "🎉 Congratulations! You've Passed Round 1 - Round 2 Slot Assigned"
            
            html_content = f"""
            <!DOCTYPE html>
            <html>
            <head>
                <meta charset="UTF-8">
                <meta name="viewport" content="width=device-width, initial-scale=1.0">
                <title>Round 2 Slot Assignment</title>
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
                        background: linear-gradient(135deg, #667eea 0%, #764ba2 100%);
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
                    .slot-info {{
                        background: white;
                        border: 2px solid #667eea;
                        border-radius: 8px;
                        padding: 20px;
                        margin: 20px 0;
                        text-align: center;
                    }}
                    .slot-details {{
                        font-size: 18px;
                        font-weight: bold;
                        color: #667eea;
                        margin: 10px 0;
                    }}
                    .important {{
                        background: #fff3cd;
                        border: 1px solid #ffeaa7;
                        border-radius: 5px;
                        padding: 15px;
                        margin: 20px 0;
                    }}
                    .footer {{
                        text-align: center;
                        margin-top: 30px;
                        color: #666;
                        font-size: 14px;
                    }}
                    .button {{
                        display: inline-block;
                        background: #667eea;
                        color: white;
                        padding: 12px 24px;
                        text-decoration: none;
                        border-radius: 5px;
                        margin: 10px 5px;
                    }}
                </style>
            </head>
            <body>
                <div class="header">
                    <h1>🎉 Congratulations!</h1>
                    <h2>You've Successfully Passed Round 1</h2>
                </div>
                
                <div class="content">
                    <p>Dear <strong>{user_name}</strong>,</p>
                    
                    <p>We are delighted to inform you that you have successfully passed <strong>Round 1</strong> of the examination process! Your performance in the aptitude, technical, and coding sections has qualified you to proceed to the next round.</p>
                    
                    <div class="slot-info">
                        <h3>📅 Your Round 2 Slot Assignment</h3>
                        <div class="slot-details">
                            <div>📆 Date: {formatted_date}</div>
                            <div>⏰ Time: {formatted_time}</div>
                            <div>🆔 Slot ID: {slot_id}</div>
                        </div>
                    </div>
                    
                    <div class="important">
                        <h4>⚠️ Important Information:</h4>
                        <ul>
                            <li>Please arrive 15 minutes before your scheduled time</li>
                            <li>Bring a valid government-issued ID for verification</li>
                            <li>Ensure you have a stable internet connection</li>
                            <li>Find a quiet environment for the interview</li>
                            <li>Have your camera and microphone ready</li>
                        </ul>
                    </div>
                    
                    <p><strong>Round 2</strong> will consist of a technical interview where you'll be asked to:</p>
                    <ul>
                        <li>Solve technical problems in real-time</li>
                        <li>Discuss your previous projects and experience</li>
                        <li>Answer questions about your technical skills</li>
                        <li>Demonstrate your problem-solving abilities</li>
                    </ul>
                    
                    <p>If you need to reschedule your slot or have any questions, please contact us immediately at <a href="mailto:support@proctorlockexam.com">support@proctorlockexam.com</a>.</p>
                    
                    <p>We wish you the best of luck for Round 2!</p>
                    
                    <p>Best regards,<br>
                    <strong>The ProctorLock Exam Team</strong></p>
                </div>
                
                <div class="footer">
                    <p>This is an automated message. Please do not reply to this email.</p>
                    <p>© 2024 ProctorLock Exam. All rights reserved.</p>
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
            
            logger.info(f"Round 2 assignment email sent successfully to {user_email}")
            return True
            
        except Exception as e:
            logger.error(f"Error sending Round 2 assignment email to {user_email}: {str(e)}")
            return False
    
    def send_round1_failed_email(self, user_email: str, user_name: str) -> bool:
        """
        Send email notification to user about failing Round 1
        
        Args:
            user_email: User's email address
            user_name: User's full name
            
        Returns:
            bool: True if email sent successfully, False otherwise
        """
        try:
            if not all([self.smtp_username, self.smtp_password]):
                logger.error("Email service not configured. Cannot send email.")
                return False
            
            subject = "Round 1 Results - Next Steps"
            
            html_content = f"""
            <!DOCTYPE html>
            <html>
            <head>
                <meta charset="UTF-8">
                <meta name="viewport" content="width=device-width, initial-scale=1.0">
                <title>Round 1 Results</title>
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
                        background: #f8f9fa;
                        padding: 30px;
                        text-align: center;
                        border-radius: 10px 10px 0 0;
                    }}
                    .content {{
                        background: #f9f9f9;
                        padding: 30px;
                        border-radius: 0 0 10px 10px;
                    }}
                    .footer {{
                        text-align: center;
                        margin-top: 30px;
                        color: #666;
                        font-size: 14px;
                    }}
                </style>
            </head>
            <body>
                <div class="header">
                    <h1>Round 1 Results</h1>
                </div>
                
                <div class="content">
                    <p>Dear <strong>{user_name}</strong>,</p>
                    
                    <p>Thank you for participating in Round 1 of our examination process. We have completed the evaluation of your performance.</p>
                    
                    <p>Unfortunately, you did not meet the minimum requirements to proceed to Round 2 at this time. However, we encourage you to:</p>
                    
                    <ul>
                        <li>Review the areas where you may need improvement</li>
                        <li>Practice coding problems and technical concepts</li>
                        <li>Consider applying for future opportunities</li>
                    </ul>
                    
                    <p>We appreciate your interest in our organization and wish you the best in your future endeavors.</p>
                    
                    <p>Best regards,<br>
                    <strong>The ProctorLock Exam Team</strong></p>
                </div>
                
                <div class="footer">
                    <p>This is an automated message. Please do not reply to this email.</p>
                    <p>© 2024 ProctorLock Exam. All rights reserved.</p>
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
            
            logger.info(f"Round 1 failed email sent successfully to {user_email}")
            return True
            
        except Exception as e:
            logger.error(f"Error sending Round 1 failed email to {user_email}: {str(e)}")
            return False

    def send_coding_results_email(self, user_email: str, user_name: str, coding_status: str, user_id: str) -> bool:
        """
        Send email notification to user about their coding evaluation results
        
        Args:
            user_email: User's email address
            user_name: User's full name
            coding_status: The coding evaluation status ("pass" or "fail")
            user_id: User ID for reference
            
        Returns:
            bool: True if email sent successfully, False otherwise
        """
        try:
            if not all([self.smtp_username, self.smtp_password]):
                logger.error("Email service not configured. Cannot send email.")
                return False
            
            # Determine email content based on status
            if coding_status == "pass":
                subject = "✅ Coding Evaluation Results - Passed!"
                status_message = "Congratulations! You have successfully passed the coding evaluation."
                status_color = "#28a745"
                next_steps = """
                <p>Your coding skills have been verified. You can now proceed with the next steps in your evaluation process.</p>
                """
            else:
                subject = "❌ Coding Evaluation Results - Needs Improvement"
                status_message = "Your coding evaluation requires improvement."
                status_color = "#dc3545"
                next_steps = """
                <p>We recommend reviewing your coding approach and practicing additional problems to improve your skills.</p>
                """
            
            html_content = f"""
            <!DOCTYPE html>
            <html>
            <head>
                <meta charset="UTF-8">
                <meta name="viewport" content="width=device-width, initial-scale=1.0">
                <title>Coding Evaluation Results</title>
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
                        background: linear-gradient(135deg, #667eea 0%, #764ba2 100%);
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
                    .status-box {{
                        background: white;
                        border: 2px solid {status_color};
                        border-radius: 8px;
                        padding: 20px;
                        margin: 20px 0;
                        text-align: center;
                    }}
                    .status-text {{
                        font-size: 18px;
                        font-weight: bold;
                        color: {status_color};
                        margin: 10px 0;
                    }}
                    .footer {{
                        text-align: center;
                        margin-top: 30px;
                        color: #666;
                        font-size: 14px;
                    }}
                </style>
            </head>
            <body>
                <div class="header">
                    <h1>📝 Coding Evaluation Results</h1>
                </div>
                
                <div class="content">
                    <p>Dear <strong>{user_name}</strong>,</p>
                    
                    <p>Your coding evaluation has been completed. Here are your results:</p>
                    
                    <div class="status-box">
                        <div class="status-text">{status_message}</div>
                        <p><strong>Status:</strong> {coding_status.upper()}</p>
                    </div>
                    
                    {next_steps}
                    
                    <p>If you have any questions about your results, please don't hesitate to contact our support team.</p>
                    
                    <p>Best regards,<br>
                    <strong>The ProctorLock Exam Team</strong></p>
                </div>
                
                <div class="footer">
                    <p>This is an automated message. Please do not reply to this email.</p>
                    <p>© 2024 ProctorLock Exam. All rights reserved.</p>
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
            
            logger.info(f"Coding results email sent successfully to {user_email}")
            return True
            
        except Exception as e:
            logger.error(f"Error sending coding results email to {user_email}: {str(e)}")
            return False

    def send_technical_results_email(self, user_email: str, user_name: str, technical_status: str, user_id: str) -> bool:
        """
        Send email notification to user about their technical evaluation results
        
        Args:
            user_email: User's email address
            user_name: User's full name
            technical_status: The technical evaluation status ("pass" or "fail")
            user_id: User ID for reference
            
        Returns:
            bool: True if email sent successfully, False otherwise
        """
        try:
            if not all([self.smtp_username, self.smtp_password]):
                logger.error("Email service not configured. Cannot send email.")
                return False
            
            # Determine email content based on status
            if technical_status == "pass":
                subject = "✅ Technical Evaluation Results - Passed!"
                status_message = "Congratulations! You have successfully passed the technical evaluation."
                status_color = "#28a745"
                next_steps = """
                <p>Your technical knowledge has been verified. You can now proceed with the next steps in your evaluation process.</p>
                """
            else:
                subject = "❌ Technical Evaluation Results - Needs Improvement"
                status_message = "Your technical evaluation requires improvement."
                status_color = "#dc3545"
                next_steps = """
                <p>We recommend reviewing technical concepts and practicing additional questions to improve your knowledge.</p>
                """
            
            html_content = f"""
            <!DOCTYPE html>
            <html>
            <head>
                <meta charset="UTF-8">
                <meta name="viewport" content="width=device-width, initial-scale=1.0">
                <title>Technical Evaluation Results</title>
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
                        background: linear-gradient(135deg, #667eea 0%, #764ba2 100%);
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
                    .status-box {{
                        background: white;
                        border: 2px solid {status_color};
                        border-radius: 8px;
                        padding: 20px;
                        margin: 20px 0;
                        text-align: center;
                    }}
                    .status-text {{
                        font-size: 18px;
                        font-weight: bold;
                        color: {status_color};
                        margin: 10px 0;
                    }}
                    .footer {{
                        text-align: center;
                        margin-top: 30px;
                        color: #666;
                        font-size: 14px;
                    }}
                </style>
            </head>
            <body>
                <div class="header">
                    <h1>🔧 Technical Evaluation Results</h1>
                </div>
                
                <div class="content">
                    <p>Dear <strong>{user_name}</strong>,</p>
                    
                    <p>Your technical evaluation has been completed. Here are your results:</p>
                    
                    <div class="status-box">
                        <div class="status-text">{status_message}</div>
                        <p><strong>Status:</strong> {technical_status.upper()}</p>
                    </div>
                    
                    {next_steps}
                    
                    <p>If you have any questions about your results, please don't hesitate to contact our support team.</p>
                    
                    <p>Best regards,<br>
                    <strong>The ProctorLock Exam Team</strong></p>
                </div>
                
                <div class="footer">
                    <p>This is an automated message. Please do not reply to this email.</p>
                    <p>© 2024 ProctorLock Exam. All rights reserved.</p>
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
            
            logger.info(f"Technical results email sent successfully to {user_email}")
            return True
            
        except Exception as e:
            logger.error(f"Error sending technical results email to {user_email}: {str(e)}")
            return False

    def send_aptitude_results_email(self, user_email: str, user_name: str, aptitude_status: str, user_id: str) -> bool:
        """
        Send email notification to user about their aptitude evaluation results
        
        Args:
            user_email: User's email address
            user_name: User's full name
            aptitude_status: The aptitude evaluation status ("pass" or "fail")
            user_id: User ID for reference
            
        Returns:
            bool: True if email sent successfully, False otherwise
        """
        try:
            if not all([self.smtp_username, self.smtp_password]):
                logger.error("Email service not configured. Cannot send email.")
                return False
            
            # Determine email content based on status
            if aptitude_status == "pass":
                subject = "✅ Aptitude Evaluation Results - Passed!"
                status_message = "Congratulations! You have successfully passed the aptitude evaluation."
                status_color = "#28a745"
                next_steps = """
                <p>Your aptitude skills have been verified. You can now proceed with the next steps in your evaluation process.</p>
                """
            else:
                subject = "❌ Aptitude Evaluation Results - Needs Improvement"
                status_message = "Your aptitude evaluation requires improvement."
                status_color = "#dc3545"
                next_steps = """
                <p>We recommend practicing aptitude questions and improving your problem-solving skills.</p>
                """
            
            html_content = f"""
            <!DOCTYPE html>
            <html>
            <head>
                <meta charset="UTF-8">
                <meta name="viewport" content="width=device-width, initial-scale=1.0">
                <title>Aptitude Evaluation Results</title>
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
                        background: linear-gradient(135deg, #667eea 0%, #764ba2 100%);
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
                    .status-box {{
                        background: white;
                        border: 2px solid {status_color};
                        border-radius: 8px;
                        padding: 20px;
                        margin: 20px 0;
                        text-align: center;
                    }}
                    .status-text {{
                        font-size: 18px;
                        font-weight: bold;
                        color: {status_color};
                        margin: 10px 0;
                    }}
                    .footer {{
                        text-align: center;
                        margin-top: 30px;
                        color: #666;
                        font-size: 14px;
                    }}
                </style>
            </head>
            <body>
                <div class="header">
                    <h1>🧠 Aptitude Evaluation Results</h1>
                </div>
                
                <div class="content">
                    <p>Dear <strong>{user_name}</strong>,</p>
                    
                    <p>Your aptitude evaluation has been completed. Here are your results:</p>
                    
                    <div class="status-box">
                        <div class="status-text">{status_message}</div>
                        <p><strong>Status:</strong> {aptitude_status.upper()}</p>
                    </div>
                    
                    {next_steps}
                    
                    <p>If you have any questions about your results, please don't hesitate to contact our support team.</p>
                    
                    <p>Best regards,<br>
                    <strong>The ProctorLock Exam Team</strong></p>
                </div>
                
                <div class="footer">
                    <p>This is an automated message. Please do not reply to this email.</p>
                    <p>© 2024 ProctorLock Exam. All rights reserved.</p>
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
            
            logger.info(f"Aptitude results email sent successfully to {user_email}")
            return True
            
        except Exception as e:
            logger.error(f"Error sending aptitude results email to {user_email}: {str(e)}")
            return False

# Create a global instance
email_service = EmailService() 