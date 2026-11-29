using KnowledgeBaseAPI.Application.DTOs;

namespace KnowledgeBaseAPI.Application.Interfaces;

public interface IDocumentQaService
{
    /// <summary>
    /// Answers a question using the full text of ONE document.
    /// Returns null if the document doesn't exist or doesn't belong to this user.
    /// </summary>
    Task<DocumentAnswerDto?> AskAsync(
        int documentId,
        int userId,
        string question,
        CancellationToken cancellationToken = default);
}