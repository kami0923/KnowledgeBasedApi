namespace KnowledgeBaseAPI.Application.DTOs;

public class DocumentAnswerDto
{
    public int DocumentId { get; set; }
    public string DocumentTitle { get; set; } = string.Empty;
    public string Question { get; set; } = string.Empty;
    public string Answer { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;

    // Measured by OUR code
    public int CharactersSent { get; set; }
    public int EstimatedTokens { get; set; }
    public long ElapsedMilliseconds { get; set; }

    // Reported by Gemini
    public int PromptTokens { get; set; }
    public int ResponseTokens { get; set; }
    public int TotalTokens { get; set; }
}