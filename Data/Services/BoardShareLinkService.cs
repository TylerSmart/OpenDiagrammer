using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using App.Core.Authentication;
using App.Core.Boards;
using App.Core.Exceptions;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class BoardShareLinkService(
    AppDbContext dbContext,
    IYDotNetDiagramCodec codec,
    IBoardImageRenderer imageRenderer,
    IBoardCrdtRoomManager? roomManager = null
) : IBoardShareLinkService
{
    public async Task<IReadOnlyList<BoardShareLinkDto>> GetShareLinksAsync(
        Guid userId,
        Guid boardId,
        CancellationToken cancellationToken = default
    )
    {
        await EnsureCanManageShareLinksAsync(userId, boardId, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var links = await dbContext
            .BoardShareLinks.AsNoTracking()
            .Include(l => l.CreatedByUser)
            .Where(l => l.BoardId == boardId)
            .OrderByDescending(l => l.CreatedAt)
            .ToListAsync(cancellationToken);

        return links.Select(l => ToDto(l, now)).ToList();
    }

    public async Task<BoardShareLinkDto> CreateShareLinkAsync(
        Guid userId,
        Guid boardId,
        CreateBoardShareLinkRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var user = await EnsureCanManageShareLinksAsync(userId, boardId, cancellationToken);

        string? label = null;
        if (!string.IsNullOrWhiteSpace(request.Label))
        {
            label = request.Label.Trim();
            if (label.Length > 160)
            {
                throw new DomainValidationException(
                    "Share link label must be 160 characters or fewer.",
                    "Invalid share link label"
                );
            }
        }

        string? frameId = null;
        if (!string.IsNullOrWhiteSpace(request.FrameId))
        {
            frameId = request.FrameId.Trim();
            if (frameId.Length > 120)
            {
                throw new DomainValidationException(
                    "Frame ID must be 120 characters or fewer.",
                    "Invalid frame ID"
                );
            }
        }

        DateTimeOffset? expiresAt = null;
        var now = DateTimeOffset.UtcNow;
        if (request.ExpiresInDays.HasValue)
        {
            if (request.ExpiresInDays.Value is < 1 or > 3650)
            {
                throw new DomainValidationException(
                    "ExpiresInDays must be between 1 and 3650 days.",
                    "Invalid expiration"
                );
            }
            expiresAt = now.AddDays(request.ExpiresInDays.Value);
        }
        else if (request.ExpiresAt.HasValue)
        {
            if (request.ExpiresAt.Value <= now)
            {
                throw new DomainValidationException(
                    "Expiration date must be in the future.",
                    "Invalid expiration"
                );
            }
            expiresAt = request.ExpiresAt.Value;
        }

        var entity = new BoardShareLink
        {
            Id = Guid.NewGuid(),
            BoardId = boardId,
            Token = GenerateToken(),
            Label = label,
            FrameId = frameId,
            AllowEmbed = request.AllowEmbed,
            ExpiresAt = expiresAt,
            CreatedById = userId,
        };

        dbContext.BoardShareLinks.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);

        entity.CreatedByUser = user;
        return ToDto(entity, now);
    }

    public async Task<bool> RevokeShareLinkAsync(
        Guid userId,
        Guid boardId,
        Guid shareLinkId,
        CancellationToken cancellationToken = default
    )
    {
        await EnsureCanManageShareLinksAsync(userId, boardId, cancellationToken);

        var link = await dbContext.BoardShareLinks.FirstOrDefaultAsync(
            l => l.Id == shareLinkId && l.BoardId == boardId,
            cancellationToken
        );

        if (link is null)
        {
            return false;
        }

        if (link.RevokedAt is null)
        {
            link.RevokedAt = DateTimeOffset.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        return true;
    }

    public async Task<PublicSharedBoardDto?> GetPublicBoardAsync(
        string token,
        CancellationToken cancellationToken = default
    )
    {
        var link = await FindActiveLinkAsync(token, cancellationToken);
        if (link is null)
        {
            return null;
        }

        var board = link.Board;
        var diagram = await ReadSanitizedPublicDiagramAsync(board, link.FrameId, cancellationToken);
        var json = codec.SerializeDiagramJson(diagram);

        return new PublicSharedBoardDto(
            BoardId: board.Id,
            BoardName: board.Name,
            Description: board.Description,
            BackgroundType: board.BackgroundType,
            BackgroundColor: board.BackgroundColor,
            BackgroundOpacity: board.BackgroundOpacity,
            FrameId: link.FrameId,
            AllowEmbed: link.AllowEmbed,
            CanvasDataJson: json,
            ModifiedAt: board.ModifiedAt
        );
    }

    public async Task<PublicSharedSvgResultDto?> RenderPublicSvgAsync(
        string token,
        string? frameId = null,
        bool isDark = false,
        bool transparentBackground = false,
        CancellationToken cancellationToken = default
    )
    {
        var link = await FindActiveLinkAsync(token, cancellationToken);
        if (link is null)
        {
            return null;
        }

        var board = link.Board;
        var effectiveFrameId = !string.IsNullOrWhiteSpace(link.FrameId)
            ? link.FrameId
            : (string.IsNullOrWhiteSpace(frameId) ? null : frameId.Trim());

        var diagram = await ReadSanitizedPublicDiagramAsync(board, link.FrameId, cancellationToken);
        var (width, height, svg) = BoardSvgExporter.ExportSvg(
            diagram,
            effectiveFrameId,
            isDark,
            transparentBackground
        );

        var etag = ComputeETag(Encoding.UTF8.GetBytes(svg));
        return new PublicSharedSvgResultDto(
            BoardName: board.Name,
            FrameId: effectiveFrameId,
            Width: width,
            Height: height,
            Svg: svg,
            ETag: etag,
            ModifiedAt: board.ModifiedAt
        );
    }

    public async Task<PublicSharedPngResultDto?> RenderPublicPngAsync(
        string token,
        string? frameId = null,
        bool isDark = false,
        bool transparentBackground = false,
        double scale = 1.5,
        int maxDimension = 1600,
        CancellationToken cancellationToken = default
    )
    {
        var link = await FindActiveLinkAsync(token, cancellationToken);
        if (link is null)
        {
            return null;
        }

        var board = link.Board;
        var effectiveFrameId = !string.IsNullOrWhiteSpace(link.FrameId)
            ? link.FrameId
            : (string.IsNullOrWhiteSpace(frameId) ? null : frameId.Trim());

        var clampedScale = Math.Clamp(scale, 0.25, 3.0);
        var clampedMax = Math.Clamp(maxDimension, 256, 2400);

        var diagram = await ReadSanitizedPublicDiagramAsync(board, link.FrameId, cancellationToken);
        var (width, height, svg) = BoardSvgExporter.ExportSvg(
            diagram,
            effectiveFrameId,
            isDark,
            transparentBackground
        );

        var rendered = imageRenderer.RenderSvgToPng(svg, width, height, clampedScale, clampedMax);
        var etag = ComputeETag(rendered.ImageBytes);

        return new PublicSharedPngResultDto(
            BoardName: board.Name,
            FrameId: effectiveFrameId,
            PixelWidth: rendered.PixelWidth,
            PixelHeight: rendered.PixelHeight,
            MimeType: rendered.MimeType,
            ImageBytes: rendered.ImageBytes,
            ETag: etag,
            ModifiedAt: board.ModifiedAt
        );
    }

    private async Task<BoardShareLink?> FindActiveLinkAsync(
        string token,
        CancellationToken cancellationToken
    )
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var trimmed = token.Trim();
        if (trimmed.Length > 128)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        return await dbContext
            .BoardShareLinks.AsNoTracking()
            .Include(l => l.Board)
            .FirstOrDefaultAsync(
                l =>
                    l.Token == trimmed
                    && l.RevokedAt == null
                    && (l.ExpiresAt == null || l.ExpiresAt > now),
                cancellationToken
            );
    }

    private async Task<CanvasDiagramDataDto> ReadSanitizedPublicDiagramAsync(
        Board board,
        string? enforcedFrameId,
        CancellationToken cancellationToken
    )
    {
        var crdtState = board.CrdtState;
        var canvasDataJson = board.CanvasDataJson;
        if (roomManager is not null)
        {
            (crdtState, canvasDataJson) = await roomManager.GetLatestStateAsync(
                board.Id,
                crdtState,
                canvasDataJson,
                cancellationToken
            );
        }

        var diagram = codec.ReadDiagram(crdtState, canvasDataJson);
        var shapes = diagram.Shapes;
        var connections = diagram.Connections;

        if (ShouldMaskBlindThinkMode(board))
        {
            shapes = shapes
                .Select(s =>
                    s.Type == "sticky-note"
                        ? s with
                        {
                            Text = "••••••",
                            AuthorName = null,
                            ShowAuthor = false,
                        }
                        : s
                )
                .ToList();
        }
        else if (IsAnonymousThinkMode(board))
        {
            shapes = shapes
                .Select(s =>
                    s.Type == "sticky-note" ? s with { AuthorName = null, ShowAuthor = false } : s
                )
                .ToList();
        }

        if (!string.IsNullOrWhiteSpace(enforcedFrameId))
        {
            var frame = shapes.FirstOrDefault(s => s.Id == enforcedFrameId && s.Type == "frame");
            if (frame is not null)
            {
                var keptShapes = shapes
                    .Where(s =>
                    {
                        if (s.Id == frame.Id)
                        {
                            return true;
                        }
                        var cx = s.X + s.Width / 2.0;
                        var cy = s.Y + s.Height / 2.0;
                        return cx >= frame.X
                            && cx <= frame.X + frame.Width
                            && cy >= frame.Y
                            && cy <= frame.Y + frame.Height;
                    })
                    .ToList();
                var keptIds = keptShapes.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
                shapes = keptShapes;
                connections = connections
                    .Where(c =>
                        keptIds.Contains(c.SourceShapeId)
                        && (c.TargetShapeId is null || keptIds.Contains(c.TargetShapeId))
                    )
                    .ToList();
            }
            else
            {
                shapes = [];
                connections = [];
            }
        }

        return new CanvasDiagramDataDto(shapes, connections);
    }

    private async Task<User> EnsureCanManageShareLinksAsync(
        Guid userId,
        Guid boardId,
        CancellationToken cancellationToken
    )
    {
        var board = await dbContext
            .Boards.Include(b => b.Members)
            .FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);

        if (board is null)
        {
            throw new NotFoundException($"Board '{boardId}' was not found.");
        }

        var user = await dbContext.Users.FirstAsync(u => u.Id == userId, cancellationToken);
        var member = board.Members.FirstOrDefault(m => m.UserId == userId);

        var boardRole =
            board.OwnerId == userId ? BoardRole.Owner
            : member is not null ? member.Role
            : user.IsAdmin ? BoardRole.Admin
            : (BoardRole?)null;

        if (boardRole is not (BoardRole.Owner or BoardRole.Admin))
        {
            throw new ForbiddenException(
                "Only board owners and admins can manage public share links."
            );
        }

        return user;
    }

    private static bool IsAnonymousThinkMode(Board board)
    {
        if (
            board.Mode != BoardMode.ThinkMode
            || string.IsNullOrWhiteSpace(board.ThinkModeConfigJson)
        )
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(board.ThinkModeConfigJson);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("anonymousStickies", out var anonEl)
                && anonEl.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool ShouldMaskBlindThinkMode(Board board)
    {
        if (
            board.Mode != BoardMode.ThinkMode
            || string.IsNullOrWhiteSpace(board.ThinkModeConfigJson)
        )
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(board.ThinkModeConfigJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            var hideOthers =
                doc.RootElement.TryGetProperty("hideOthersWriting", out var hideEl)
                && hideEl.ValueKind == JsonValueKind.True;
            var revealed =
                doc.RootElement.TryGetProperty("facilitatorReveal", out var revealEl)
                && revealEl.ValueKind == JsonValueKind.True;

            return hideOthers && !revealed;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string GenerateToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    private static string ComputeETag(byte[] data)
    {
        var hash = SHA256.HashData(data);
        return $"\"sha256-{Convert.ToHexStringLower(hash)[..32]}\"";
    }

    private static BoardShareLinkDto ToDto(BoardShareLink link, DateTimeOffset now)
    {
        var isActive = link.RevokedAt is null && (link.ExpiresAt is null || link.ExpiresAt > now);
        return new BoardShareLinkDto(
            Id: link.Id,
            BoardId: link.BoardId,
            Token: link.Token,
            Label: link.Label,
            FrameId: link.FrameId,
            AllowEmbed: link.AllowEmbed,
            ExpiresAt: link.ExpiresAt,
            RevokedAt: link.RevokedAt,
            CreatedById: link.CreatedById,
            CreatedByUsername: link.CreatedByUser?.Username ?? link.CreatedBy,
            CreatedAt: link.CreatedAt,
            IsActive: isActive
        );
    }
}
