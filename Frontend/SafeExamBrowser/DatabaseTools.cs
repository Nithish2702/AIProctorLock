using MongoDB.Driver;
using MongoDB.Bson;
using SafeExamBrowser.Models;
using System;
using System.Threading.Tasks;

namespace SafeExamBrowser
{
    public class DatabaseTools
    {
        private readonly IMongoDatabase _database;
        private readonly IMongoCollection<RegisteredUser> _users;

        public DatabaseTools()
        {
            var client = new MongoClient("mongodb://localhost:27017");
            _database = client.GetDatabase("examRegistration");
            _users = _database.GetCollection<RegisteredUser>("users");
        }

        public async Task InitializeDatabase()
        {
            try
            {
                Console.WriteLine("Initializing database...");

                // Check if test user exists
                var testUser = await _users.Find(u => u.Email == "test@example.com").FirstOrDefaultAsync();
                if (testUser == null)
                {
                    // Create test user with required fields
                    testUser = new RegisteredUser
                    {
                        Email = "test@example.com",
                        Password = "test123",
                        FirstName = "Test",
                        LastName = "User",
                        Contact = "1234567890",
                        DateOfBirth = "2000-01-01",
                        PhotoUrl = "",
                        ResumeUrl = "",
                        ProgrammingLanguage = "C#",
                        CreatedAt = DateTime.UtcNow,
                        UpdatedAt = DateTime.UtcNow
                    };
                    await _users.InsertOneAsync(testUser);
                    Console.WriteLine("Test user created successfully!");
                }
                else
                {
                    Console.WriteLine("Test user already exists.");
                }

                Console.WriteLine("\nTest User Credentials:");
                Console.WriteLine("Email: test@example.com");
                Console.WriteLine("Password: test123");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Initialization Error: {ex.Message}");
                throw;
            }
        }

        public async Task ExportDatabaseData()
        {
            try
            {
                Console.WriteLine("Exporting database data...");
                
                // List all databases
                var client = _database.Client;
                Console.WriteLine("\nAvailable databases:");
                var dbList = await client.ListDatabaseNamesAsync();
                await dbList.ForEachAsync(db => Console.WriteLine($"- {db}"));

                // List collections
                var collections = await _database.ListCollectionNamesAsync();
                Console.WriteLine("\nCollections in examRegistration database:");
                await collections.ForEachAsync(collection => Console.WriteLine($"- {collection}"));

                // List all users (only show non-sensitive information)
                var allUsers = await _users.Find(_ => true).ToListAsync();
                Console.WriteLine($"\nFound {allUsers.Count} users:");
                foreach (var user in allUsers)
                {
                    Console.WriteLine("\nUser Details:");
                    Console.WriteLine($"ID: {user.Id}");
                    Console.WriteLine($"Email: {user.Email}");
                    Console.WriteLine($"Name: {user.FirstName} {user.LastName}");
                    Console.WriteLine($"Created At: {user.CreatedAt}");
                    Console.WriteLine("---");
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Export Error: {ex.Message}");
                throw;
            }
        }

        public async Task<bool> AddUser(string email, string password, string firstName, string lastName, 
            string contact, string dob, string photoUrl = "", string resumeUrl = "", string programmingLanguage = "C#")
        {
            try
            {
                var user = new RegisteredUser
                {
                    Email = email,
                    Password = password,
                    FirstName = firstName,
                    LastName = lastName,
                    Contact = contact,
                    DateOfBirth = dob,
                    PhotoUrl = photoUrl,
                    ResumeUrl = resumeUrl,
                    ProgrammingLanguage = programmingLanguage,
                    CreatedAt = DateTime.UtcNow,
                    UpdatedAt = DateTime.UtcNow
                };

                await _users.InsertOneAsync(user);
                Console.WriteLine($"User {email} added successfully!");
                return true;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error adding user: {ex.Message}");
                return false;
            }
        }
    }
} 
