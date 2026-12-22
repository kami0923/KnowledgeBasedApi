namespace KnowledgeBaseAPI.Application.DTOs;

/// <summary>One chunk returned by a similarity search, with where it came from.</summary>
public record RetrievedChunk(
    int ChunkId,
    int DocumentId,
    string DocumentTitle,
    int ChunkIndex,
    int StartOffset,
    int EndOffset,
    double Score,
    string Text);

/// <summary>The outcome of one similarity search.</summary>
public record RetrievalResult(
    string Model,
    int Dimensions,
    int ChunksSearched,
    int TopK,
    double MinScore,
    long ElapsedMilliseconds,
    IReadOnlyList<RetrievedChunk> Chunks);