using App.Core.Boards;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace App.API.Controllers;

[ApiController]
[Route("public/share")]
[AllowAnonymous]
public sealed class PublicShareController(IBoardShareLinkService shareLinkService) : ControllerBase
{
    [HttpGet("{token}")]
    [ProducesResponseType(typeof(PublicSharedBoardDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPublicBoard(
        string token,
        CancellationToken cancellationToken = default
    )
    {
        var board = await shareLinkService.GetPublicBoardAsync(token, cancellationToken);
        if (board is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "no-store";
        return Ok(board);
    }

    [HttpGet("{token}/svg")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPublicSvg(
        string token,
        [FromQuery] string? frame = null,
        [FromQuery] string theme = "light",
        [FromQuery] bool transparent = false,
        CancellationToken cancellationToken = default
    )
    {
        var normalizedTheme = theme?.Trim().ToLowerInvariant() ?? "light";
        if (normalizedTheme is not ("light" or "dark"))
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Invalid theme",
                    Detail = $"Unknown theme '{theme}'. Valid options: light, dark.",
                }
            );
        }

        var result = await shareLinkService.RenderPublicSvgAsync(
            token,
            frame,
            isDark: normalizedTheme == "dark",
            transparentBackground: transparent,
            cancellationToken: cancellationToken
        );

        if (result is null)
        {
            return NotFound();
        }

        Response.Headers.ETag = result.ETag;
        Response.Headers.CacheControl = "public, max-age=30, stale-while-revalidate=60";
        Response.Headers.XContentTypeOptions = "nosniff";
        Response.Headers.ContentSecurityPolicy = "sandbox";

        if (IfNoneMatchContains(result.ETag))
        {
            return StatusCode(StatusCodes.Status304NotModified);
        }

        return Content(result.Svg, "image/svg+xml; charset=utf-8");
    }

    [HttpGet("{token}/png")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status304NotModified)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetPublicPng(
        string token,
        [FromQuery] string? frame = null,
        [FromQuery] string theme = "light",
        [FromQuery] bool transparent = false,
        [FromQuery] double scale = 1.5,
        [FromQuery] int maxDimension = 1600,
        CancellationToken cancellationToken = default
    )
    {
        var normalizedTheme = theme?.Trim().ToLowerInvariant() ?? "light";
        if (normalizedTheme is not ("light" or "dark"))
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = "Invalid theme",
                    Detail = $"Unknown theme '{theme}'. Valid options: light, dark.",
                }
            );
        }

        var result = await shareLinkService.RenderPublicPngAsync(
            token,
            frame,
            isDark: normalizedTheme == "dark",
            transparentBackground: transparent,
            scale: scale,
            maxDimension: maxDimension,
            cancellationToken: cancellationToken
        );

        if (result is null)
        {
            return NotFound();
        }

        Response.Headers.ETag = result.ETag;
        Response.Headers.CacheControl = "public, max-age=30, stale-while-revalidate=60";
        Response.Headers.XContentTypeOptions = "nosniff";

        if (IfNoneMatchContains(result.ETag))
        {
            return StatusCode(StatusCodes.Status304NotModified);
        }

        return File(result.ImageBytes, result.MimeType);
    }

    private bool IfNoneMatchContains(string etag)
    {
        var headerValues = Request.Headers.IfNoneMatch;
        if (headerValues.Count == 0)
        {
            return false;
        }

        foreach (var raw in headerValues)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }
            foreach (
                var part in raw.Split(
                    ',',
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                )
            )
            {
                if (string.Equals(part, etag, StringComparison.Ordinal) || part == "*")
                {
                    return true;
                }
            }
        }

        return false;
    }
}
