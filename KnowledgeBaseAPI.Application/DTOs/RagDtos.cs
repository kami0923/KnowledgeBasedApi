namespace KnowledgeBaseAPI.Application.DTOs;

/// <summary>One numbered source the answer was built from. Number matches the [n] markers in the answer.</summary>
public record RagSource(
    int Number,
    int ChunkId,
    int DocumentId,
    string DocumentTitle,
    int ChunkIndex,
    int StartOffset,
    int EndOffset,
    double Score,
    string Excerpt,
    bool Cited);

/// <summary>The result of one retrieval-augmented question.</summary>
public record RagAnswerDto(
    string Question,
    string Answer,
    bool ModelCalled,
    string? Model,
    IReadOnlyList<RagSource> Sources,
    int ChunksSearched,
    long RetrievalMilliseconds,
    long GenerationMilliseconds,
    long TotalMilliseconds,
    int PromptCharacters,
    int? PromptTokens,
    int? ResponseTokens,
    int? TotalTokens);