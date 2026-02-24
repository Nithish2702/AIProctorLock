using Supabase;
using System;
using System.IO;
using System.Threading.Tasks;
using Supabase.Storage;
using TechnicalInterview111.Config;

namespace TechnicalInterview111.Services
{
    public class SupabaseService
    {
        private readonly Supabase.Client _supabaseClient;
        private readonly string _bucketName;
        private bool _bucketExists = false;

        public SupabaseService(SupabaseSettings settings)
        {
            var options = new Supabase.SupabaseOptions
            {
                AutoRefreshToken = true,
                AutoConnectRealtime = true
            };

            _supabaseClient = new Supabase.Client(settings.Url, settings.Key, options);
            _bucketName = settings.BucketName;
            
            Console.WriteLine($"SupabaseService: Initialized with URL: {settings.Url}");
            Console.WriteLine($"SupabaseService: Bucket name: {_bucketName}");
        }

        private async Task EnsureBucketExistsAsync()
        {
            if (_bucketExists) return;
            
            try
            {
                await _supabaseClient.Storage.From(_bucketName).List();
                _bucketExists = true;
            }
            catch
            {
                await _supabaseClient.Storage.CreateBucket(_bucketName, new BucketUpsertOptions 
                { 
                    Public = true 
                });
                Console.WriteLine($"Created bucket: {_bucketName}");
                _bucketExists = true;
            }
        }

        public async Task<string> UploadImageAsync(byte[] imageBytes, string fileName)
        {
            try
            {
                Console.WriteLine($"SupabaseService: Starting upload for {fileName}, size: {imageBytes.Length} bytes");
                
                await EnsureBucketExistsAsync();
                Console.WriteLine($"SupabaseService: Bucket {_bucketName} verified");

                var uniqueFileName = $"{fileName}_{DateTime.UtcNow:yyyyMMddHHmmss}.jpg";
                Console.WriteLine($"SupabaseService: Uploading to {uniqueFileName}");

                await _supabaseClient.Storage
                    .From(_bucketName)
                    .Upload(imageBytes, uniqueFileName);
                
                Console.WriteLine($"SupabaseService: Upload completed successfully");

                var fileUrl = _supabaseClient.Storage
                    .From(_bucketName)
                    .GetPublicUrl(uniqueFileName);
                
                Console.WriteLine($"SupabaseService: Generated URL: {fileUrl}");

                return fileUrl;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"SupabaseService: Error during upload - {ex.Message}");
                Console.WriteLine($"SupabaseService: Stack trace - {ex.StackTrace}");
                throw new Exception($"Failed to upload image to Supabase: {ex.Message}", ex);
            }
        }

        public async Task<string> UploadAudioAsync(byte[] audioBytes, string fileName)
        {
            try
            {
                Console.WriteLine($"SupabaseService: Starting audio upload for file: {fileName}");
                Console.WriteLine($"SupabaseService: Audio bytes size: {audioBytes.Length}");
                
                await EnsureBucketExistsAsync();
                Console.WriteLine($"SupabaseService: Bucket {_bucketName} exists");

                // Set the correct MIME type for MP3
                var fileOptions = new Supabase.Storage.FileOptions
                {
                    ContentType = "audio/mpeg"
                };

                Console.WriteLine($"SupabaseService: Uploading to bucket {_bucketName}...");
                await _supabaseClient.Storage
                    .From(_bucketName)
                    .Upload(audioBytes, fileName, fileOptions);
                Console.WriteLine($"SupabaseService: Upload completed successfully");

                var fileUrl = _supabaseClient.Storage
                    .From(_bucketName)
                    .GetPublicUrl(fileName);
                Console.WriteLine($"SupabaseService: Generated URL: {fileUrl}");

                return fileUrl;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"SupabaseService: Error during upload - {ex.Message}");
                Console.WriteLine($"SupabaseService: Stack trace - {ex.StackTrace}");
                throw new Exception($"Failed to upload audio to Supabase: {ex.Message}", ex);
            }
        }
    }
} 