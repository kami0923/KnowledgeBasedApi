namespace KnowledgeBaseAPI.Application.DTOs;

/// <summary>Progress report of one "embed this document" run.</summary>
public record EmbedDocumentResult(
    int DocumentId,
    string Model,
    int Dimensions,
    int TotalChunks,
    int AlreadyEmbedded,
    int NewlyEmbedded,
    int Remaining,
    bool Completed,
    int? FailureStatusCode,
    string? Message);