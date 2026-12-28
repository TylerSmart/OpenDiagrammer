namespace App.Core.Boards;

public interface IBoardShareLinkService
{
    Task<IReadOnlyList<BoardShareLinkDto>> GetShareLinksAsync(
        Guid userId,
        Guid boardId,
        CancellationToken cancellationToken = default
    );

    Task<BoardShareLinkDto> CreateShareLinkAsync(
        Guid userId,
        Guid boardId,
        CreateBoardShareLinkRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> RevokeShareLinkAsync(
        Guid userId,
        Guid boardId,
        Guid shareLinkId,
        CancellationToken cancellationToken = default
    );

    Task<PublicSharedBoardDto?> GetPublicBoardAsync(
        string token,
        CancellationToken cancellationToken = default
    );

    Task<PublicSharedSvgResultDto?> RenderPublicSvgAsync(
        string token,
        string? frameId = null,
        bool isDark = false,
        bool transparentBackground = false,
        CancellationToken cancellationToken = default
    );

    Task<PublicSharedPngResultDto?> RenderPublicPngAsync(
        string token,
        string? frameId = null,
        bool isDark = false,
        bool transparentBackground = false,
        double scale = 1.5,
        int maxDimension = 1600,
        CancellationToken cancellationToken = default
    );
}
