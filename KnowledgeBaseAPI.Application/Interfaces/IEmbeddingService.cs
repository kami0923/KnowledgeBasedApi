namespace KnowledgeBaseAPI.Application.Interfaces;

/// <summary>
/// Turns text into embedding vectors. Provider-agnostic: model-specific details
/// (such as Gemini's task prefixes) live inside the implementation.
/// </summary>
public interface IEmbeddingService
{
    /// <summary>The model that produced the vectors. Store it next to every vector.</summary>
    string ModelName { get; }

    /// <summary>The number of values in every vector this service returns.</summary>
    int Dimensions { get; }

    /// <summary>Embeds a user's question so it can be compared with document vectors.</summary>
    Task<float[]> EmbedQueryAsync(string query, CancellationToken cancellationToken = default);

    /// <summary>
    /// Embeds document passages (chunks). Returns one vector per input text, in the same order.
    /// </summary>
    Task<IReadOnlyList<float[]>> EmbedDocumentsAsync(
        IReadOnlyList<string> texts,
        string? documentTitle = null,
        CancellationToken cancellationToken = default);
}