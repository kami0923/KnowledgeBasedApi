using System.IdentityModel.Tokens.Jwt;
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
public class DocumentController : ControllerBase
{
    private readonly IDocumentService _documentService;
    private readonly IDocumentQaService _documentQaService;

    public DocumentController(
        IDocumentService documentService,
        IDocumentQaService documentQaService)
    {
        _documentService = documentService;
        _documentQaService = documentQaService;
    }

    private int GetCurrentUserId()
    {
        // Depending on JWT handler settings, the user id claim arrives either as
        // "sub" (its original name) or renamed to ClaimTypes.NameIdentifier.
        var value = User.FindFirstValue(JwtRegisteredClaimNames.Sub)
                    ?? User.FindFirstValue(ClaimTypes.NameIdentifier);

        if (!int.TryParse(value, out var userId))
        {
            var claimTypes = string.Join(", ", User.Claims.Select(c => c.Type));
            throw new InvalidOperationException(
                $"The token has no valid user id claim. Claim types present: {claimTypes}");
        }

        return userId;
    }

    [HttpPost("upload")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(10 * 1024 * 1024)] // 10 MB, matches DocumentService's limit
    public async Task<ActionResult<DocumentResponseDto>> Upload(IFormFile file, [FromForm] string? title)
    {
        if (file == null || file.Length == 0)
            return BadRequest(new { message = "No file was provided." });

        try
        {
            var userId = GetCurrentUserId();
            using var stream = file.OpenReadStream();
            var result = await _documentService.UploadAsync(stream, file.FileName, file.ContentType, title, userId);
            return Ok(result);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    [HttpGet]
    public async Task<ActionResult<List<DocumentResponseDto>>> GetAll()
    {
        var userId = GetCurrentUserId();
        var documents = await _documentService.GetAllForUserAsync(userId);
        return Ok(documents);
    }

    [HttpGet("{id}/download")]
    public async Task<IActionResult> Download(int id)
    {
        var userId = GetCurrentUserId();
        var result = await _documentService.DownloadAsync(id, userId);

        if (result == null)
            return NotFound(new { message = "Document not found." });

        var (stream, fileName, contentType) = result.Value;
        return File(stream, contentType, fileName);
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Delete(int id)
    {
        var userId = GetCurrentUserId();
        var deleted = await _documentService.DeleteAsync(id, userId);

        if (!deleted)
            return NotFound(new { message = "Document not found." });

        return NoContent();
    }

    [HttpPost("{id}/reindex")]
    public async Task<ActionResult<DocumentResponseDto>> Reindex(int id)
    {
        var userId = GetCurrentUserId();
        var result = await _documentService.ReindexAsync(id, userId);

        if (result == null)
            return NotFound(new { message = "Document not found." });

        return Ok(result);
    }

    [HttpGet("{id}/chunks")]
    public async Task<ActionResult<DocumentChunksResultDto>> GetChunks(
        int id,
        [FromQuery] string? contains,
        [FromQuery] int skip = 0,
        [FromQuery] int take = 20,
        [FromQuery] bool fullText = false)
    {
        var userId = GetCurrentUserId();
        var result = await _documentService.GetChunksAsync(id, userId, contains, skip, take, fullText);

        if (result == null)
            return NotFound(new { message = "Document not found." });

        return Ok(result);
    }

    [HttpPost("{id}/ask")]
    public async Task<ActionResult<DocumentAnswerDto>> Ask(
        int id,
        AskDocumentRequestDto request,
        CancellationToken cancellationToken)
    {
        try
        {
            var userId = GetCurrentUserId();
            var result = await _documentQaService.AskAsync(id, userId, request.Question, cancellationToken);

            if (result == null)
                return NotFound(new { message = "Document not found." });

            return Ok(result);
        }
        catch (DocumentQuestionException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (AiServiceException ex)
        {
            var status = ex.StatusCode == 429
                ? StatusCodes.Status429TooManyRequests
                : StatusCodes.Status502BadGateway;

            return StatusCode(status, new { message = ex.Message });
        }
    }
}