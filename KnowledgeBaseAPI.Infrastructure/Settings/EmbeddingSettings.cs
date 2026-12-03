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

    /// <summary>How many times a temporary failure (429, 503, timeout) is retried.</summary>
    public int MaxRetries { get; set; } = 3;

    /// <summary>First wait before a retry. It doubles each time (2s, 4s, 8s) plus a little random jitter.</summary>
    public int RetryBaseDelayMilliseconds { get; set; } = 2000;
}