using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using KnowledgeBaseAPI.Application.Exceptions;
using KnowledgeBaseAPI.Application.Interfaces;
using KnowledgeBaseAPI.Infrastructure.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeBaseAPI.Infrastructure.Embeddings;

public sealed class GeminiEmbeddingService : IEmbeddingService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly HttpClient _http;
    private readonly EmbeddingSettings _settings;
    private readonly ILogger<GeminiEmbeddingService> _logger;

    public GeminiEmbeddingService(
        HttpClient http,
        IOptions<EmbeddingSettings> options,
        ILogger<GeminiEmbeddingService> logger)
    {
        _http = http;
        _settings = options.Value;
        _logger = logger;

        if (string.IsNullOrWhiteSpace(_settings.Model))
            throw new InvalidOperationException("Embedding:Model is not configured.");
        if (_settings.Dimensions <= 0)
            throw new InvalidOperationException("Embedding:Dimensions must be greater than 0.");
        if (_settings.BatchSize <= 0)
            throw new InvalidOperationException("Embedding:BatchSize must be greater than 0.");
    }

    public string ModelName => _settings.Model;
    public int Dimensions => _settings.Dimensions;

    public async Task<float[]> EmbedQueryAsync(string query, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
            throw new ArgumentException("Query must not be empty.", nameof(query));

        // gemini-embedding-2 has no task_type field, so the task goes into the text itself.
        var input = $"task: question answering | query: {query}";
        var vectors = await EmbedBatchAsync(new[] { input }, cancellationToken);
        return vectors[0];
    }

    public async Task<IReadOnlyList<float[]>> EmbedDocumentsAsync(
        IReadOnlyList<string> texts,
        string? documentTitle = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(texts);
        if (texts.Count == 0)
            return Array.Empty<float[]>();
        if (texts.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Texts must not contain empty items.", nameof(texts));

        var title = string.IsNullOrWhiteSpace(documentTitle) ? "none" : documentTitle.Trim();
        var inputs = texts.Select(t => $"title: {title} | text: {t}").ToList();

        var results = new List<float[]>(inputs.Count);
        for (var i = 0; i < inputs.Count; i += _settings.BatchSize)
        {
            var batch = inputs.Skip(i).Take(_settings.BatchSize).ToList();
            results.AddRange(await EmbedBatchAsync(batch, cancellationToken));
        }

        return results;
    }

    /// <summary>
    /// One batchEmbedContents call. Each input is its OWN request inside the batch, because
    /// several parts inside one request would be merged into a single vector.
    /// </summary>
    private async Task<IReadOnlyList<float[]>> EmbedBatchAsync(
        IReadOnlyList<string> inputs,
        CancellationToken cancellationToken)
    {
        var modelPath = $"models/{_settings.Model}";

        var body = new BatchRequest(
            inputs.Select(text => new SingleRequest(
                modelPath,
                new Content(new List<Part> { new(text) }),
                _settings.Dimensions)).ToList());

        HttpResponseMessage response;
        try
        {
            response = await _http.PostAsJsonAsync(
                $"{modelPath}:batchEmbedContents", body, JsonOptions, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw; // the caller cancelled: not an error
        }
        catch (OperationCanceledException ex)
        {
            _logger.LogError(ex, "Gemini embeddings request timed out.");
            throw new EmbeddingServiceException("The embedding service timed out.", 504, ex);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Could not reach the Gemini embeddings endpoint.");
            throw new EmbeddingServiceException("Could not reach the embedding service.", null, ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync(cancellationToken);
                _logger.LogError("Gemini embeddings returned {StatusCode}: {Body}",
                    (int)response.StatusCode, errorBody);

                var message = response.StatusCode == HttpStatusCode.TooManyRequests
                    ? "The embedding service rate limit was reached. Try again later."
                    : "The embedding service returned an error.";
                throw new EmbeddingServiceException(message, (int)response.StatusCode);
            }

            BatchResponse? parsed;
            try
            {
                parsed = await response.Content.ReadFromJsonAsync<BatchResponse>(JsonOptions, cancellationToken);
            }
            catch (JsonException ex)
            {
                _logger.LogError(ex, "Gemini embeddings response was not valid JSON.");
                throw new EmbeddingServiceException("The embedding service returned an unreadable response.", 502, ex);
            }

            return Validate(parsed, inputs.Count);
        }
    }

    private IReadOnlyList<float[]> Validate(BatchResponse? parsed, int expectedCount)
    {
        var embeddings = parsed?.Embeddings;
        if (embeddings is null || embeddings.Count != expectedCount)
        {
            _logger.LogError("Expected {Expected} embeddings but got {Actual}.",
                expectedCount, embeddings?.Count ?? 0);
            throw new EmbeddingServiceException("The embedding service returned an unexpected number of vectors.", 502);
        }

        var vectors = new List<float[]>(expectedCount);
        foreach (var item in embeddings)
        {
            if (item.Values is null || item.Values.Length != _settings.Dimensions)
            {
                _logger.LogError("Expected vectors of {Expected} dimensions but got {Actual}.",
                    _settings.Dimensions, item.Values?.Length ?? 0);
                throw new EmbeddingServiceException("The embedding service returned a vector of the wrong size.", 502);
            }

            vectors.Add(item.Values);
        }

        return vectors;
    }

    // ---- JSON shapes (private: nobody outside this class needs them) ----
    private sealed record BatchRequest(List<SingleRequest> Requests);
    private sealed record SingleRequest(string Model, Content Content, int OutputDimensionality);
    private sealed record Content(List<Part> Parts);
    private sealed record Part(string Text);
    private sealed record BatchResponse(List<EmbeddingItem>? Embeddings);
    private sealed record EmbeddingItem(float[]? Values);
}