namespace App.Core.Boards;

public sealed record BoardShareLinkDto(
    Guid Id,
    Guid BoardId,
    string Token,
    string? Label,
    string? FrameId,
    bool AllowEmbed,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? RevokedAt,
    Guid CreatedById,
    string CreatedByUsername,
    DateTimeOffset CreatedAt,
    bool IsActive
);

public sealed record CreateBoardShareLinkRequest(
    string? Label = null,
    string? FrameId = null,
    bool AllowEmbed = true,
    DateTimeOffset? ExpiresAt = null,
    int? ExpiresInDays = null
);

public sealed record PublicSharedBoardDto(
    Guid BoardId,
    string BoardName,
    string? Description,
    BoardBackgroundType BackgroundType,
    string? BackgroundColor,
    double BackgroundOpacity,
    string? FrameId,
    bool AllowEmbed,
    string? CanvasDataJson,
    DateTimeOffset ModifiedAt
);

public sealed record PublicSharedSvgResultDto(
    string BoardName,
    string? FrameId,
    int Width,
    int Height,
    string Svg,
    string ETag,
    DateTimeOffset ModifiedAt
);

public sealed record PublicSharedPngResultDto(
    string BoardName,
    string? FrameId,
    int PixelWidth,
    int PixelHeight,
    string MimeType,
    byte[] ImageBytes,
    string ETag,
    DateTimeOffset ModifiedAt
);
