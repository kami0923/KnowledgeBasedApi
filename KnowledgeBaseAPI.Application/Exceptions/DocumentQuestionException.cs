namespace KnowledgeBaseAPI.Application.Exceptions;

/// <summary>
/// Thrown when a document can't be questioned (not ready, too large, etc.).
/// The message is written to be safe to show to the end user.
/// </summary>
public class DocumentQuestionException : Exception
{
    public DocumentQuestionException(string message) : base(message)
    {
    }
}