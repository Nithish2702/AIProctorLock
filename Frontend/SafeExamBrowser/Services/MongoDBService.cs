using MongoDB.Driver;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using System;
using System.Threading.Tasks;

namespace SafeExamBrowser.Services
{
    public class MongoDBService
    {
        private readonly IMongoCollection<UserDetails> _usersCollection;

        public MongoDBService()
        {
            try
            {
                var client = new MongoClient("mongodb://localhost:27017");
                var database = client.GetDatabase("user_details");
                _usersCollection = database.GetCollection<UserDetails>("users");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"MongoDB Connection Error: {ex.Message}");
                throw;
            }
        }

        public async Task SaveUserDetailsAsync(string username, string imageUrl)
        {
            try
            {
                var userDetails = new UserDetails
                {
                    Username = username,
                    ImageUrl = imageUrl,
                    CaptureTime = DateTime.UtcNow
                };

                await _usersCollection.InsertOneAsync(userDetails);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"MongoDB Save Error: {ex.Message}");
                throw;
            }
        }
    }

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
