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
public class AskController : ControllerBase
{
    private const int MaxQuestionLength = 1000;
    private const int MaxTopK = 20;

    private readonly IRagService _rag;

    public AskController(IRagService rag)
    {
        _rag = rag;
    }

    /// <summary>
    /// Answers a question using only the most relevant chunks of the user's documents,
    /// and returns the answer with numbered sources.
    /// </summary>
    [HttpPost]
    public async Task<ActionResult<RagAnswerDto>> Ask(
        [FromBody] AskRequest request,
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
            var result = await _rag.AskAsync(
                userId, request.Question, request.TopK, request.MinScore, request.DocumentId, cancellationToken);

            if (result is null)
                return NotFound(); // the document does not exist or is not yours

            return Ok(result);
        }
        catch (EmbeddingServiceException ex)
        {
            // The question could not be embedded. The message is already safe to show.
            var status = ex.StatusCode == 429 ? 429 : 502;
            return StatusCode(status, new { error = ex.Message });
        }
        catch (AiServiceException ex)
        {
            // The model call failed. Provider details stay in the logs, not in the response.
            var status = ex.StatusCode == 429 ? 429 : 502;
            var message = status == 429
                ? "The AI service rate limit was reached. Try again later."
                : "The AI service could not answer right now. Try again shortly.";
            return StatusCode(status, new { error = message });
        }
    }

    // The user id claim can arrive as "sub" or as NameIdentifier, so both are checked.
    private bool TryGetUserId(out int userId)
    {
        var value = User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        return int.TryParse(value, out userId);
    }
}