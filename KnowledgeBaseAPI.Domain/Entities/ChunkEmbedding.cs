namespace KnowledgeBaseAPI.Domain.Entities;

/// <summary>
/// The embedding vector of one chunk, produced by one specific model at one specific size.
/// A chunk can have several rows (one per model/dimension) because vectors from
/// different models can never be compared with each other.
/// </summary>
public class ChunkEmbedding
{
    public int Id { get; set; }

    public int DocumentChunkId { get; set; }
    public DocumentChunk Chunk { get; set; } = null!;

    /// <summary>For example "gemini-embedding-2".</summary>
    public string Model { get; set; } = string.Empty;

    /// <summary>Number of floats in the vector, for example 768.</summary>
    public int Dimensions { get; set; }

    /// <summary>The vector as raw bytes: Dimensions x 4 bytes (float32), little-endian.</summary>
    public byte[] Vector { get; set; } = Array.Empty<byte>();

    public DateTime CreatedAt { get; set; }
}