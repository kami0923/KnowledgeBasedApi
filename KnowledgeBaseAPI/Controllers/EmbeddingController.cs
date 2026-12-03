using System.Diagnostics;
using KnowledgeBaseAPI.Application.DTOs;
using KnowledgeBaseAPI.Application.Exceptions;
using KnowledgeBaseAPI.Application.Helpers;
using KnowledgeBaseAPI.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KnowledgeBaseAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class EmbeddingController : ControllerBase
{
    private const int MaxQuestionLength = 1000;
    private const int MaxPassages = 50;
    private const int MaxPassageLength = 2000;

    private readonly IEmbeddingService _embeddings;

    public EmbeddingController(IEmbeddingService embeddings)
    {
        _embeddings = embeddings;
    }

    /// <summary>
    /// Demo only (Day 9 Step 3): embeds a question and some passages, then ranks the
    /// passages by cosine similarity. Does not touch the database.
    /// </summary>
    [HttpPost("rank-demo")]
    public async Task<ActionResult<RankPassagesResponse>> RankDemo(
        [FromBody] RankPassagesRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Question) || request.Question.Length > MaxQuestionLength)
            return BadRequest(new { error = $"Question is required and must be at most {MaxQuestionLength} characters." });

        if (request.Passages.Count == 0 || request.Passages.Count > MaxPassages)
            return BadRequest(new { error = $"Provide between 1 and {MaxPassages} passages." });

        if (request.Passages.Any(p => string.IsNullOrWhiteSpace(p) || p.Length > MaxPassageLength))
            return BadRequest(new { error = $"Each passage must be non-empty and at most {MaxPassageLength} characters." });

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var queryVector = await _embeddings.EmbedQueryAsync(request.Question, cancellationToken);
            var passageVectors = await _embeddings.EmbedDocumentsAsync(request.Passages, null, cancellationToken);
            stopwatch.Stop();

            var ranking = request.Passages
                .Select((text, i) => new RankedPassage(
                    i,
                    text,
                    Math.Round((double)VectorMath.CosineSimilarity(queryVector, passageVectors[i]), 4),
                    Math.Round((double)VectorMath.Norm(passageVectors[i]), 6)))
                .OrderByDescending(r => r.Score)
                .ToList();

            return Ok(new RankPassagesResponse(
                _embeddings.ModelName,
                queryVector.Length,
                Math.Round((double)VectorMath.Norm(queryVector), 6),
                stopwatch.ElapsedMilliseconds,
                ranking));
        }
        catch (EmbeddingServiceException ex)
        {
            var status = ex.StatusCode == 429 ? 429 : 502;
            return StatusCode(status, new { error = ex.Message });
        }
    }
}