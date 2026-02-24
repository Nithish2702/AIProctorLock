using Supabase;
using SafeExamBrowser.Config;
using System;
using System.IO;
using System.Threading.Tasks;
using Supabase.Storage;

namespace SafeExamBrowser.Services
{
    public class SupabaseService
    {
        private readonly Supabase.Client _supabaseClient;
        private readonly string _bucketName;

        public SupabaseService(SupabaseSettings settings)
        {
            var options = new Supabase.SupabaseOptions
            {
                AutoRefreshToken = true,
                AutoConnectRealtime = true
            };

            _supabaseClient = new Supabase.Client(settings.Url, settings.Key, options);
            _bucketName = settings.BucketName;
        }

        private async Task EnsureBucketExistsAsync()
        {
            try
            {
                // Try to get the bucket - if it doesn't exist, this will throw an exception
                await _supabaseClient.Storage.From(_bucketName).List();
            }
            catch
            {
                // If we get here, the bucket doesn't exist, so create it
                await _supabaseClient.Storage.CreateBucket(_bucketName, new BucketUpsertOptions 
                { 
                    Public = true 
                });
                Console.WriteLine($"Created bucket: {_bucketName}");
            }
        }

        public async Task<string> UploadImageAsync(byte[] imageBytes, string fileName)
        {
            try
            {
                // First ensure bucket exists
                await EnsureBucketExistsAsync();

                var uniqueFileName = $"{fileName}_{DateTime.UtcNow:yyyyMMddHHmmss}{Path.GetExtension(fileName)}";

                // Upload the byte array directly
                await _supabaseClient.Storage
                    .From(_bucketName)
                    .Upload(imageBytes, uniqueFileName);

                // Get the public URL
                var fileUrl = _supabaseClient.Storage
                    .From(_bucketName)
                    .GetPublicUrl(uniqueFileName);

                return fileUrl;
            }
            catch (Exception ex)
            {
                throw new Exception($"Failed to upload image to Supabase: {ex.Message}", ex);
            }
        }
    }
} 
