namespace KnowledgeBaseAPI.Infrastructure.Settings;

public class ChunkingSettings
{
    public const string SectionName = "Chunking";

    // Maximum characters per chunk (about 4 characters per token for English text).
    public int ChunkSize { get; set; } = 1500;

    // Characters shared between neighbouring chunks, so a fact on a boundary isn't cut in half.
    public int ChunkOverlap { get; set; } = 200;
}