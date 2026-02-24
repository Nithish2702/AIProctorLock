namespace SafeExamBrowser.Models
{
    // User exam status classes (shared between MainWindow and ExamPage)
    public class UserExamStatus
    {
        public string user_id { get; set; }
        public bool exam_started { get; set; }
        public int current_section { get; set; }
        public Round1Status round_1 { get; set; }
    }

    public class Round1Status
    {
        public SectionStatus aptitude { get; set; }
        public SectionStatus technical { get; set; }
        public SectionStatus coding { get; set; }
    }

    public class SectionStatus
    {
        public string status { get; set; }
        public bool passed { get; set; }
    }
} 