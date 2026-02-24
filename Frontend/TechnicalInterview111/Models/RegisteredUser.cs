using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using System;

namespace TechnicalInterview111.Models
{
    public class RegisteredUser
    {
        [BsonId]
        [BsonRepresentation(BsonType.ObjectId)]
        public string Id { get; set; }

        [BsonElement("email")]
        public string Email { get; set; }

        [BsonElement("firstName")]
        public string FirstName { get; set; }

        [BsonElement("lastName")]
        public string LastName { get; set; }

        [BsonElement("contact")]
        public string Contact { get; set; }

        [BsonElement("dob")]
        public string DateOfBirth { get; set; }

        [BsonElement("password")]
        public string Password { get; set; }

        [BsonElement("photoUrl")]
        public string PhotoUrl { get; set; }

        [BsonElement("resumeUrl")]
        public string ResumeUrl { get; set; }

        [BsonElement("isEmailVerified")]
        public bool IsEmailVerified { get; set; }

        [BsonElement("programmingLanguage")]
        public string ProgrammingLanguage { get; set; }

        [BsonElement("createdAt")]
        public DateTime CreatedAt { get; set; }

        [BsonElement("updatedAt")]
        public DateTime UpdatedAt { get; set; }

        [BsonElement("__v")]
        public int Version { get; set; }
    }
} 