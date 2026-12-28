using System.ComponentModel.DataAnnotations;

namespace App.Core.Boards;

public sealed record BoardCommentDto(
    Guid Id,
    Guid BoardId,
    Guid? ParentCommentId,
    string? ShapeId,
    double WorldX,
    double WorldY,
    string Body,
    Guid AuthorId,
    string AuthorUsername,
    bool IsResolved,
    DateTimeOffset? ResolvedAt,
    Guid? ResolvedById,
    string? ResolvedByUsername,
    DateTimeOffset CreatedAt,
    DateTimeOffset ModifiedAt
);

public sealed record CreateBoardCommentRequest(
    [Required, MinLength(1), MaxLength(2000)] string Body,
    double WorldX = 0,
    double WorldY = 0,
    Guid? ParentCommentId = null,
    [MaxLength(128)] string? ShapeId = null
);

public sealed record ResolveBoardCommentRequest(bool IsResolved);
