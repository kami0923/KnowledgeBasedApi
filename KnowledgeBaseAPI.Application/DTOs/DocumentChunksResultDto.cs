namespace KnowledgeBaseAPI.Application.DTOs;

public class DocumentChunksResultDto
{
    public int DocumentId { get; set; }
    public string DocumentTitle { get; set; } = string.Empty;

    // How many chunks the document has in total.
    public int TotalChunks { get; set; }

    // How many of them match the "contains" filter (equals TotalChunks when there is no filter).
    public int MatchingChunks { get; set; }

    public List<DocumentChunkDto> Chunks { get; set; } = new();
}