namespace KnowledgeBaseAPI.Application.DTOs;

public class DocumentChunkDto
{
    public int ChunkIndex { get; set; }
    public int StartOffset { get; set; }
    public int EndOffset { get; set; }
    public int CharacterCount { get; set; }

    // A short preview by default, or the whole chunk when fullText=true was requested.
    public string Text { get; set; } = string.Empty;
}