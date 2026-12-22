using System.Diagnostics;
using KnowledgeBaseAPI.Application.DTOs;
using KnowledgeBaseAPI.Application.Helpers;
using KnowledgeBaseAPI.Application.Interfaces;
using KnowledgeBaseAPI.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace KnowledgeBaseAPI.Infrastructure.Retrieval;

public sealed class RetrievalService : IRetrievalService
{
    private readonly AppDbContext _db;
    private readonly IEmbeddingService _embeddings;
    private readonly ILogger<RetrievalService> _logger;

    public RetrievalService(AppDbContext db, IEmbeddingService embeddings, ILogger<RetrievalService> logger)
    {
        _db = db;
        _embeddings = embeddings;
        _logger = logger;
    }

    public async Task<RetrievalResult?> SearchAsync(
        int userId,
        string question,
        int topK,
        double minScore,
        int? documentId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(question))
            throw new ArgumentException("Question must not be empty.", nameof(question));
        if (topK <= 0)
            throw new ArgumentOutOfRangeException(nameof(topK), "topK must be greater than 0.");

        var stopwatch = Stopwatch.StartNew();
        var model = _embeddings.ModelName;
        var dimensions = _embeddings.Dimensions;

        // A document that is not yours looks exactly like one that does not exist.
        if (documentId.HasValue)
        {
            var owned = await _db.Documents.AsNoTracking()
                .AnyAsync(d => d.Id == documentId.Value && d.UserId == userId, cancellationToken);
            if (!owned)
                return null;
        }

        // Step 1: load only the vectors (not the chunk text), restricted to this user's documents,
        // to the current model and size. The user filter goes through chunk -> document.
        var vectorQuery = _db.ChunkEmbeddings.AsNoTracking()
            .Where(e => e.Model == model
                        && e.Dimensions == dimensions
                        && e.Chunk.Document.UserId == userId);

        if (documentId.HasValue)
            vectorQuery = vectorQuery.Where(e => e.Chunk.DocumentId == documentId.Value);

        var stored = await vectorQuery
            .Select(e => new { e.DocumentChunkId, e.Vector })
            .ToListAsync(cancellationToken);

        // Nothing to search: skip the provider call so no quota is spent.
        if (stored.Count == 0)
        {
            return new RetrievalResult(model, dimensions, 0, topK, minScore,
                stopwatch.ElapsedMilliseconds, Array.Empty<RetrievedChunk>());
        }

        // Step 2: embed the question as a query, then score every stored vector.
        var queryVector = await _embeddings.EmbedQueryAsync(question, cancellationToken);

        var scored = new List<(int ChunkId, double Score)>(stored.Count);
        foreach (var item in stored)
        {
            var vector = VectorSerializer.ToFloats(item.Vector);
            if (vector.Length != queryVector.Length)
            {
                _logger.LogWarning("Skipping chunk {ChunkId}: stored vector has {Actual} values, expected {Expected}.",
                    item.DocumentChunkId, vector.Length, queryVector.Length);
                continue;
            }

            var score = (double)VectorMath.CosineSimilarity(queryVector, vector);
            if (score >= minScore)
                scored.Add((item.DocumentChunkId, score));
        }

        // Step 3: keep the best topK (ties broken by chunk id so results are repeatable).
        var best = scored
            .OrderByDescending(s => s.Score)
            .ThenBy(s => s.ChunkId)
            .Take(topK)
            .ToList();

        // Step 4: only now load the text and location of the winners.
        var ids = best.Select(b => b.ChunkId).ToList();
        var details = await _db.DocumentChunks.AsNoTracking()
            .Where(c => ids.Contains(c.Id))
            .Select(c => new
            {
                c.Id,
                c.DocumentId,
                DocumentTitle = c.Document.Title,
                c.ChunkIndex,
                c.StartOffset,
                c.EndOffset,
                c.Text
            })
            .ToListAsync(cancellationToken);

        var byId = details.ToDictionary(d => d.Id);
        var chunks = new List<RetrievedChunk>(best.Count);
        foreach (var (chunkId, score) in best)
        {
            if (!byId.TryGetValue(chunkId, out var d))
                continue; // the chunk was deleted while we were scoring

            chunks.Add(new RetrievedChunk(
                d.Id, d.DocumentId, d.DocumentTitle, d.ChunkIndex,
                d.StartOffset, d.EndOffset, Math.Round(score, 4), d.Text));
        }

        stopwatch.Stop();
        return new RetrievalResult(model, dimensions, stored.Count, topK, minScore,
            stopwatch.ElapsedMilliseconds, chunks);
    }
}