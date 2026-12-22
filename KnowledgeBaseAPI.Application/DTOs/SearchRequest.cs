namespace KnowledgeBaseAPI.Application.DTOs;

/// <summary>Request body for a similarity search over the user's documents.</summary>
public class SearchRequest
{
    public string Question { get; set; } = string.Empty;

    /// <summary>How many chunks to return at most (1 to 20).</summary>
    public int TopK { get; set; } = 5;

    /// <summary>Chunks scoring below this cosine similarity are dropped (0 to 1).</summary>
    public double MinScore { get; set; } = 0.0;

    /// <summary>Optional: search only this document. Leave out to search all your documents.</summary>
    public int? DocumentId { get; set; }
}