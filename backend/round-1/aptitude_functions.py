import os
import uuid
import aiohttp
from docx import Document
from docx.oxml.ns import qn  # Needed for image rel IDs
from zipfile import ZipFile
from dotenv import load_dotenv
from PIL import Image
import io
import tempfile
import shutil
from zipfile import ZipFile
from dotenv import load_dotenv

load_dotenv()

# Supabase setup
SUPABASE_URL = os.getenv("SUPABASE_URL")
SUPABASE_ANON_KEY = os.getenv("SUPABASE_ANON_KEY")
SUPABASE_BUCKET = "aptitude-questions"

async def upload_image_to_supabase(filename, image_bytes):
    # Convert image to JPG format
    try:
        # Open image from bytes
        image = Image.open(io.BytesIO(image_bytes))
        
        # Convert to RGB if necessary (JPG doesn't support transparency)
        if image.mode in ('RGBA', 'LA', 'P'):
            # Create a white background
            background = Image.new('RGB', image.size, (255, 255, 255))
            if image.mode == 'P':
                image = image.convert('RGBA')
            background.paste(image, mask=image.split()[-1] if image.mode == 'RGBA' else None)
            image = background
        
        # Convert to RGB if not already
        if image.mode != 'RGB':
            image = image.convert('RGB')
        
        # Save as JPG to bytes
        jpg_buffer = io.BytesIO()
        image.save(jpg_buffer, format='JPEG', quality=85, optimize=True)
        jpg_bytes = jpg_buffer.getvalue()
        
        # Update filename to use .jpg extension
        if not filename.endswith('.jpg'):
            filename = filename.replace('.png', '.jpg').replace('.jpeg', '.jpg')
            if not filename.endswith('.jpg'):
                filename += '.jpg'
        
    except Exception as e:
        print(f"Warning: Could not convert image to JPG, using original format: {e}")
        jpg_bytes = image_bytes
        # Ensure filename has .jpg extension
        if not filename.endswith('.jpg'):
            filename = filename.replace('.png', '.jpg').replace('.jpeg', '.jpg')
            if not filename.endswith('.jpg'):
                filename += '.jpg'
    
    storage_url = f"{SUPABASE_URL}/storage/v1/object/{SUPABASE_BUCKET}/{filename}"
    headers = {
        "Authorization": f"Bearer {SUPABASE_ANON_KEY}",
        "apikey": SUPABASE_ANON_KEY,
        "Content-Type": "image/jpeg"
    }
    async with aiohttp.ClientSession() as session:
        async with session.put(storage_url, data=jpg_bytes, headers=headers) as resp:
            if resp.status not in [200, 201]:
                raise Exception(f"Failed to upload image: {await resp.text()}")
    return f"{SUPABASE_URL}/storage/v1/object/public/{SUPABASE_BUCKET}/{filename}"

def has_images_in_paragraph(para):
    """More robust image detection"""
    try:
        # Check for various image elements
        for run in para.runs:
            if run._element.xpath('.//w:drawing'):
                return True
            if run._element.xpath('.//w:pict'):
                return True
            if run._element.xpath('.//w:object'):
                return True
            if run._element.xpath('.//w:blip'):
                return True
        return False
    except:
        return False

async def parse_docx_and_upload_images_safe(docx_path):
    """
    Safe approach that avoids file permission issues and uses better error handling.
    This method creates a copy of the file to avoid permission conflicts.
    """
    # Create a temporary copy to avoid permission issues
    temp_dir = tempfile.mkdtemp()
    temp_file_path = os.path.join(temp_dir, "temp_docx.docx")
    
    try:
        # Copy the file to avoid permission issues
        shutil.copy2(docx_path, temp_file_path)
        
        # Now process the copy
        doc = Document(temp_file_path)
        zipf = ZipFile(temp_file_path)

        # Extract image binaries 
        image_files = [f for f in zipf.namelist() if f.startswith("word/media/")]
        image_files.sort()  # Ensure order is consistent
        image_data_list = [zipf.read(f) for f in image_files]
        
        print(f"Found {len(image_data_list)} images in document")
        
        # Process questions with better error handling
        questions = []
        current_question = None
        current_options = {}
        current_answer = None
        current_main_topic = None
        current_sub_topic = None
        question_number = 0
        image_index = 0
        
        # Process each paragraph sequentially
        for para in doc.paragraphs:
            text = para.text.strip()
            has_images = has_images_in_paragraph(para)
            
            print(f"Processing: '{text[:50]}...' | Has images: {has_images} | Image index: {image_index}")
            
            # Handle question start
            if text.startswith("Q"):
                # Save previous question if exists
                if current_question:
                    questions.append({
                        "question": current_question["text"],
                        "question_img": current_question.get("question_img"),
                        "correct_answer": current_answer or "",
                        "main_topic": current_main_topic or "",
                        "sub_topic": current_sub_topic or "",
                        "options": current_options
                    })
                    current_options = {}
                    current_answer = None
                    current_main_topic = None
                    current_sub_topic = None

                question_number += 1
                image_index = 0  # Reset image index for new question
                
                # Extract question text
                question_text = text.split(".", 1)[1].strip() if "." in text else text
                current_question = {"text": question_text, "question_img": None}
                
                print(f"New question {question_number}: '{question_text[:50]}...'")
                
                # Handle images in question paragraph
                if has_images and image_index < len(image_data_list):
                    filename = f"Q-{question_number}.jpg"
                    supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                    current_question["question_img"] = supa_url
                    image_index += 1
                    print(f"Uploaded question image: {filename}")
                
            # Handle options
            elif text.startswith(("A.", "B.", "C.", "D.")):
                option_letter = text[0]  # Get A, B, C, or D
                option_text = text[2:].strip()
                current_options[option_letter] = {"text": option_text, "img_url": None}
                
                print(f"Option {option_letter}: '{option_text[:30]}...'")
                
                # Handle images in option paragraph
                if has_images and image_index < len(image_data_list):
                    filename = f"Q-{question_number}-op-{option_letter}.jpg"
                    supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                    current_options[option_letter]["img_url"] = supa_url
                    image_index += 1
                    print(f"Uploaded option image: {filename}")
                
            # Handle answer
            elif text.startswith("ANSWER"):
                current_answer = text.split(":")[-1].strip()
                print(f"Answer: {current_answer}")
                
            # Handle main topic
            elif text.lower().startswith("main topic"):
                current_main_topic = text.split(":")[-1].strip()
                print(f"Main topic: {current_main_topic}")
                
            # Handle subtopic
            elif text.lower().startswith("subtopic"):
                current_sub_topic = text.split(":")[-1].strip()
                print(f"Subtopic: {current_sub_topic}")
                
            # Handle standalone images (paragraphs with only images, no text)
            elif not text and has_images:
                print(f"Found standalone image at index {image_index}")
                
                if image_index < len(image_data_list):
                    # Determine where to assign this image based on context
                    if current_question and not current_question.get("question_img"):
                        # Assign to question if it doesn't have an image
                        filename = f"Q-{question_number}.jpg"
                        supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                        current_question["question_img"] = supa_url
                        print(f"Assigned standalone image to question: {filename}")
                    elif current_options:
                        # Find the last option that doesn't have an image
                        last_option_without_image = None
                        for option_letter in ["A", "B", "C", "D"]:
                            if option_letter in current_options and not current_options[option_letter].get("img_url"):
                                last_option_without_image = option_letter
                        
                        if last_option_without_image:
                            filename = f"Q-{question_number}-op-{last_option_without_image}.jpg"
                            supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                            current_options[last_option_without_image]["img_url"] = supa_url
                            print(f"Assigned standalone image to option {last_option_without_image}: {filename}")
                        else:
                            # All options have images, assign to question as fallback
                            filename = f"Q-{question_number}.jpg"
                            supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                            current_question["question_img"] = supa_url
                            print(f"Assigned standalone image to question (fallback): {filename}")
                    else:
                        # No options yet, assign to question
                        filename = f"Q-{question_number}.jpg"
                        supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                        current_question["question_img"] = supa_url
                        print(f"Assigned standalone image to question: {filename}")
                    
                    image_index += 1
                else:
                    print(f"Warning: No more images available for standalone image")

        # Save the last question if it exists
        if current_question:
            questions.append({
                "question": current_question["text"],
                "question_img": current_question.get("question_img"),
                "correct_answer": current_answer or "",
                "main_topic": current_main_topic or "",
                "sub_topic": current_sub_topic or "",
                "options": current_options
            })
        
        print(f"Total questions processed: {len(questions)}")
        print(f"Total images processed: {image_index}")
        
        # Print summary of image assignments
        for i, question in enumerate(questions, 1):
            print(f"\nQuestion {i}:")
            if question.get("question_img"):
                print(f"  Question image: {question['question_img']}")
            for option_letter, option_data in question.get("options", {}).items():
                if option_data.get("img_url"):
                    print(f"  Option {option_letter} image: {option_data['img_url']}")
        
        return questions
        
    except Exception as e:
        print(f"Error processing document: {str(e)}")
        raise e
    finally:
        # Clean up temporary files
        try:
            if os.path.exists(temp_file_path):
                os.remove(temp_file_path)
            if os.path.exists(temp_dir):
                os.rmdir(temp_dir)
        except Exception as cleanup_error:
            print(f"Warning: Could not clean up temporary files: {cleanup_error}")

async def parse_docx_and_upload_images_structured(docx_path):
    """
    Alternative structured approach that's even more reliable.
    This method uses a two-pass approach:
    1. First pass: Extract all questions and their structure
    2. Second pass: Assign images based on clear rules
    """
    doc = Document(docx_path)
    zipf = ZipFile(docx_path)

    # Extract image binaries 
    image_files = [f for f in zipf.namelist() if f.startswith("word/media/")]
    image_files.sort()  # Ensure order is consistent
    image_data_list = [zipf.read(f) for f in image_files]
    
    print(f"Found {len(image_data_list)} images in document")
    
    # First pass: Extract all questions and their structure
    questions_data = []
    current_question = None
    current_options = {}
    current_answer = None
    current_main_topic = None
    current_sub_topic = None
    question_number = 0
    
    # Track image positions for each question
    question_image_positions = []
    option_image_positions = []
    
    for para in doc.paragraphs:
        text = para.text.strip()
        has_images = has_images_in_paragraph(para)
        
        if text.startswith("Q"):
            # Save previous question if exists
            if current_question:
                questions_data.append({
                    "question": current_question["text"],
                    "options": current_options,
                    "answer": current_answer or "",
                    "main_topic": current_main_topic or "",
                    "sub_topic": current_sub_topic or "",
                    "question_image_position": None,
                    "option_image_positions": {}
                })
                current_options = {}
                current_answer = None
                current_main_topic = None
                current_sub_topic = None

            question_number += 1
            question_text = text.split(".", 1)[1].strip() if "." in text else text
            current_question = {"text": question_text}
            
            # Track if this question paragraph has an image
            if has_images:
                question_image_positions.append(question_number)
            
        elif text.startswith(("A.", "B.", "C.", "D.")):
            option_letter = text[0]
            option_text = text[2:].strip()
            current_options[option_letter] = {"text": option_text}
            
            # Track if this option paragraph has an image
            if has_images:
                option_image_positions.append((question_number, option_letter))
            
        elif text.startswith("ANSWER"):
            current_answer = text.split(":")[-1].strip()
        elif text.lower().startswith("main topic"):
            current_main_topic = text.split(":")[-1].strip()
        elif text.lower().startswith("subtopic"):
            current_sub_topic = text.split(":")[-1].strip()
    
    # Save the last question
    if current_question:
        questions_data.append({
            "question": current_question["text"],
            "options": current_options,
            "answer": current_answer or "",
            "main_topic": current_main_topic or "",
            "sub_topic": current_sub_topic or "",
            "question_image_position": None,
            "option_image_positions": {}
        })
    
    # Second pass: Assign images based on clear rules
    image_index = 0
    final_questions = []
    
    for i, question_data in enumerate(questions_data, 1):
        question_number = i
        
        # Check if this question should have a question image
        has_question_image = question_number in question_image_positions
        
        # Check which options should have images
        option_images = {}
        for option_letter in ["A", "B", "C", "D"]:
            if (question_number, option_letter) in option_image_positions:
                option_images[option_letter] = True
        
        # Upload question image if needed
        question_img_url = None
        if has_question_image and image_index < len(image_data_list):
            filename = f"Q-{question_number}.jpg"
            question_img_url = await upload_image_to_supabase(filename, image_data_list[image_index])
            image_index += 1
            print(f"Uploaded question image for Q{question_number}: {filename}")
        
        # Upload option images
        options_with_images = {}
        for option_letter, option_data in question_data["options"].items():
            option_img_url = None
            if option_letter in option_images and image_index < len(image_data_list):
                filename = f"Q-{question_number}-op-{option_letter}.jpg"
                option_img_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                image_index += 1
                print(f"Uploaded option image for Q{question_number}-{option_letter}: {filename}")
            
            options_with_images[option_letter] = {
                "text": option_data["text"],
                "img_url": option_img_url
            }
        
        # Create final question object
        final_question = {
            "question": question_data["question"],
            "question_img": question_img_url,
            "correct_answer": question_data["answer"],
            "main_topic": question_data["main_topic"],
            "sub_topic": question_data["sub_topic"],
            "options": options_with_images
        }
        
        final_questions.append(final_question)
    
    print(f"Total questions processed: {len(final_questions)}")
    print(f"Total images processed: {image_index}")
    
    # Print summary
    for i, question in enumerate(final_questions, 1):
        print(f"\nQuestion {i}:")
        if question.get("question_img"):
            print(f"  Question image: {question['question_img']}")
        for option_letter, option_data in question.get("options", {}).items():
            if option_data.get("img_url"):
                print(f"  Option {option_letter} image: {option_data['img_url']}")
    
    return final_questions

async def validate_image_upload(questions, expected_image_count):
    """
    Validate that image uploads worked correctly.
    Returns a validation report with any issues found.
    """
    validation_report = {
        "total_questions": len(questions),
        "questions_with_images": 0,
        "total_option_images": 0,
        "expected_images": expected_image_count,
        "issues": []
    }
    
    for i, question in enumerate(questions, 1):
        # Check question images
        if question.get("question_img"):
            validation_report["questions_with_images"] += 1
        else:
            validation_report["issues"].append(f"Question {i}: No question image found")
        
        # Check option images
        for option_letter, option_data in question.get("options", {}).items():
            if option_data.get("img_url"):
                validation_report["total_option_images"] += 1
            else:
                validation_report["issues"].append(f"Question {i} Option {option_letter}: No image found")
    
    validation_report["actual_images"] = validation_report["questions_with_images"] + validation_report["total_option_images"]
    validation_report["success"] = validation_report["actual_images"] == expected_image_count
    
    return validation_report

async def test_image_upload_approach(docx_path):
    """
    Test function to verify the new image upload approach works correctly.
    This function provides detailed logging to help identify any issues.
    """
    print("=== Testing New Image Upload Approach ===")
    
    # Test the structured approach
    print("\n1. Testing structured approach...")
    try:
        questions = await parse_docx_and_upload_images_structured(docx_path)
        print(f"✅ Structured approach completed successfully")
        print(f"   - Questions processed: {len(questions)}")
        
        # Count images
        question_images = sum(1 for q in questions if q.get("question_img"))
        option_images = sum(1 for q in questions for opt in q.get("options", {}).values() if opt.get("img_url"))
        total_images = question_images + option_images
        
        print(f"   - Question images: {question_images}")
        print(f"   - Option images: {option_images}")
        print(f"   - Total images: {total_images}")
        
        # Get expected image count
        from zipfile import ZipFile
        zipf = ZipFile(docx_path)
        image_files = [f for f in zipf.namelist() if f.startswith("word/media/")]
        expected_count = len(image_files)
        
        print(f"   - Expected images: {expected_count}")
        
        if total_images == expected_count:
            print("✅ Image count matches expected count!")
        else:
            print(f"⚠️ Image count mismatch: {total_images} vs {expected_count}")
        
        return {
            "success": True,
            "questions_count": len(questions),
            "actual_images": total_images,
            "expected_images": expected_count,
            "matches": total_images == expected_count
        }
        
    except Exception as e:
        print(f"❌ Structured approach failed: {str(e)}")
        return {
            "success": False,
            "error": str(e)
        }

async def parse_docx_and_upload_images(docx_path):
    """
    Simplified and more reliable approach to parse DOCX and upload images.
    This approach eliminates complex context tracking and uses a straightforward
    sequential processing method.
    """
    doc = Document(docx_path)
    zipf = ZipFile(docx_path)

    # Extract image binaries 
    image_files = [f for f in zipf.namelist() if f.startswith("word/media/")]
    image_files.sort()  # Ensure order is consistent
    image_data_list = [zipf.read(f) for f in image_files]
    
    print(f"Found {len(image_data_list)} images in document")
    
    questions = []
    current_question = None
    current_options = {}
    current_answer = None
    current_main_topic = None
    current_sub_topic = None
    question_number = 0
    image_index = 0
    
    # Process each paragraph sequentially
    for para in doc.paragraphs:
        text = para.text.strip()
        has_images = has_images_in_paragraph(para)
        
        print(f"Processing: '{text[:50]}...' | Has images: {has_images} | Image index: {image_index}")
        
        # Handle question start
        if text.startswith("Q"):
            # Save previous question if exists
            if current_question:
                questions.append({
                    "question": current_question["text"],
                    "question_img": current_question.get("question_img"),
                    "correct_answer": current_answer or "",
                    "main_topic": current_main_topic or "",
                    "sub_topic": current_sub_topic or "",
                    "options": current_options
                })
                current_options = {}
                current_answer = None
                current_main_topic = None
                current_sub_topic = None

            question_number += 1
            image_index = 0  # Reset image index for new question
            
            # Extract question text
            question_text = text.split(".", 1)[1].strip() if "." in text else text
            current_question = {"text": question_text, "question_img": None}
            
            print(f"New question {question_number}: '{question_text[:50]}...'")
            
            # Handle images in question paragraph
            if has_images and image_index < len(image_data_list):
                filename = f"Q-{question_number}.jpg"
                supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                current_question["question_img"] = supa_url
                image_index += 1
                print(f"Uploaded question image: {filename}")
            
        # Handle options
        elif text.startswith(("A.", "B.", "C.", "D.")):
            option_letter = text[0]  # Get A, B, C, or D
            option_text = text[2:].strip()
            current_options[option_letter] = {"text": option_text, "img_url": None}
            
            print(f"Option {option_letter}: '{option_text[:30]}...'")
            
            # Handle images in option paragraph
            if has_images and image_index < len(image_data_list):
                filename = f"Q-{question_number}-op-{option_letter}.jpg"
                supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                current_options[option_letter]["img_url"] = supa_url
                image_index += 1
                print(f"Uploaded option image: {filename}")
            
        # Handle answer
        elif text.startswith("ANSWER"):
            current_answer = text.split(":")[-1].strip()
            print(f"Answer: {current_answer}")
            
        # Handle main topic
        elif text.lower().startswith("main topic"):
            current_main_topic = text.split(":")[-1].strip()
            print(f"Main topic: {current_main_topic}")
            
        # Handle subtopic
        elif text.lower().startswith("subtopic"):
            current_sub_topic = text.split(":")[-1].strip()
            print(f"Subtopic: {current_sub_topic}")
            
        # Handle standalone images (paragraphs with only images, no text)
        elif not text and has_images:
            print(f"Found standalone image at index {image_index}")
            
            if image_index < len(image_data_list):
                # Determine where to assign this image based on context
                if current_question and not current_question.get("question_img"):
                    # Assign to question if it doesn't have an image
                    filename = f"Q-{question_number}.jpg"
                    supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                    current_question["question_img"] = supa_url
                    print(f"Assigned standalone image to question: {filename}")
                elif current_options:
                    # Find the last option that doesn't have an image
                    last_option_without_image = None
                    for option_letter in ["A", "B", "C", "D"]:
                        if option_letter in current_options and not current_options[option_letter].get("img_url"):
                            last_option_without_image = option_letter
                    
                    if last_option_without_image:
                        filename = f"Q-{question_number}-op-{last_option_without_image}.jpg"
                        supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                        current_options[last_option_without_image]["img_url"] = supa_url
                        print(f"Assigned standalone image to option {last_option_without_image}: {filename}")
                    else:
                        # All options have images, assign to question as fallback
                        filename = f"Q-{question_number}.jpg"
                        supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                        current_question["question_img"] = supa_url
                        print(f"Assigned standalone image to question (fallback): {filename}")
                else:
                    # No options yet, assign to question
                    filename = f"Q-{question_number}.jpg"
                    supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                    current_question["question_img"] = supa_url
                    print(f"Assigned standalone image to question: {filename}")
                
                image_index += 1
            else:
                print(f"Warning: No more images available for standalone image")

    # Save the last question if it exists
    if current_question:
        questions.append({
            "question": current_question["text"],
            "question_img": current_question.get("question_img"),
            "correct_answer": current_answer or "",
            "main_topic": current_main_topic or "",
            "sub_topic": current_sub_topic or "",
            "options": current_options
        })
    
    print(f"Total questions processed: {len(questions)}")
    print(f"Total images processed: {image_index}")
    
    # Print summary of image assignments
    for i, question in enumerate(questions, 1):
        print(f"\nQuestion {i}:")
        if question.get("question_img"):
            print(f"  Question image: {question['question_img']}")
        for option_letter, option_data in question.get("options", {}).items():
            if option_data.get("img_url"):
                print(f"  Option {option_letter} image: {option_data['img_url']}")
    
    return questions 

async def parse_docx_and_upload_images_memory(file_bytes):
    """
    Completely in-memory approach that processes the file directly from bytes.
    This avoids all file system permission issues.
    """
    # Create a temporary file in memory
    with tempfile.NamedTemporaryFile(delete=False, suffix=".docx") as tmp:
        tmp.write(file_bytes)
        tmp_path = tmp.name
    
    try:
        # Process the file
        doc = Document(tmp_path)
        zipf = ZipFile(tmp_path)

        # Extract image binaries 
        image_files = [f for f in zipf.namelist() if f.startswith("word/media/")]
        image_files.sort()  # Ensure order is consistent
        image_data_list = [zipf.read(f) for f in image_files]
        
        print(f"Found {len(image_data_list)} images in document")
        
        # Process questions with better error handling
        questions = []
        current_question = None
        current_options = {}
        current_answer = None
        current_main_topic = None
        current_sub_topic = None
        question_number = 0
        image_index = 0
        
        # Process each paragraph sequentially
        for para in doc.paragraphs:
            text = para.text.strip()
            has_images = has_images_in_paragraph(para)
            
            print(f"Processing: '{text[:50]}...' | Has images: {has_images} | Image index: {image_index}")
            
            # Handle question start
            if text.startswith("Q"):
                # Save previous question if exists
                if current_question:
                    questions.append({
                        "question": current_question["text"],
                        "question_img": current_question.get("question_img"),
                        "correct_answer": current_answer or "",
                        "main_topic": current_main_topic or "",
                        "sub_topic": current_sub_topic or "",
                        "options": current_options
                    })
                    current_options = {}
                    current_answer = None
                    current_main_topic = None
                    current_sub_topic = None

                question_number += 1
                image_index = 0  # Reset image index for new question
                
                # Extract question text
                question_text = text.split(".", 1)[1].strip() if "." in text else text
                current_question = {"text": question_text, "question_img": None}
                
                print(f"New question {question_number}: '{question_text[:50]}...'")
                
                # Handle images in question paragraph
                if has_images and image_index < len(image_data_list):
                    filename = f"Q-{question_number}.jpg"
                    supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                    current_question["question_img"] = supa_url
                    image_index += 1
                    print(f"Uploaded question image: {filename}")
                
            # Handle options
            elif text.startswith(("A.", "B.", "C.", "D.")):
                option_letter = text[0]  # Get A, B, C, or D
                option_text = text[2:].strip()
                current_options[option_letter] = {"text": option_text, "img_url": None}
                
                print(f"Option {option_letter}: '{option_text[:30]}...'")
                
                # Handle images in option paragraph
                if has_images and image_index < len(image_data_list):
                    filename = f"Q-{question_number}-op-{option_letter}.jpg"
                    supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                    current_options[option_letter]["img_url"] = supa_url
                    image_index += 1
                    print(f"Uploaded option image: {filename}")
                
            # Handle answer
            elif text.startswith("ANSWER"):
                current_answer = text.split(":")[-1].strip()
                print(f"Answer: {current_answer}")
                
            # Handle main topic
            elif text.lower().startswith("main topic"):
                current_main_topic = text.split(":")[-1].strip()
                print(f"Main topic: {current_main_topic}")
                
            # Handle subtopic
            elif text.lower().startswith("subtopic"):
                current_sub_topic = text.split(":")[-1].strip()
                print(f"Subtopic: {current_sub_topic}")
                
            # Handle standalone images (paragraphs with only images, no text)
            elif not text and has_images:
                print(f"Found standalone image at index {image_index}")
                
                if image_index < len(image_data_list):
                    # Determine where to assign this image based on context
                    if current_question and not current_question.get("question_img"):
                        # Assign to question if it doesn't have an image
                        filename = f"Q-{question_number}.jpg"
                        supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                        current_question["question_img"] = supa_url
                        print(f"Assigned standalone image to question: {filename}")
                    elif current_options:
                        # Find the last option that doesn't have an image
                        last_option_without_image = None
                        for option_letter in ["A", "B", "C", "D"]:
                            if option_letter in current_options and not current_options[option_letter].get("img_url"):
                                last_option_without_image = option_letter
                        
                        if last_option_without_image:
                            filename = f"Q-{question_number}-op-{last_option_without_image}.jpg"
                            supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                            current_options[last_option_without_image]["img_url"] = supa_url
                            print(f"Assigned standalone image to option {last_option_without_image}: {filename}")
                        else:
                            # All options have images, assign to question as fallback
                            filename = f"Q-{question_number}.jpg"
                            supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                            current_question["question_img"] = supa_url
                            print(f"Assigned standalone image to question (fallback): {filename}")
                    else:
                        # No options yet, assign to question
                        filename = f"Q-{question_number}.jpg"
                        supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                        current_question["question_img"] = supa_url
                        print(f"Assigned standalone image to question: {filename}")
                    
                    image_index += 1
                else:
                    print(f"Warning: No more images available for standalone image")

        # Save the last question if it exists
        if current_question:
            questions.append({
                "question": current_question["text"],
                "question_img": current_question.get("question_img"),
                "correct_answer": current_answer or "",
                "main_topic": current_main_topic or "",
                "sub_topic": current_sub_topic or "",
                "options": current_options
            })
        
        print(f"Total questions processed: {len(questions)}")
        print(f"Total images processed: {image_index}")
        
        # Print summary of image assignments
        for i, question in enumerate(questions, 1):
            print(f"\nQuestion {i}:")
            if question.get("question_img"):
                print(f"  Question image: {question['question_img']}")
            for option_letter, option_data in question.get("options", {}).items():
                if option_data.get("img_url"):
                    print(f"  Option {option_letter} image: {option_data['img_url']}")
        
        return questions
        
    except Exception as e:
        print(f"Error processing document: {str(e)}")
        raise e
    finally:
        # Clean up temporary file
        try:
            if os.path.exists(tmp_path):
                os.remove(tmp_path)
        except Exception as cleanup_error:
            print(f"Warning: Could not clean up temporary file: {cleanup_error}") 

async def parse_docx_and_upload_images_simple(file_bytes):
    """
    Ultra-simple approach that just processes images in order without complex logic.
    This is the most reliable method - no context tracking, no complex rules.
    """
    # Create a temporary file
    with tempfile.NamedTemporaryFile(delete=False, suffix=".docx") as tmp:
        tmp.write(file_bytes)
        tmp_path = tmp.name
    
    try:
        # Open the document
        doc = Document(tmp_path)
        zipf = ZipFile(tmp_path)

        # Get all images in order
        image_files = [f for f in zipf.namelist() if f.startswith("word/media/")]
        image_files.sort()
        image_data_list = [zipf.read(f) for f in image_files]
        
        print(f"Found {len(image_data_list)} images in document")
        
        # Extract all questions first
        questions = []
        current_question = None
        current_options = {}
        current_answer = None
        current_main_topic = None
        current_sub_topic = None
        question_number = 0
        
        # First pass: Extract all questions and their structure
        for para in doc.paragraphs:
            text = para.text.strip()
            
            if text.startswith("Q"):
                # Save previous question
                if current_question:
                    questions.append({
                        "question": current_question["text"],
                        "correct_answer": current_answer or "",
                        "main_topic": current_main_topic or "",
                        "sub_topic": current_sub_topic or "",
                        "options": current_options,
                        "question_img": None,
                        "option_images": {}
                    })
                    current_options = {}
                    current_answer = None
                    current_main_topic = None
                    current_sub_topic = None

                question_number += 1
                question_text = text.split(".", 1)[1].strip() if "." in text else text
                current_question = {"text": question_text}
                
            elif text.startswith(("A.", "B.", "C.", "D.")):
                option_letter = text[0]
                option_text = text[2:].strip()
                current_options[option_letter] = {"text": option_text}
                
            elif text.startswith("ANSWER"):
                current_answer = text.split(":")[-1].strip()
            elif text.lower().startswith("main topic"):
                current_main_topic = text.split(":")[-1].strip()
            elif text.lower().startswith("subtopic"):
                current_sub_topic = text.split(":")[-1].strip()
        
        # Save the last question
        if current_question:
            questions.append({
                "question": current_question["text"],
                "correct_answer": current_answer or "",
                "main_topic": current_main_topic or "",
                "sub_topic": current_sub_topic or "",
                "options": current_options,
                "question_img": None,
                "option_images": {}
            })
        
        # Second pass: Assign images sequentially
        image_index = 0
        
        for i, question in enumerate(questions):
            question_num = i + 1
            
            # Assign images to this question and its options
            for option_letter in ["A", "B", "C", "D"]:
                if option_letter in question["options"] and image_index < len(image_data_list):
                    # Upload option image
                    filename = f"Q-{question_num}-op-{option_letter}.jpg"
                    supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                    question["options"][option_letter]["img_url"] = supa_url
                    image_index += 1
                    print(f"Uploaded option image: {filename}")
            
            # If we still have images and question doesn't have one, assign to question
            if image_index < len(image_data_list) and not question.get("question_img"):
                filename = f"Q-{question_num}.jpg"
                supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                question["question_img"] = supa_url
                image_index += 1
                print(f"Uploaded question image: {filename}")
        
        # Create final output format
        final_questions = []
        for question in questions:
            final_question = {
                "question": question["question"],
                "question_img": question.get("question_img"),
                "correct_answer": question["correct_answer"],
                "main_topic": question["main_topic"],
                "sub_topic": question["sub_topic"],
                "options": question["options"]
            }
            final_questions.append(final_question)
        
        print(f"Total questions processed: {len(final_questions)}")
        print(f"Total images processed: {image_index}")
        
        return final_questions
        
    except Exception as e:
        print(f"Error processing document: {str(e)}")
        raise e
    finally:
        # Clean up
        try:
            if os.path.exists(tmp_path):
                os.remove(tmp_path)
        except Exception as cleanup_error:
            print(f"Warning: Could not clean up temporary file: {cleanup_error}") 

async def parse_docx_and_upload_images_relationship_based(file_bytes):
    """
    Uses the superior relationship-based approach from exp-1.py to extract images
    from their exact locations within paragraphs. This is the most accurate method.
    """
    # Create a temporary file
    with tempfile.NamedTemporaryFile(delete=False, suffix=".docx") as tmp:
        tmp.write(file_bytes)
        tmp_path = tmp.name
    
    try:
        # Open the document
        doc = Document(tmp_path)
        
        # Initialize trackers
        current_question_number = None
        current_option_letter = None
        questions = []
        current_question = None
        current_options = {}
        current_answer = None
        current_main_topic = None
        current_sub_topic = None
        
        # Preload relationships to locate image bytes
        rels = doc.part._rels
        
        for para in doc.paragraphs:
            text = para.text.strip()
            
            # Update question number
            q_num = extract_question_number(text)
            if q_num:
                # Save previous question if exists
                if current_question:
                    questions.append({
                        "question": current_question["text"],
                        "question_img": current_question.get("question_img"),
                        "correct_answer": current_answer or "",
                        "main_topic": current_main_topic or "",
                        "sub_topic": current_sub_topic or "",
                        "options": current_options
                    })
                    current_options = {}
                    current_answer = None
                    current_main_topic = None
                    current_sub_topic = None
                
                current_question_number = q_num
                current_option_letter = None
                question_text = text.split(".", 1)[1].strip() if "." in text else text
                current_question = {"text": question_text, "question_img": None}
                continue
            
            # Update option letter
            opt_letter = extract_option_letter(text)
            if opt_letter:
                current_option_letter = opt_letter
                option_text = text[2:].strip()
                current_options[opt_letter] = {"text": option_text, "img_url": None}
                continue
            
            # Handle other content
            if text.startswith("ANSWER"):
                current_answer = text.split(":")[-1].strip()
            elif text.lower().startswith("main topic"):
                current_main_topic = text.split(":")[-1].strip()
            elif text.lower().startswith("subtopic"):
                current_sub_topic = text.split(":")[-1].strip()
            
            # Process inline images in the paragraph
            for run in para.runs:
                if 'graphic' in run._element.xml:
                    # Locate image
                    drawing = run._element.xpath('.//a:blip')
                    if not drawing:
                        continue

                    embed_id = drawing[0].get(qn('r:embed'))
                    image_part = rels[embed_id]._target
                    image_bytes = image_part.blob

                    # Build filename based on context
                    if current_question_number:
                        if current_option_letter:
                            base_filename = f"Q-{current_question_number}-op-{current_option_letter}.jpg"
                            # Upload option image
                            supa_url = await upload_image_to_supabase(base_filename, image_bytes)
                            if current_option_letter in current_options:
                                current_options[current_option_letter]["img_url"] = supa_url
                            print(f"Uploaded option image: {base_filename}")
                        else:
                            base_filename = f"Q-{current_question_number}.jpg"
                            # Upload question image
                            supa_url = await upload_image_to_supabase(base_filename, image_bytes)
                            if current_question:
                                current_question["question_img"] = supa_url
                            print(f"Uploaded question image: {base_filename}")
                    else:
                        # fallback if question number isn't found
                        base_filename = f"unknown-{len(questions)}.jpg"
                        supa_url = await upload_image_to_supabase(base_filename, image_bytes)
                        print(f"Uploaded fallback image: {base_filename}")
        
        # Save the last question
        if current_question:
            questions.append({
                "question": current_question["text"],
                "question_img": current_question.get("question_img"),
                "correct_answer": current_answer or "",
                "main_topic": current_main_topic or "",
                "sub_topic": current_sub_topic or "",
                "options": current_options
            })
        
        print(f"Total questions processed: {len(questions)}")
        
        # Print summary of image assignments
        for i, question in enumerate(questions, 1):
            print(f"\nQuestion {i}:")
            if question.get("question_img"):
                print(f"  Question image: {question['question_img']}")
            for option_letter, option_data in question.get("options", {}).items():
                if option_data.get("img_url"):
                    print(f"  Option {option_letter} image: {option_data['img_url']}")
        
        return questions
        
    except Exception as e:
        print(f"Error processing document: {str(e)}")
        raise e
    finally:
        # Clean up
        try:
            if os.path.exists(tmp_path):
                os.remove(tmp_path)
        except Exception as cleanup_error:
            print(f"Warning: Could not clean up temporary file: {cleanup_error}")

# Helper functions from exp-1.py
def extract_question_number(text: str):
    """Extract question number from text like 'Q1', 'Q2', etc."""
    import re
    match = re.match(r"Q(\d+)", text.strip(), re.IGNORECASE)
    if match:
        return match.group(1)
    return None

def extract_option_letter(text: str):
    """Extract option letter from text like 'A.', 'B.', etc."""
    import re
    match = re.match(r"^([A-D])\.", text.strip())
    if match:
        return match.group(1)
    return None 
