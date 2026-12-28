using System.Text.RegularExpressions;
using App.Core.Authentication;
using App.Core.Boards;
using App.Core.Exceptions;
using App.Core.Notifications;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed partial class BoardCommentService(
    AppDbContext dbContext,
    IBoardRealtimeNotifier realtimeNotifier,
    INotificationService? notificationService = null
) : IBoardCommentService
{
    [GeneratedRegex(@"(?<![A-Za-z0-9_])@([A-Za-z0-9._-]{2,50})", RegexOptions.Compiled)]
    private static partial Regex MentionRegex();

    public async Task<IReadOnlyList<BoardCommentDto>> GetCommentsAsync(
        Guid userId,
        Guid boardId,
        CancellationToken cancellationToken = default
    )
    {
        var board = await dbContext
            .Boards.AsNoTracking()
            .Include(b => b.Members)
            .FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);

        if (board is null)
        {
            throw new NotFoundException($"Board '{boardId}' was not found.");
        }

        await EnsureCanViewBoardAsync(board, userId, cancellationToken);

        var comments = await dbContext
            .BoardComments.AsNoTracking()
            .Include(c => c.Author)
            .Include(c => c.ResolvedBy)
            .Where(c => c.BoardId == boardId)
            .OrderBy(c => c.CreatedAt)
            .ToListAsync(cancellationToken);

        return comments.Select(MapDto).ToList();
    }

    public async Task<BoardCommentDto> CreateCommentAsync(
        Guid userId,
        Guid boardId,
        CreateBoardCommentRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var body = request.Body?.Trim() ?? string.Empty;
        if (body.Length == 0 || body.Length > 2000)
        {
            throw new DomainValidationException(
                "Comment body must be between 1 and 2000 characters.",
                "Invalid comment body"
            );
        }

        if (!double.IsFinite(request.WorldX) || !double.IsFinite(request.WorldY))
        {
            throw new DomainValidationException(
                "Comment coordinates must be finite numbers.",
                "Invalid comment coordinates"
            );
        }

        var board = await dbContext
            .Boards.AsNoTracking()
            .Include(b => b.Owner)
            .Include(b => b.Members)
                .ThenInclude(m => m.User)
            .FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);

        if (board is null)
        {
            throw new NotFoundException($"Board '{boardId}' was not found.");
        }

        await EnsureCanViewBoardAsync(board, userId, cancellationToken);

        var author = await dbContext
            .Users.AsNoTracking()
            .FirstAsync(u => u.Id == userId, cancellationToken);

        Guid? rootParentId = null;
        var worldX = request.WorldX;
        var worldY = request.WorldY;
        var shapeId = string.IsNullOrWhiteSpace(request.ShapeId) ? null : request.ShapeId.Trim();

        if (request.ParentCommentId.HasValue)
        {
            var parent = await dbContext
                .BoardComments.AsNoTracking()
                .FirstOrDefaultAsync(
                    c => c.Id == request.ParentCommentId.Value && c.BoardId == boardId,
                    cancellationToken
                );
            if (parent is null)
            {
                throw new NotFoundException(
                    $"Parent comment '{request.ParentCommentId.Value}' was not found on this board."
                );
            }

            rootParentId = parent.ParentCommentId ?? parent.Id;
            worldX = parent.WorldX;
            worldY = parent.WorldY;
            shapeId = parent.ShapeId;
        }

        var comment = new BoardComment
        {
            Id = Guid.NewGuid(),
            BoardId = boardId,
            ParentCommentId = rootParentId,
            ShapeId = shapeId,
            WorldX = worldX,
            WorldY = worldY,
            Body = body,
            AuthorId = userId,
            IsResolved = false,
        };

        dbContext.BoardComments.Add(comment);
        await dbContext.SaveChangesAsync(cancellationToken);

        comment.Author = author;
        var dto = MapDto(comment);
        await realtimeNotifier.NotifyCommentCreatedAsync(boardId, dto, cancellationToken);

        if (notificationService is not null)
        {
            await NotifyMentionedMembersAsync(
                board,
                author,
                userId,
                rootParentId ?? comment.Id,
                body,
                cancellationToken
            );
        }

        return dto;
    }

    public async Task<BoardCommentDto?> SetResolvedAsync(
        Guid userId,
        Guid boardId,
        Guid commentId,
        bool isResolved,
        CancellationToken cancellationToken = default
    )
    {
        var board = await dbContext
            .Boards.AsNoTracking()
            .Include(b => b.Members)
            .FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);

        if (board is null)
        {
            throw new NotFoundException($"Board '{boardId}' was not found.");
        }

        var role = await EnsureCanViewBoardAsync(board, userId, cancellationToken);

        var target = await dbContext
            .BoardComments.Include(c => c.Author)
            .Include(c => c.ResolvedBy)
            .FirstOrDefaultAsync(c => c.Id == commentId && c.BoardId == boardId, cancellationToken);

        if (target is null)
        {
            return null;
        }

        if (target.ParentCommentId.HasValue)
        {
            target = await dbContext
                .BoardComments.Include(c => c.Author)
                .Include(c => c.ResolvedBy)
                .FirstOrDefaultAsync(
                    c => c.Id == target.ParentCommentId.Value && c.BoardId == boardId,
                    cancellationToken
                );
            if (target is null)
            {
                return null;
            }
        }

        var isAdmin = await IsInstanceAdminAsync(userId, cancellationToken);
        var canResolve =
            isAdmin
            || target.AuthorId == userId
            || role is BoardRole.Owner or BoardRole.Admin or BoardRole.Editor;

        if (!canResolve)
        {
            throw new ForbiddenException("You do not have permission to resolve this comment.");
        }

        if (isResolved)
        {
            target.IsResolved = true;
            target.ResolvedAt = DateTimeOffset.UtcNow;
            target.ResolvedById = userId;
            target.ResolvedBy = await dbContext
                .Users.AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        }
        else
        {
            target.IsResolved = false;
            target.ResolvedAt = null;
            target.ResolvedById = null;
            target.ResolvedBy = null;
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        var dto = MapDto(target);
        await realtimeNotifier.NotifyCommentUpdatedAsync(boardId, dto, cancellationToken);
        return dto;
    }

    public async Task<bool> DeleteCommentAsync(
        Guid userId,
        Guid boardId,
        Guid commentId,
        CancellationToken cancellationToken = default
    )
    {
        var board = await dbContext
            .Boards.AsNoTracking()
            .Include(b => b.Members)
            .FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);

        if (board is null)
        {
            throw new NotFoundException($"Board '{boardId}' was not found.");
        }

        var role = await EnsureCanViewBoardAsync(board, userId, cancellationToken);

        var comment = await dbContext.BoardComments.FirstOrDefaultAsync(
            c => c.Id == commentId && c.BoardId == boardId,
            cancellationToken
        );

        if (comment is null)
        {
            return false;
        }

        var isAdmin = await IsInstanceAdminAsync(userId, cancellationToken);
        var canDelete =
            isAdmin || comment.AuthorId == userId || role is BoardRole.Owner or BoardRole.Admin;

        if (!canDelete)
        {
            throw new ForbiddenException("You do not have permission to delete this comment.");
        }

        var replies = await dbContext
            .BoardComments.Where(c => c.ParentCommentId == comment.Id)
            .ToListAsync(cancellationToken);

        if (replies.Count > 0)
        {
            dbContext.BoardComments.RemoveRange(replies);
        }

        dbContext.BoardComments.Remove(comment);
        await dbContext.SaveChangesAsync(cancellationToken);

        await realtimeNotifier.NotifyCommentDeletedAsync(boardId, commentId, cancellationToken);
        return true;
    }

    private async Task NotifyMentionedMembersAsync(
        Board board,
        User author,
        Guid authorId,
        Guid rootCommentId,
        string body,
        CancellationToken cancellationToken
    )
    {
        var matches = MentionRegex().Matches(body);
        if (matches.Count == 0)
        {
            return;
        }

        var mentionedNames = matches
            .Select(m => m.Groups[1].Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var candidates = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        if (board.Owner is not null)
        {
            candidates[board.Owner.Username] = board.Owner.Id;
        }

        foreach (var member in board.Members)
        {
            if (member.User is not null)
            {
                candidates[member.User.Username] = member.User.Id;
            }
        }

        var recipientIds = new List<Guid>();
        foreach (var name in mentionedNames)
        {
            if (candidates.TryGetValue(name, out var uid) && uid != authorId)
            {
                recipientIds.Add(uid);
            }
        }

        if (recipientIds.Count == 0)
        {
            return;
        }

        try
        {
            var preview = body.Length > 240 ? body[..237] + "..." : body;
            await notificationService!.NotifyUsersAsync(
                recipientIds.Distinct(),
                new BroadcastNotificationInput(
                    Type: NotificationType.General,
                    Title: $"{author.Username} mentioned you on \"{board.Name}\"",
                    Body: preview,
                    ActionUrl: $"/board/{board.Id}?comment={rootCommentId}",
                    DeduplicationKey: null,
                    BridgeToWebPush: true,
                    PushTag: $"opendiagrammer-comment-{rootCommentId}"
                ),
                cancellationToken
            );
        }
        catch
        {
            // Notification failures must not block comment creation
        }
    }

    private async Task<BoardRole?> EnsureCanViewBoardAsync(
        Board board,
        Guid userId,
        CancellationToken cancellationToken
    )
    {
        if (board.OwnerId == userId)
        {
            return BoardRole.Owner;
        }

        var member = board.Members.FirstOrDefault(m => m.UserId == userId);
        if (member is not null)
        {
            return member.Role;
        }

        if (await IsInstanceAdminAsync(userId, cancellationToken))
        {
            return BoardRole.Admin;
        }

        throw new ForbiddenException(
            "You do not have permission to access comments on this board."
        );
    }

    private async Task<bool> IsInstanceAdminAsync(Guid userId, CancellationToken cancellationToken)
    {
        var caller = await dbContext
            .Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.IsAdmin, u.Role })
            .FirstOrDefaultAsync(cancellationToken);

        return caller is not null
            && (
                caller.IsAdmin
                || string.Equals(caller.Role, AppRoles.Admin, StringComparison.OrdinalIgnoreCase)
            );
    }

    private static BoardCommentDto MapDto(BoardComment c) =>
        new(
            Id: c.Id,
            BoardId: c.BoardId,
            ParentCommentId: c.ParentCommentId,
            ShapeId: c.ShapeId,
            WorldX: c.WorldX,
            WorldY: c.WorldY,
            Body: c.Body,
            AuthorId: c.AuthorId,
            AuthorUsername: c.Author?.Username ?? "Unknown",
            IsResolved: c.IsResolved,
            ResolvedAt: c.ResolvedAt,
            ResolvedById: c.ResolvedById,
            ResolvedByUsername: c.ResolvedBy?.Username,
            CreatedAt: c.CreatedAt,
            ModifiedAt: c.ModifiedAt
        );
}
