using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace SafeExamBrowser.Services
{
    public class UserAnswersResponse
    {
        [JsonPropertyName("userId")]
        public string UserId { get; set; }

        [JsonPropertyName("questions")]
        public List<UserQuestion> Questions { get; set; }
    }

    public class UserQuestion
    {
        [JsonPropertyName("questionId")]
        public string QuestionId { get; set; }

        [JsonPropertyName("selectedOption")]
        public string SelectedOption { get; set; }
    }

    public class OptionData
    {
        [JsonPropertyName("text")]
        public string Text { get; set; } = "";

        [JsonPropertyName("img_url")]
        public string? ImgUrl { get; set; }
    }
} 