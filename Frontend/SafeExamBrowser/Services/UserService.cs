using System.Threading.Tasks;
using MongoDB.Driver;
using SafeExamBrowser.Models;
using SafeExamBrowser.Config;

namespace SafeExamBrowser.Services
{
    public class UserService
    {
        private readonly IMongoCollection<UserDetails> _users;

        public UserService(DatabaseSettings settings)
        {
            var client = new MongoClient(settings.ConnectionString);
            var database = client.GetDatabase(settings.DatabaseName);
            _users = database.GetCollection<UserDetails>(settings.UserCollectionName);
        }

        public async Task<UserDetails> CreateAsync(UserDetails user)
        {
            await _users.InsertOneAsync(user);
            return user;
        }

        public async Task<UserDetails> GetByUsernameAsync(string username)
        {
            return await _users.Find(x => x.Username == username).FirstOrDefaultAsync();
        }
    }
} 
