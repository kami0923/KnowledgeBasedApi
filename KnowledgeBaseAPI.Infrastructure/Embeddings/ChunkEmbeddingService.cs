using KnowledgeBaseAPI.Application.DTOs;
using KnowledgeBaseAPI.Application.Exceptions;
using KnowledgeBaseAPI.Application.Helpers;
using KnowledgeBaseAPI.Application.Interfaces;
using KnowledgeBaseAPI.Domain.Entities;
using KnowledgeBaseAPI.Infrastructure.Data;
using KnowledgeBaseAPI.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace KnowledgeBaseAPI.Infrastructure.Embeddings;

public sealed class ChunkEmbeddingService : IChunkEmbeddingService
{
    private readonly AppDbContext _db;
    private readonly IEmbeddingService _embeddings;
    private readonly EmbeddingSettings _settings;
    private readonly ILogger<ChunkEmbeddingService> _logger;

    public ChunkEmbeddingService(
        AppDbContext db,
        IEmbeddingService embeddings,
        IOptions<EmbeddingSettings> options,
        ILogger<ChunkEmbeddingService> logger)
    {
        _db = db;
        _embeddings = embeddings;
        _settings = options.Value;
        _logger = logger;
    }

    public async Task<EmbedDocumentResult?> EmbedDocumentAsync(
        int userId, int documentId, CancellationToken cancellationToken = default)
    {
        // Filter by BOTH ids: a document that is not yours looks exactly like one that does not exist.
        var document = await _db.Documents
            .AsNoTracking()
            .Where(d => d.Id == documentId && d.UserId == userId)
            .Select(d => new { d.Id, d.Title })
            .FirstOrDefaultAsync(cancellationToken);

        if (document is null)
            return null;

        var model = _embeddings.ModelName;
        var dimensions = _embeddings.Dimensions;

        var totalChunks = await _db.DocumentChunks
            .CountAsync(c => c.DocumentId == documentId, cancellationToken);

        if (totalChunks == 0)
        {
            return new EmbedDocumentResult(documentId, model, dimensions, 0, 0, 0, 0,
                Completed: true, FailureStatusCode: null,
                Message: "This document has no chunks to embed. Check that it was processed successfully.");
        }

        var alreadyEmbedded = await _db.ChunkEmbeddings.CountAsync(
            e => e.Chunk.DocumentId == documentId && e.Model == model && e.Dimensions == dimensions,
            cancellationToken);

        var newlyEmbedded = 0;
        var cursor = -1; // last ChunkIndex handled; guarantees the loop always moves forward

        while (true)
        {
            // The next batch of chunks that still have no vector for this model and size.
            var batch = await _db.DocumentChunks
                .Where(c => c.DocumentId == documentId
                            && c.ChunkIndex > cursor
                            && !_db.ChunkEmbeddings.Any(e => e.DocumentChunkId == c.Id
                                                             && e.Model == model
                                                             && e.Dimensions == dimensions))
                .OrderBy(c => c.ChunkIndex)
                .Select(c => new { c.Id, c.ChunkIndex, c.Text })
                .Take(_settings.BatchSize)
                .ToListAsync(cancellationToken);

            if (batch.Count == 0)
                break;

            IReadOnlyList<float[]> vectors;
            try
            {
                vectors = await EmbedWithRetryAsync(
                    batch.Select(b => b.Text).ToList(), document.Title, cancellationToken);
            }
            catch (EmbeddingServiceException ex)
            {
                _logger.LogWarning(ex,
                    "Embedding stopped for document {DocumentId} after {Done} new vectors.",
                    documentId, newlyEmbedded);

                return Build(documentId, model, dimensions, totalChunks, alreadyEmbedded, newlyEmbedded,
                    completed: false, ex.StatusCode,
                    "Embedding stopped early. Vectors saved so far are kept; run the same request again to continue.");
            }

            var now = DateTime.UtcNow;
            for (var i = 0; i < batch.Count; i++)
            {
                _db.ChunkEmbeddings.Add(new ChunkEmbedding
                {
                    DocumentChunkId = batch[i].Id,
                    Model = model,
                    Dimensions = dimensions,
                    Vector = VectorSerializer.ToBytes(vectors[i]),
                    CreatedAt = now
                });
            }

            try
            {
                // Saved batch by batch, so a failure later never loses finished work.
                await _db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex)
            {
                _logger.LogWarning(ex, "Saving vectors failed for document {DocumentId}.", documentId);
                return Build(documentId, model, dimensions, totalChunks, alreadyEmbedded, newlyEmbedded,
                    completed: false, 409,
                    "Saving failed, probably because another embedding run for this document is in progress. Try again shortly.");
            }

            newlyEmbedded += batch.Count;
            cursor = batch[^1].ChunkIndex;
        }

        return Build(documentId, model, dimensions, totalChunks, alreadyEmbedded, newlyEmbedded,
            completed: true, null, null);
    }

    /// <summary>
    /// Retries temporary failures with exponential backoff plus jitter:
    /// the wait doubles each time, and a random extra spreads out clients that failed together.
    /// </summary>
    private async Task<IReadOnlyList<float[]>> EmbedWithRetryAsync(
        IReadOnlyList<string> texts, string? title, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await _embeddings.EmbedDocumentsAsync(texts, title, cancellationToken);
            }
            catch (EmbeddingServiceException ex) when (IsTransient(ex) && attempt < _settings.MaxRetries)
            {
                var baseDelay = _settings.RetryBaseDelayMilliseconds * Math.Pow(2, attempt);
                var delay = TimeSpan.FromMilliseconds(baseDelay + Random.Shared.NextDouble() * 0.25 * baseDelay);

                _logger.LogWarning(
                    "Embedding attempt {Attempt} failed with status {Status}. Retrying in {Delay} ms.",
                    attempt + 1, ex.StatusCode, (int)delay.TotalMilliseconds);

                await Task.Delay(delay, cancellationToken);
            }
        }
    }

    // 429 = rate limit, 503 = overloaded, 504 = timeout, null = network failure.
    // 400, 401, 403 and the like would fail again, so they are not retried.
    private static bool IsTransient(EmbeddingServiceException ex) =>
        ex.StatusCode is null or 429 or 503 or 504;

    private static EmbedDocumentResult Build(
        int documentId, string model, int dimensions, int total, int already, int newly,
        bool completed, int? failureStatusCode, string? message) =>
        new(documentId, model, dimensions, total, already, newly,
            Remaining: total - already - newly, completed, failureStatusCode, message);
}