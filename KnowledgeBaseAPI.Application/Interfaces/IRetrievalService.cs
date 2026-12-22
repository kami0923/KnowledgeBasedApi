using KnowledgeBaseAPI.Application.DTOs;

namespace KnowledgeBaseAPI.Application.Interfaces;

public interface IRetrievalService
{
    /// <summary>
    /// Finds the chunks most similar in meaning to the question, among the vectors of the
    /// user's own documents (optionally just one document). Chunks scoring below
    /// <paramref name="minScore"/> are dropped; at most <paramref name="topK"/> are returned,
    /// best first. Returns null when a documentId is given but is not found or not owned by the user.
    /// </summary>
    Task<RetrievalResult?> SearchAsync(
        int userId,
        string question,
        int topK,
        double minScore,
        int? documentId,
        CancellationToken cancellationToken = default);
}