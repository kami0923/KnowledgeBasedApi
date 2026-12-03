using KnowledgeBaseAPI.Application.DTOs;

namespace KnowledgeBaseAPI.Application.Interfaces;

public interface IChunkEmbeddingService
{
    /// <summary>
    /// Embeds every chunk of the document that has no vector yet for the current model.
    /// Safe to run again: finished chunks are skipped. Returns null when the document
    /// does not exist or belongs to another user.
    /// </summary>
    Task<EmbedDocumentResult?> EmbedDocumentAsync(
        int userId, int documentId, CancellationToken cancellationToken = default);
}