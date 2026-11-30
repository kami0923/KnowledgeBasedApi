using KnowledgeBaseAPI.Application.DTOs;

namespace KnowledgeBaseAPI.Application.Interfaces;

public interface IDocumentService
{
    Task<DocumentResponseDto> UploadAsync(Stream fileStream, string originalFileName, string contentType, string? title, int userId);
    Task<List<DocumentResponseDto>> GetAllForUserAsync(int userId);
    Task<(Stream stream, string fileName, string contentType)?> DownloadAsync(int documentId, int userId);
    Task<bool> DeleteAsync(int documentId, int userId);

    /// <summary>
    /// Re-runs text extraction and chunking for one document.
    /// Returns null if the document doesn't exist or doesn't belong to this user.
    /// </summary>
    Task<DocumentResponseDto?> ReindexAsync(int documentId, int userId);

    /// <summary>
    /// Lists a document's chunks (short previews unless fullText is true), optionally filtered
    /// to chunks containing some text. Returns null if the document doesn't exist or isn't the user's.
    /// </summary>
    Task<DocumentChunksResultDto?> GetChunksAsync(
        int documentId, int userId, string? contains, int skip, int take, bool fullText);
}