using System.Diagnostics;
using KnowledgeBaseAPI.Application.DTOs;
using KnowledgeBaseAPI.Application.Helpers;
using KnowledgeBaseAPI.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace KnowledgeBaseAPI.Infrastructure.Rag;

public sealed class RagService : IRagService
{
    private const int ExcerptLength = 300;

    private readonly IRetrievalService _retrieval;
    private readonly IAiService _aiService;
    private readonly ILogger<RagService> _logger;

    public RagService(IRetrievalService retrieval, IAiService aiService, ILogger<RagService> logger)
    {
        _retrieval = retrieval;
        _aiService = aiService;
        _logger = logger;
    }

    public async Task<RagAnswerDto?> AskAsync(
        int userId,
        string question,
        int topK,
        double minScore,
        int? documentId,
        CancellationToken cancellationToken = default)
    {
        question = question?.Trim() ?? string.Empty;
        if (question.Length == 0)
            throw new ArgumentException("Question must not be empty.", nameof(question));

        var total = Stopwatch.StartNew();

        // Step 1: retrieve. Not found or not yours -> null, which the controller turns into a 404.
        var retrieval = await _retrieval.SearchAsync(
            userId, question, topK, minScore, documentId, cancellationToken);

        if (retrieval is null)
            return null;

        // Nothing relevant: answer honestly without calling the model (no tokens spent, nothing to invent from).
        if (retrieval.Chunks.Count == 0)
        {
            total.Stop();
            return new RagAnswerDto(
                question, RagPromptBuilder.NoAnswerMessage, ModelCalled: false, Model: null,
                Sources: Array.Empty<RagSource>(),
                retrieval.ChunksSearched, retrieval.ElapsedMilliseconds,
                GenerationMilliseconds: 0, total.ElapsedMilliseconds,
                PromptCharacters: 0, PromptTokens: null, ResponseTokens: null, TotalTokens: null);
        }

        // Step 2: build the prompt from the retrieved chunks and ask the model.
        var prompt = RagPromptBuilder.BuildPrompt(question, retrieval.Chunks);

        var generation = Stopwatch.StartNew();
        var ai = await _aiService.GenerateAsync(prompt, RagPromptBuilder.SystemInstruction, cancellationToken);
        generation.Stop();
        total.Stop();

        // Step 3: mark which numbered sources the answer actually cites.
        var cited = RagPromptBuilder.ExtractCitedNumbers(ai.Text, retrieval.Chunks.Count);

        var sources = retrieval.Chunks
            .Select((chunk, index) => new RagSource(
                Number: index + 1,
                chunk.ChunkId,
                chunk.DocumentId,
                chunk.DocumentTitle,
                chunk.ChunkIndex,
                chunk.StartOffset,
                chunk.EndOffset,
                chunk.Score,
                Excerpt(chunk.Text),
                Cited: cited.Contains(index + 1)))
            .ToList();

        // Log sizes and timings only, never the question or the document text.
        _logger.LogInformation(
            "RAG answered: {Searched} chunks searched, {Used} used, {Characters} characters sent, " +
            "{PromptTokens} prompt tokens, retrieval {Retrieval} ms, generation {Generation} ms",
            retrieval.ChunksSearched, sources.Count, prompt.Length, ai.PromptTokens,
            retrieval.ElapsedMilliseconds, generation.ElapsedMilliseconds);

        return new RagAnswerDto(
            question, ai.Text, ModelCalled: true, ai.Model, sources,
            retrieval.ChunksSearched, retrieval.ElapsedMilliseconds,
            generation.ElapsedMilliseconds, total.ElapsedMilliseconds,
            prompt.Length, ai.PromptTokens, ai.ResponseTokens, ai.TotalTokens);
    }

    private static string Excerpt(string text) =>
        text.Length <= ExcerptLength ? text : text[..ExcerptLength] + "...";
}