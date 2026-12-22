using System.Security.Claims;
using KnowledgeBaseAPI.Application.DTOs;
using KnowledgeBaseAPI.Application.Exceptions;
using KnowledgeBaseAPI.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace KnowledgeBaseAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class SearchController : ControllerBase
{
    private const int MaxQuestionLength = 1000;
    private const int MaxTopK = 20;

    private readonly IRetrievalService _retrieval;

    public SearchController(IRetrievalService retrieval)
    {
        _retrieval = retrieval;
    }

    /// <summary>
    /// Finds the chunks of the user's documents whose meaning is closest to the question.
    /// Returns the chunks with their score, document and position. It does not generate an answer.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<RetrievalResult>> Search(
        [FromBody] SearchRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        if (string.IsNullOrWhiteSpace(request.Question) || request.Question.Length > MaxQuestionLength)
            return BadRequest(new { error = $"Question is required and must be at most {MaxQuestionLength} characters." });

        if (request.TopK < 1 || request.TopK > MaxTopK)
            return BadRequest(new { error = $"TopK must be between 1 and {MaxTopK}." });

        if (request.MinScore < 0 || request.MinScore > 1)
            return BadRequest(new { error = "MinScore must be between 0 and 1." });

        try
        {
            var result = await _retrieval.SearchAsync(
                userId, request.Question, request.TopK, request.MinScore, request.DocumentId, cancellationToken);

            if (result is null)
                return NotFound(); // the document does not exist or is not yours

            return Ok(result);
        }
        catch (EmbeddingServiceException ex)
        {
            var status = ex.StatusCode == 429 ? 429 : 502;
            return StatusCode(status, new { error = ex.Message });
        }
    }

    // The user id claim can arrive as "sub" or as NameIdentifier, so both are checked.
    private bool TryGetUserId(out int userId)
    {
        var value = User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        return int.TryParse(value, out userId);
    }
}