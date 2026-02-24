#!/usr/bin/env python3
"""
Simple test script to check if the backend is running and accessible
"""

import requests
import json
import sys

def test_backend_health():
    """Test if the backend health endpoint is accessible"""
    try:
        response = requests.get("http://localhost:5000/auth/health", timeout=5)
        if response.status_code == 200:
            print("✅ Backend is running and accessible!")
            return True
        else:
            print(f"❌ Backend responded with status code: {response.status_code}")
            return False
    except requests.exceptions.ConnectionError:
        print("❌ Backend is not running or not accessible")
        print("   Make sure the backend server is started with: python main.py")
        return False
    except Exception as e:
        print(f"❌ Error testing backend: {e}")
        return False

def test_login_endpoint():
    """Test if the login endpoint is accessible"""
    try:
        # Test with invalid credentials to see if endpoint responds
        test_data = {
            "email": "test@example.com",
            "password": "wrongpassword"
        }
        
        response = requests.post(
            "http://localhost:5000/auth/login",
            json=test_data,
            timeout=5
        )
        
        if response.status_code == 401:
            print("✅ Login endpoint is accessible (correctly rejected invalid credentials)")
            return True
        elif response.status_code == 200:
            print("⚠️  Login endpoint is accessible (unexpectedly accepted invalid credentials)")
            return True
        else:
            print(f"❌ Login endpoint responded with unexpected status: {response.status_code}")
            return False
            
    except requests.exceptions.ConnectionError:
        print("❌ Login endpoint is not accessible")
        return False
    except Exception as e:
        print(f"❌ Error testing login endpoint: {e}")
        return False

if __name__ == "__main__":
    print("Testing ProctorLock Exam Next Backend...")
    print("=" * 50)
    
    health_ok = test_backend_health()
    login_ok = test_login_endpoint()
    
    print("=" * 50)
    if health_ok and login_ok:
        print("✅ Backend is working correctly!")
        print("   The frontend should be able to connect to the backend.")
    else:
        print("❌ Backend has issues!")
        print("   Please start the backend server with: python main.py")
        sys.exit(1)
