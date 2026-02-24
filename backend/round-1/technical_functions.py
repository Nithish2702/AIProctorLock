import os
import uuid
import aiohttp
from docx import Document
from docx.oxml.ns import qn  # Needed for image rel IDs
from zipfile import ZipFile
from dotenv import load_dotenv
import tempfile
import re

load_dotenv()

# Supabase setup
SUPABASE_URL = os.getenv("SUPABASE_URL")
SUPABASE_ANON_KEY = os.getenv("SUPABASE_ANON_KEY")
SUPABASE_BUCKET = "technical-questions"

async def upload_image_to_supabase(filename, image_bytes):
    # Convert image to JPG format
    try:
        from PIL import Image
        import io
        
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
    match = re.match(r"Q(\d+)", text.strip(), re.IGNORECASE)
    if match:
        return match.group(1)
    return None

def extract_option_letter(text: str):
    """Extract option letter from text like 'A.', 'B.', etc."""
    match = re.match(r"^([A-D])\.", text.strip())
    if match:
        return match.group(1)
    return None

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

async def parse_docx_and_upload_images(docx_path):
    doc = Document(docx_path)
    zipf = ZipFile(docx_path)

    # Extract image binaries 
    image_files = [f for f in zipf.namelist() if f.startswith("word/media/")]
    image_files.sort()  # Ensure order is consistent
    image_data_list = [zipf.read(f) for f in image_files]
    
    # Track current image index for each question (resets per question)
    image_index = 0

    questions = []
    current_question = None
    current_options = {}
    current_answer = None
    current_main_topic = None
    current_sub_topic = None
    current_context = None  # 'question' or 'option'
    last_option_letter = None

    debug_logs = []  # For debugging
    
    for para in doc.paragraphs:
        text = para.text.strip()
        has_images = has_images_in_paragraph(para)
        
        debug_logs.append(f"Processing: '{text}' | Has images: {has_images} | Context: {current_context}")

        # Don't reset context too aggressively - preserve it for image assignment
        # Only reset context when we hit ANSWER, main topic, or sub topic
        if text.startswith(("ANSWER", "Main Topic", "main topic", "Sub Topic", "sub topic")):
            current_context = None

        if text.startswith("Q"):
            debug_logs.append(f"Starting new question: '{text}' | Questions so far: {len(questions)}")
            
            # Save previous question if exists
            if current_question:
                debug_logs.append(f"Saving previous question: {current_question['text'][:50]}...")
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

            # Reset image index for new question to allow image reuse across questions
            image_index = 0
            debug_logs.append(f"Reset image index to 0 for new question | Available images: {len(image_data_list)}")

            # Extract question text
            question_text = text.split(".", 1)[1].strip() if "." in text else text
            current_question = {"text": question_text, "question_img": None}
            current_context = "question"
            debug_logs.append(f"New question text: '{question_text}' | Context set to: {current_context}")

            # Handle images in question paragraph
            if has_images and image_index < len(image_data_list):
                filename = f"{uuid.uuid4()}.png"
                supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                current_question["question_img"] = supa_url
                image_index += 1

        elif text.startswith(("A.", "B.", "C.", "D.")):
            option_letter = text[0]  # Get A, B, C, or D
            option_text = text[2:].strip()
            current_options[option_letter] = {"text": option_text, "img_url": None}
            last_option_letter = option_letter
            current_context = "option"

            # Handle images in option paragraph
            if has_images and image_index < len(image_data_list):
                filename = f"{uuid.uuid4()}.png"
                supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                current_options[option_letter]["img_url"] = supa_url
                image_index += 1

        elif text.startswith("ANSWER"):
            current_answer = text.split(":")[-1].strip()
            current_context = None

        elif text.lower().startswith("main topic"):
            current_main_topic = text.split(":")[-1].strip()
            current_context = None

        elif text.lower().startswith("sub topic"):
            current_sub_topic = text.split(":")[-1].strip()
            current_context = None

        # Handle standalone images (paragraphs with only images, no text)
        elif not text and has_images:
            debug_logs.append(f"Found image paragraph | Context: {current_context} | Last option: {last_option_letter} | Image index: {image_index}/{len(image_data_list)}")
            
            if image_index < len(image_data_list):
                filename = f"{uuid.uuid4()}.png"
                supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
                image_index += 1
                
                debug_logs.append(f"Uploading image: {supa_url} | Context: {current_context} | Last option: {last_option_letter}")

                # Priority assignment logic
                assigned = False
                
                # 1. If we're in question context and question doesn't have image
                if current_context == "question" and current_question and not current_question.get("question_img"):
                    current_question["question_img"] = supa_url
                    assigned = True
                    debug_logs.append(f"Assigned to question: {supa_url}")
                
                # 2. If we're in option context and last option doesn't have image
                elif current_context == "option" and last_option_letter and current_options.get(last_option_letter) and not current_options[last_option_letter].get("img_url"):
                    current_options[last_option_letter]["img_url"] = supa_url
                    assigned = True
                    debug_logs.append(f"Assigned to option {last_option_letter}: {supa_url}")
                
                # 3. Fallback: Try to assign to last option if it doesn't have image
                elif last_option_letter and current_options.get(last_option_letter) and not current_options[last_option_letter].get("img_url"):
                    current_options[last_option_letter]["img_url"] = supa_url
                    assigned = True
                    debug_logs.append(f"Assigned to last option {last_option_letter} (fallback): {supa_url}")
                
                # 4. Final fallback: assign to current question if no image
                elif current_question and not current_question.get("question_img"):
                    current_question["question_img"] = supa_url
                    assigned = True
                    debug_logs.append(f"Assigned to current question (fallback): {supa_url}")
                
                if not assigned:
                    debug_logs.append(f"WARNING: Could not assign image: {supa_url}")
            else:
                debug_logs.append(f"WARNING: Image detected but no more images available in data list")

    # Save the last question if it exists
    if current_question:
        debug_logs.append(f"Saving final question: {current_question['text'][:50]}...")
        questions.append({
            "question": current_question["text"],
            "question_img": current_question.get("question_img"),
            "correct_answer": current_answer or "",
            "main_topic": current_main_topic or "",
            "sub_topic": current_sub_topic or "",
            "options": current_options
        })
    
    debug_logs.append(f"Total questions processed: {len(questions)}")

    # Process any remaining unassigned images (shouldn't happen with well-formed docs)
    while image_index < len(image_data_list):
        filename = f"{uuid.uuid4()}.png"
        supa_url = await upload_image_to_supabase(filename, image_data_list[image_index])
        image_index += 1
        print(f"Warning: Unassigned image found: {supa_url}")

    # Print debug logs for troubleshooting
    for log in debug_logs:
        print(log)
    
    return questions 