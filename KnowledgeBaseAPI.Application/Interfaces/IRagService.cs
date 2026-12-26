using KnowledgeBaseAPI.Application.DTOs;

namespace KnowledgeBaseAPI.Application.Interfaces;

public interface IRagService
{
    /// <summary>
    /// Retrieves the most relevant chunks of the user's documents and asks the model to answer
    /// from them only, with numbered citations. Returns null when a documentId is given but is
    /// not found or not owned by the user.
    /// </summary>
    Task<RagAnswerDto?> AskAsync(
        int userId,
        string question,
        int topK,
        double minScore,
        int? documentId,
        CancellationToken cancellationToken = default);
}