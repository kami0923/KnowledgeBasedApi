using KnowledgeBaseAPI.Application.DTOs;
using KnowledgeBaseAPI.Application.Interfaces;
using KnowledgeBaseAPI.Infrastructure.Embeddings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Security.Claims;

namespace KnowledgeBaseAPI.Controllers;

[ApiController]
[Route("api/Document")]
[Authorize]
public class DocumentEmbeddingController : ControllerBase
{
    private readonly IChunkEmbeddingService _chunkEmbeddings;

    public DocumentEmbeddingController(IChunkEmbeddingService chunkEmbeddings)
    {
        _chunkEmbeddings = chunkEmbeddings;
    }

    /// <summary>
    /// Creates embeddings for every chunk of one of the user's documents that has none yet.
    /// Safe to call again after a failure: it continues where it stopped.
    /// </summary>
    [HttpPost("{id:int}/embed")]
    public async Task<ActionResult<EmbedDocumentResult>> Embed(int id, CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out var userId))
            return Unauthorized();

        var result = await _chunkEmbeddings.EmbedDocumentAsync(userId, id, cancellationToken);

        if (result is null)
            return NotFound(); // not found and not yours look the same

        if (!result.Completed)
        {
            var status = result.FailureStatusCode switch
            {
                429 => 429,
                409 => 409,
                _ => 502
            };
            return StatusCode(status, result); // the body still shows the progress made
        }

        return Ok(result);
    }

    // The user id claim can arrive as "sub" or as NameIdentifier, so both are checked.
    private bool TryGetUserId(out int userId)
    {
        var value = User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        return int.TryParse(value, out userId);
    }
}