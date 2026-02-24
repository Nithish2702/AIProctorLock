using System;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace SafeExamBrowser.Models
{
    public class UserDetails
    {
        [BsonId]
        [BsonRepresentation(BsonType.ObjectId)]
        public string Id { get; set; }

        public string Username { get; set; }
        
        public string ImageUrl { get; set; }
        
        public DateTime CaptureTime { get; set; }
    }
} 
