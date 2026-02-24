# ProctorLock Exam Next Backend

This is the FastAPI backend server for the ProctorLock Exam Next application.

## Prerequisites

- Python 3.8 or higher
- pip (Python package installer)

## Installation

1. Navigate to the backend directory:

   ```bash
   cd ProctorLockExamNex/backend
   ```

2. Install the required dependencies:
   ```bash
   pip install -r requirements.txt
   ```

## Starting the Server

### Method 1: Using the main.py file

```bash
python main.py
```

### Method 2: Using uvicorn directly

```bash
uvicorn main:app --host 0.0.0.0 --port 5000 --reload
```

## Testing the Server

After starting the server, you can test if it's running correctly:

```bash
python test_connection.py
```

This will test:

- Health endpoint accessibility
- Login endpoint functionality

## API Endpoints

The server will be available at `http://localhost:5000`

### Authentication Endpoints

- `POST /auth/login` - User login
- `POST /auth/logout` - User logout
- `GET /auth/health` - Health check

### Other Endpoints

- `GET /` - Root endpoint (returns API info)

## Troubleshooting

### Common Issues

1. **Port 5000 already in use**

   - Change the port in main.py or use a different port with uvicorn
   - Example: `uvicorn main:app --host 0.0.0.0 --port 8000 --reload`

2. **Dependencies not installed**

   - Make sure you've run `pip install -r requirements.txt`

3. **MongoDB connection issues**

   - Ensure MongoDB is running and accessible
   - Check the MONGO_URI environment variable

4. **Frontend can't connect to backend**
   - Ensure the backend is running on the correct port
   - Check that the frontend is configured to use the correct backend URL
   - Run the test script: `python test_connection.py`

## Development

For development, the server runs with auto-reload enabled, so changes to the code will automatically restart the server.

## Stopping the Server

Press `Ctrl+C` in the terminal where the server is running to stop it.
