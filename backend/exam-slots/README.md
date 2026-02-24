# Exam Slots Management

This module provides comprehensive exam slots management for both Round 1 and Round 2 of the ProctorLock Exam Next system.

## Structure

- **`r1_exam_slot.py`** - Round 1 specific exam slots management
- **`r2_exam_slot.py`** - Round 2 specific exam slots management
- **`r1_exam_slot_helper.py`** - Helper functions for Round 1 slots
- **`exam_models.py`** - Pydantic models for exam slots
- **`populate_slots.py`** - Script to populate database with sample slots

## Database Schema

Each exam round is stored in the `exam_rounds` collection with the following structure:

```json
{
  "round_name": "Round-1",
  "exam_slots": [
    {
      "slot_id": "r1_slot1",
      "date": "2025-07-25",
      "time": "09:00:00",
      "availableSeats": 30,
      "registered_users": ["6881c91b7c4910921e3cb39c"]
    }
  ],
  "created_at": "2025-07-24T06:19:36.771Z",
  "updated_at": "2025-07-24T06:19:49.911Z"
}
```

## API Endpoints

### Round 1 Exam Slots

#### Create Exam Round

```http
POST /round-1/exam-rounds
Content-Type: application/json

{
  "slot_id": "slot1",
  "date": "2025-07-25",
  "time": "09:00:00",
  "availableSeats": 30
}
```

#### Get Exam Rounds

```http
GET /round-1/exam-rounds
```

#### Get Flattened Slots (Frontend Compatible)

```http
GET /round-1/exam-rounds/flattened
```

#### Register User for Slot

```http
POST /round-1/exam-rounds/slots/{slot_id}/register
Content-Type: application/json

{
  "user_id": "6881c91b7c4910921e3cb39c"
}
```

#### Unregister User from Slot

```http
DELETE /round-1/exam-rounds/slots/{slot_id}/unregister
Content-Type: application/json

{
  "user_id": "6881c91b7c4910921e3cb39c"
}
```

#### Get Registered Users for Slot

```http
GET /round-1/exam-rounds/slots/{slot_id}/users
```

### Round 2 Exam Slots

#### Create Slot

```http
POST /round2/round2/slots
Content-Type: application/json

{
  "slot_id": "slot1",
  "date": "2025-08-01",
  "time": "10:00:00",
  "availableSeats": 20
}
```

#### Get Slots

```http
GET /round2/round2/slots
```

## Setup Instructions

### 1. Populate Database with Sample Slots

Run the population script to create sample exam slots:

```bash
cd backend/exam-slots
python populate_slots.py
```

This will create:

- **Round 1**: 5 slots (July 25-27, 2025)
- **Round 2**: 5 slots (August 1-3, 2025)

### 2. Verify the Setup

Check that the slots were created successfully:

```bash
# Get Round 1 flattened slots (for frontend)
curl http://localhost:8000/round-1/exam-rounds/flattened

# Get Round 1 slots
curl http://localhost:8000/round-1/exam-rounds

# Get Round 2 slots
curl http://localhost:8000/round2/round2/slots
```

## Frontend Integration

The exam registration frontend expects slots in the flattened format:

```javascript
// Frontend code expects this structure
const response = await axios.get(
  "http://localhost:8000/round-1/exam-rounds/flattened"
);
// Response: { "available_slots": [...] }
```

## Sample Data

### Round 1 Slots

- **r1_slot1**: July 25, 2025 at 09:00 (30 seats)
- **r1_slot2**: July 25, 2025 at 14:00 (25 seats)
- **r1_slot3**: July 26, 2025 at 09:00 (35 seats)
- **r1_slot4**: July 26, 2025 at 14:00 (20 seats)
- **r1_slot5**: July 27, 2025 at 09:00 (40 seats)

### Round 2 Slots

- **r2_slot1**: August 1, 2025 at 10:00 (20 seats)
- **r2_slot2**: August 1, 2025 at 15:00 (15 seats)
- **r2_slot3**: August 2, 2025 at 10:00 (25 seats)
- **r2_slot4**: August 2, 2025 at 15:00 (18 seats)
- **r2_slot5**: August 3, 2025 at 10:00 (30 seats)

## Error Handling

The API includes comprehensive error handling for:

- Invalid date/time formats
- Non-existent slots
- Full slots
- Duplicate registrations
- Invalid round names

## Validation Rules

- **Date Format**: YYYY-MM-DD
- **Time Format**: HH:MM:SS
- **Available Seats**: Positive integer
- **Round Names**: Must be "Round-1" or "Round-2"
- **Slot IDs**: Must be unique within a round

## Troubleshooting

### Issue: Slots not being fetched in frontend

1. **Check if the endpoint exists:**

   ```bash
   curl http://localhost:8000/round-1/exam-rounds/flattened
   ```

2. **Check if data exists in database:**

   ```bash
   # Run the populate script
   python populate_slots.py
   ```

3. **Check the helper function:**
   - Make sure `exam_rounds_collection` is pointing to the correct collection
   - Verify the database connection

### Issue: 404 Error for exam-rounds endpoint

1. **Check if the router is included in main.py:**

   ```python
   app.include_router(r1_exam_slots)
   ```

2. **Check if the endpoint path is correct:**
   - The endpoint should be `/round-1/exam-rounds/flattened`
   - Not `/exam-rounds/flattened`

### Issue: Database connection errors

1. **Check MongoDB connection:**

   - Verify MONGO_URI environment variable
   - Check if MongoDB is running

2. **Check collection name:**
   - Should be `exam_rounds` not `exam_slots`
