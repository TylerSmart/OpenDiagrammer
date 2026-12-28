using System.Security.Claims;
using System.Text;
using App.API.Http;
using App.API.Hubs;
using App.Core.Boards;
using App.Core.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;

namespace App.API.Controllers;

[ApiController]
[Route("boards")]
[Authorize]
public sealed class BoardsController(
    IBoardService boardService,
    IBoardDiagramService boardDiagramService,
    IBoardShareLinkService boardShareLinkService,
    IBoardCommentService boardCommentService,
    IBoardCrdtRoomManager roomManager,
    IHubContext<BoardHub, IBoardClient> hubContext
) : ControllerBase
{
    private Guid CurrentUserId =>
        Guid.TryParse(
            User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value,
            out var id
        )
            ? id
            : throw new UnauthorizedAccessException();

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<BoardSummaryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetBoards(
        [FromQuery] bool includeAll = false,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var boards = await boardService.GetBoardsAsync(
                CurrentUserId,
                includeAll,
                cancellationToken
            );
            return Ok(boards);
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(BoardDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetBoardById(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var board = await boardService.GetBoardByIdAsync(CurrentUserId, id, cancellationToken);
            return board is not null ? Ok(board) : NotFound();
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
    }

    [HttpPost]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .BoardCreatorAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(BoardDetailDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CreateBoard(
        [FromBody] CreateBoardRequest request,
        CancellationToken cancellationToken
    )
    {
        var board = await boardService.CreateBoardAsync(CurrentUserId, request, cancellationToken);
        return CreatedAtAction(nameof(GetBoardById), new { id = board.Id }, board);
    }

    [HttpPut("{id:guid}")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    [ProducesResponseType(typeof(BoardDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> UpdateBoard(
        Guid id,
        [FromBody] UpdateBoardRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var board = await boardService.UpdateBoardAsync(
                CurrentUserId,
                id,
                request,
                cancellationToken
            );
            if (board is not null)
            {
                await hubContext
                    .Clients.Group($"board_{id}")
                    .ReceiveBoardModeUpdate(board.Mode, board.ThinkModeConfigJson);
                return Ok(board);
            }
            return NotFound();
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
    }

    [HttpPut("{id:guid}/canvas")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    [ProducesResponseType(typeof(BoardDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> UpdateCanvasData(
        Guid id,
        [FromBody] UpdateCanvasDataRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var board = await boardService.UpdateCanvasDataAsync(
                CurrentUserId,
                id,
                request,
                cancellationToken
            );
            return board is not null ? Ok(board) : NotFound();
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
    }

    [HttpGet("{id:guid}/crdt")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetCrdtState(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var state = await boardService.GetCrdtStateAsync(CurrentUserId, id, cancellationToken);
            return Ok(new { crdtState = state });
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
    }

    [HttpPut("{id:guid}/crdt")]
    [RequestSizeLimit(6 * 1024 * 1024)]
    [ProducesResponseType(typeof(BoardDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> UpdateCrdtState(
        Guid id,
        [FromBody] UpdateCrdtStateRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await roomManager.ApplyClientUpdateAsync(
                CurrentUserId,
                id,
                request.CrdtState,
                flushImmediately: true,
                cancellationToken
            );

            var board = await boardService.GetBoardByIdAsync(CurrentUserId, id, cancellationToken);
            if (board is null)
            {
                return NotFound();
            }

            if (request.CrdtState is { Length: > 0 })
            {
                await hubContext.Clients.Group($"board_{id}").ReceiveCrdtUpdate(request.CrdtState);
            }

            return Ok(board);
        }
        catch (NotFoundException)
        {
            return NotFound();
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
    }

    [HttpDelete("{id:guid}")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> DeleteBoard(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var deleted = await boardService.DeleteBoardAsync(CurrentUserId, id, cancellationToken);
            return deleted ? NoContent() : NotFound();
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
    }

    [HttpPost("{id:guid}/transfer-ownership")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> TransferOwnership(
        Guid id,
        [FromBody] TransferOwnershipRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            if (request.NewOwnerId == CurrentUserId)
            {
                return BadRequest(
                    new ProblemDetails
                    {
                        Status = StatusCodes.Status400BadRequest,
                        Title = "Invalid ownership transfer",
                        Detail = "You are already the owner of this board.",
                    }
                );
            }

            var success = await boardService.TransferOwnershipAsync(
                CurrentUserId,
                id,
                request.NewOwnerId,
                cancellationToken
            );
            return success
                ? Ok(new { message = "Ownership transferred successfully." })
                : NotFound();
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "User not found",
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpGet("{id:guid}/revisions")]
    [ProducesResponseType(typeof(IReadOnlyList<BoardRevisionSummaryDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetBoardRevisions(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var revisions = await boardService.GetBoardRevisionsAsync(
                CurrentUserId,
                id,
                cancellationToken
            );
            return Ok(revisions);
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpGet("{id:guid}/revisions/{revisionId:guid}")]
    [ProducesResponseType(typeof(BoardRevisionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetBoardRevisionById(
        Guid id,
        Guid revisionId,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var revision = await boardService.GetBoardRevisionByIdAsync(
                CurrentUserId,
                id,
                revisionId,
                cancellationToken
            );
            return revision is not null ? Ok(revision) : NotFound();
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
    }

    [HttpPost("{id:guid}/revisions")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(BoardRevisionDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> CreateBoardRevision(
        Guid id,
        [FromBody] CreateBoardRevisionRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var revision = await boardService.CreateBoardRevisionAsync(
                CurrentUserId,
                id,
                request,
                cancellationToken
            );
            return CreatedAtAction(
                nameof(GetBoardRevisionById),
                new { id, revisionId = revision.Id },
                revision
            );
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpPost("{id:guid}/revisions/{revisionId:guid}/restore")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(BoardDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> RestoreBoardRevision(
        Guid id,
        Guid revisionId,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var board = await boardDiagramService.RestoreRevisionWithRealtimeSyncBoardAsync(
                CurrentUserId,
                id,
                revisionId,
                cancellationToken
            );

            return board is not null ? Ok(board) : NotFound();
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpGet("{id:guid}/mermaid")]
    [ProducesResponseType(typeof(ExportMermaidResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ExportMermaid(
        Guid id,
        [FromQuery] string? type = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var result = await boardDiagramService.ExportMermaidAsync(
                CurrentUserId,
                id,
                type,
                cancellationToken
            );
            return Ok(result);
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Not found",
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("{id:guid}/import/mermaid")]
    [RequestSizeLimit(2 * 1024 * 1024)]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(DiagramMutationResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ImportMermaid(
        Guid id,
        [FromBody] ImportBoardMermaidRequest request,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var result = await boardDiagramService.ImportMermaidAsync(
                CurrentUserId,
                new ImportMermaidRequest(
                    MermaidCode: request.MermaidCode,
                    BoardId: id,
                    ReplaceExisting: request.ReplaceExisting,
                    Layout: request.Layout
                ),
                cancellationToken
            );
            return Ok(result);
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Not found",
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("{id:guid}/import/sql-erd")]
    [RequestSizeLimit(2 * 1024 * 1024)]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(DiagramMutationResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ImportSqlErd(
        Guid id,
        [FromBody] ImportBoardSqlErdRequest request,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var result = await boardDiagramService.ImportSqlErdAsync(
                CurrentUserId,
                new ImportSqlErdRequest(
                    SqlDdl: request.SqlDdl,
                    BoardId: id,
                    ReplaceExisting: request.ReplaceExisting,
                    Layout: request.Layout
                ),
                cancellationToken
            );
            return Ok(result);
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Not found",
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("{id:guid}/import/architecture")]
    [RequestSizeLimit(2 * 1024 * 1024)]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(DiagramMutationResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ImportArchitecture(
        Guid id,
        [FromBody] ImportBoardArchitectureRequest request,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var result = await boardDiagramService.ImportArchitectureSpecAsync(
                CurrentUserId,
                new ImportArchitectureSpecRequest(
                    SpecContent: request.SpecContent,
                    Format: request.Format,
                    BoardId: id,
                    ReplaceExisting: request.ReplaceExisting,
                    Layout: request.Layout
                ),
                cancellationToken
            );
            return Ok(result);
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Not found",
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpGet("{id:guid}/share-links")]
    [ProducesResponseType(typeof(IReadOnlyList<BoardShareLinkDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetShareLinks(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var links = await boardShareLinkService.GetShareLinksAsync(
                CurrentUserId,
                id,
                cancellationToken
            );
            return Ok(links);
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Not found",
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("{id:guid}/share-links")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(BoardShareLinkDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CreateShareLink(
        Guid id,
        [FromBody] CreateBoardShareLinkRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var created = await boardShareLinkService.CreateShareLinkAsync(
                CurrentUserId,
                id,
                request,
                cancellationToken
            );
            return StatusCode(StatusCodes.Status201Created, created);
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Not found",
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpDelete("{id:guid}/share-links/{shareLinkId:guid}")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RevokeShareLink(
        Guid id,
        Guid shareLinkId,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var revoked = await boardShareLinkService.RevokeShareLinkAsync(
                CurrentUserId,
                id,
                shareLinkId,
                cancellationToken
            );
            return revoked ? NoContent() : NotFound();
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Not found",
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("{id:guid}/think-mode/synthesize")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(ThinkModeSynthesisResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SynthesizeThinkMode(
        Guid id,
        [FromBody] SynthesizeThinkModeRequest? request = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var result = await boardDiagramService.SynthesizeThinkModeAsync(
                CurrentUserId,
                id,
                request,
                cancellationToken
            );
            return Ok(result);
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Not found",
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpGet("{id:guid}/thumbnail")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetBoardThumbnail(
        Guid id,
        [FromQuery] string? theme = "light",
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var isDark = string.Equals(theme, "dark", StringComparison.OrdinalIgnoreCase);
            var result = await boardDiagramService.GetBoardThumbnailSvgAsync(
                CurrentUserId,
                id,
                isDark,
                cancellationToken
            );
            if (result is null)
            {
                return NotFound();
            }

            if (!result.HasContent || string.IsNullOrEmpty(result.Svg))
            {
                return NoContent();
            }

            if (!string.IsNullOrEmpty(result.ETag))
            {
                Response.Headers.ETag = result.ETag;
                if (
                    Request
                        .Headers.IfNoneMatch.ToString()
                        .Contains(result.ETag, StringComparison.Ordinal)
                )
                {
                    return StatusCode(StatusCodes.Status304NotModified);
                }
            }

            Response.Headers.CacheControl = "private, max-age=30";
            Response.Headers.XContentTypeOptions = "nosniff";
            Response.Headers.ContentSecurityPolicy = "sandbox";
            return File(Encoding.UTF8.GetBytes(result.Svg), "image/svg+xml; charset=utf-8");
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
    }

    [HttpPost("{id:guid}/duplicate")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .BoardCreatorAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(BoardDetailDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DuplicateBoard(
        Guid id,
        [FromBody] DuplicateBoardRequest? request = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var copy = await boardService.DuplicateBoardAsync(
                CurrentUserId,
                id,
                request,
                cancellationToken
            );
            return copy is not null
                ? CreatedAtAction(nameof(GetBoardById), new { id = copy.Id }, copy)
                : NotFound();
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
    }

    [HttpPost("{id:guid}/favorite")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> FavoriteBoard(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var updated = await boardService.SetFavoriteAsync(
                CurrentUserId,
                id,
                isFavorite: true,
                cancellationToken
            );
            return updated ? Ok(new { boardId = id, isFavorite = true }) : NotFound();
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
    }

    [HttpDelete("{id:guid}/favorite")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UnfavoriteBoard(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var updated = await boardService.SetFavoriteAsync(
                CurrentUserId,
                id,
                isFavorite: false,
                cancellationToken
            );
            return updated ? Ok(new { boardId = id, isFavorite = false }) : NotFound();
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
    }

    [HttpGet("{id:guid}/revisions/{revisionId:guid}/svg")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetRevisionSvg(
        Guid id,
        Guid revisionId,
        [FromQuery] string? theme = "light",
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var isDark = string.Equals(theme, "dark", StringComparison.OrdinalIgnoreCase);
            var result = await boardDiagramService.GetRevisionSvgAsync(
                CurrentUserId,
                id,
                revisionId,
                isDark,
                cancellationToken
            );
            if (result is null)
            {
                return NotFound();
            }

            if (!result.HasContent || string.IsNullOrEmpty(result.Svg))
            {
                return NoContent();
            }

            if (!string.IsNullOrEmpty(result.ETag))
            {
                Response.Headers.ETag = result.ETag;
                if (
                    Request
                        .Headers.IfNoneMatch.ToString()
                        .Contains(result.ETag, StringComparison.Ordinal)
                )
                {
                    return StatusCode(StatusCodes.Status304NotModified);
                }
            }

            Response.Headers.CacheControl = "private, max-age=300";
            Response.Headers.XContentTypeOptions = "nosniff";
            Response.Headers.ContentSecurityPolicy = "sandbox";
            return File(Encoding.UTF8.GetBytes(result.Svg), "image/svg+xml; charset=utf-8");
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
    }

    [HttpPost("{id:guid}/revisions/{revisionId:guid}/restore-as-new")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .BoardCreatorAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(BoardDetailDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RestoreRevisionAsNewBoard(
        Guid id,
        Guid revisionId,
        [FromBody] RestoreRevisionAsNewBoardRequest? request = null,
        CancellationToken cancellationToken = default
    )
    {
        try
        {
            var created = await boardService.RestoreBoardRevisionAsNewBoardAsync(
                CurrentUserId,
                id,
                revisionId,
                request?.Name,
                cancellationToken
            );
            return created is not null
                ? CreatedAtAction(nameof(GetBoardById), new { id = created.Id }, created)
                : NotFound();
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
        catch (KeyNotFoundException)
        {
            return NotFound();
        }
    }

    [HttpGet("{id:guid}/comments")]
    [ProducesResponseType(typeof(IReadOnlyList<BoardCommentDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetComments(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            var comments = await boardCommentService.GetCommentsAsync(
                CurrentUserId,
                id,
                cancellationToken
            );
            return Ok(comments);
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Not found",
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("{id:guid}/comments")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(BoardCommentDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CreateComment(
        Guid id,
        [FromBody] CreateBoardCommentRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var created = await boardCommentService.CreateCommentAsync(
                CurrentUserId,
                id,
                request,
                cancellationToken
            );
            return StatusCode(StatusCodes.Status201Created, created);
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Not found",
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPatch("{id:guid}/comments/{commentId:guid}/resolve")]
    [ProducesResponseType(typeof(BoardCommentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SetCommentResolved(
        Guid id,
        Guid commentId,
        [FromBody] ResolveBoardCommentRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var updated = await boardCommentService.SetResolvedAsync(
                CurrentUserId,
                id,
                commentId,
                request.IsResolved,
                cancellationToken
            );
            return updated is not null ? Ok(updated) : NotFound();
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Not found",
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpDelete("{id:guid}/comments/{commentId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteComment(
        Guid id,
        Guid commentId,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var deleted = await boardCommentService.DeleteCommentAsync(
                CurrentUserId,
                id,
                commentId,
                cancellationToken
            );
            return deleted ? NoContent() : NotFound();
        }
        catch (ForbiddenException)
        {
            return Forbid();
        }
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Not found",
                    Detail = ex.Message,
                }
            );
        }
    }
}
