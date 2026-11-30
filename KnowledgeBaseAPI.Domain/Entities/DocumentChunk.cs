namespace KnowledgeBaseAPI.Domain.Entities;

public class DocumentChunk
{
    public int Id { get; set; }

    public int DocumentId { get; set; }
    public Document Document { get; set; } = null!;

    // Position of this chunk within the document (0, 1, 2, ...)
    public int ChunkIndex { get; set; }

    public string Text { get; set; } = string.Empty;

    // Where this chunk sits in the document's ExtractedText.
    // StartOffset is inclusive, EndOffset is exclusive.
    public int StartOffset { get; set; }
    public int EndOffset { get; set; }

    public int CharacterCount { get; set; }
}