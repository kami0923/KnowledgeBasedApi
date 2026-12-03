namespace KnowledgeBaseAPI.Application.Exceptions;

/// <summary>
/// Thrown when the embedding provider fails (network error, timeout, rate limit,
/// bad response). The message is safe to show to clients; details are only logged.
/// </summary>
public class EmbeddingServiceException : Exception
{
    public int? StatusCode { get; }

    public EmbeddingServiceException(string message, int? statusCode = null, Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
    }
}