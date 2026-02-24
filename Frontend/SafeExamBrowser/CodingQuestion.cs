using System.Collections.Generic;

namespace SafeExamBrowser
{
    public class CodingExample
    {
        public string Input { get; set; }
        public string Output { get; set; }
    }

    public class CodingTestCase
    {
        public string Id { get; set; }
        public string Input { get; set; }
        public string ExpectedOutput { get; set; }
        public bool IsSample { get; set; }
        public int TestCaseNumber { get; set; }
    }

    public class CodingQuestion : QuestionBase
    {
        public string BackendId { get; set; } = ""; // MongoDB _id from backend
        public int? QuestionId { get; set; } // Optional numeric ID
        public string Title { get; set; } = "";
        public string ProblemDescription { get; set; } = "";
        public string InputSpecification { get; set; } = "";
        public string OutputSpecification { get; set; } = "";
        public string Level { get; set; } = "";
        public List<CodingExample> Examples { get; set; } = new List<CodingExample>();
        public List<CodingTestCase> TestCases { get; set; } = new List<CodingTestCase>();
        public string InitialCode { get; set; } = "";
        public string CoreConcept { get; set; } = "";
        public string MainLogic { get; set; } = "";
        public string CreatedAt { get; set; } = "";
        public string UpdatedAt { get; set; } = "";
    }
} 
