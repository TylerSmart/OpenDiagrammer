using System.ComponentModel.DataAnnotations;

namespace App.Core.Boards;

public sealed record BoardMemberDto(
    Guid Id,
    Guid BoardId,
    Guid UserId,
    string Username,
    string Email,
    BoardRole Role,
    DateTimeOffset CreatedAt
);

public sealed record BoardSummaryDto(
    Guid Id,
    string Name,
    string? Description,
    Guid OwnerId,
    string OwnerUsername,
    BoardRole UserRole,
    BoardBackgroundType BackgroundType,
    string? BackgroundColor,
    double BackgroundOpacity,
    BoardMode Mode,
    int MemberCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset ModifiedAt,
    bool IsFavorite = false
);

public sealed record BoardDetailDto(
    Guid Id,
    string Name,
    string? Description,
    Guid OwnerId,
    string OwnerUsername,
    BoardRole UserRole,
    BoardBackgroundType BackgroundType,
    string? BackgroundColor,
    double BackgroundOpacity,
    BoardMode Mode,
    string? ThinkModeConfigJson,
    string? CanvasDataJson,
    DateTimeOffset CreatedAt,
    DateTimeOffset ModifiedAt,
    IReadOnlyList<BoardMemberDto> Members,
    byte[]? CrdtState = null
);

public sealed record CreateBoardRequest(
    [Required, MinLength(1), MaxLength(200)] string Name,
    [MaxLength(2000)] string? Description,
    BoardBackgroundType? BackgroundType,
    [MaxLength(50)] string? BackgroundColor,
    [Range(0.0, 1.0)] double? BackgroundOpacity,
    string? CanvasDataJson = null
);

public sealed record DuplicateBoardRequest([MaxLength(200)] string? Name = null);

public sealed record RestoreRevisionAsNewBoardRequest([MaxLength(200)] string? Name = null);

public sealed record UpdateBoardRequest(
    [Required, MinLength(1), MaxLength(200)] string Name,
    [MaxLength(2000)] string? Description,
    BoardBackgroundType BackgroundType,
    [MaxLength(50)] string? BackgroundColor,
    [Range(0.0, 1.0)] double BackgroundOpacity,
    BoardMode Mode,
    [MaxLength(4000)] string? ThinkModeConfigJson,
    string? CanvasDataJson = null
);

public sealed record UpdateCanvasDataRequest(string? CanvasDataJson);

public sealed record UpdateCrdtStateRequest(byte[] CrdtState);

public sealed record UserPresenceDto(
    Guid UserId,
    string Username,
    string Color,
    BoardRole Role,
    bool IsTyping = false,
    string? ActiveSelectionId = null
);

public sealed record CanvasCursorDto(
    Guid UserId,
    string Username,
    string Color,
    double X,
    double Y
);

public sealed record CanvasViewportDto(
    Guid UserId,
    string Username,
    string Color,
    double PanX,
    double PanY,
    double Zoom
);

public sealed record TransferOwnershipRequest([Required] Guid NewOwnerId);

public sealed record AddBoardMemberRequest(
    [Required, MinLength(1), MaxLength(256)] string EmailOrUsername,
    [Required] BoardRole Role
);

public sealed record UpdateBoardMemberRoleRequest([Required] BoardRole Role);

public sealed record BoardRevisionSummaryDto(
    Guid Id,
    Guid BoardId,
    string Title,
    string? Description,
    Guid CreatedById,
    string CreatedByUsername,
    DateTimeOffset CreatedAt
);

public sealed record BoardRevisionDto(
    Guid Id,
    Guid BoardId,
    string Title,
    string? Description,
    Guid CreatedById,
    string CreatedByUsername,
    string? CanvasDataJson,
    byte[]? CrdtState,
    DateTimeOffset CreatedAt
);

public sealed record CreateBoardRevisionRequest(
    [Required, MinLength(1), MaxLength(200)] string Title,
    [MaxLength(2000)] string? Description = null
);
