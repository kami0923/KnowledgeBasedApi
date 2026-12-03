namespace KnowledgeBaseAPI.Infrastructure.Settings;

public class EmbeddingSettings
{
    public const string SectionName = "Embedding";

    /// <summary>Embedding model name, for example "gemini-embedding-2".</summary>
    public string Model { get; set; } = "gemini-embedding-2";

    /// <summary>Vector size. Google recommends 768, 1536 or 3072.</summary>
    public int Dimensions { get; set; } = 768;

    /// <summary>How many chunks are sent in one batchEmbedContents call.</summary>
    public int BatchSize { get; set; } = 32;
}