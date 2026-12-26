namespace KnowledgeBaseAPI.Application.DTOs;

/// <summary>Request body for asking a question answered from the user's own documents.</summary>
public class AskRequest
{
    public string Question { get; set; } = string.Empty;

    /// <summary>How many chunks to give the model as sources (1 to 20).</summary>
    public int TopK { get; set; } = 5;

    /// <summary>Chunks scoring below this cosine similarity are not used (0 to 1).</summary>
    public double MinScore { get; set; } = 0.0;

    /// <summary>Optional: use only this document. Leave out to use all your documents.</summary>
    public int? DocumentId { get; set; }
}