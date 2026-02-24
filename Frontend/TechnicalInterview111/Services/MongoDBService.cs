using MongoDB.Driver;
using System;
using System.Threading.Tasks;

namespace TechnicalInterview111.Services
{
    public class MongoDBService
    {
        private readonly IMongoCollection<InterviewRecording> _recordings;
        private readonly IMongoCollection<UserDetails> _users;

        public MongoDBService()
        {
            var client = new MongoClient("mongodb://localhost:27017");
            var database = client.GetDatabase("user_details");
            _recordings = database.GetCollection<InterviewRecording>("interview_recordings");
            _users = database.GetCollection<UserDetails>("users");
        }

        public async Task SaveRecordingMetadataAsync(string username, int questionNumber, string recordingUrl)
        {
            var now = DateTime.Now;
            var recording = new InterviewRecording
            {
                Username = username,
                QuestionNumber = questionNumber,
                RecordingUrl = recordingUrl,
                Timestamp = now,
                LocalTimeString = now.ToString("yyyy-MM-dd HH:mm:ss"),
                TimeZoneOffset = TimeZoneInfo.Local.GetUtcOffset(now).TotalHours
            };

            await _recordings.InsertOneAsync(recording);
        }

        public async Task SaveUserDetailsAsync(string username, string imageUrl)
        {
            var now = DateTime.Now;
            var userDetails = new UserDetails
            {
                Username = username,
                ImageUrl = imageUrl,
                CaptureTime = now,
                LocalTimeString = now.ToString("yyyy-MM-dd HH:mm:ss"),
                TimeZoneOffset = TimeZoneInfo.Local.GetUtcOffset(now).TotalHours
            };

            await _users.InsertOneAsync(userDetails);
        }
    }

    public class InterviewRecording
    {
        public string Username { get; set; }
        public int QuestionNumber { get; set; }
        public string RecordingUrl { get; set; }
        public DateTime Timestamp { get; set; }
        public string LocalTimeString { get; set; }
        public double TimeZoneOffset { get; set; }
    }

    public class UserDetails
    {
        public string Username { get; set; }
        public string ImageUrl { get; set; }
        public DateTime CaptureTime { get; set; }
        public string LocalTimeString { get; set; }
        public double TimeZoneOffset { get; set; }
    }
} 