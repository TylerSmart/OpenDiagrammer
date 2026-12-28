namespace App.Core.Boards;

public interface IBoardService
{
    Task<IReadOnlyList<BoardSummaryDto>> GetBoardsAsync(
        Guid userId,
        bool includeAll = false,
        CancellationToken cancellationToken = default
    );

    Task<BoardDetailDto?> GetBoardByIdAsync(
        Guid userId,
        Guid boardId,
        CancellationToken cancellationToken = default
    );

    Task<BoardDetailDto> CreateBoardAsync(
        Guid userId,
        CreateBoardRequest request,
        CancellationToken cancellationToken = default
    );

    Task<BoardDetailDto?> UpdateBoardAsync(
        Guid userId,
        Guid boardId,
        UpdateBoardRequest request,
        CancellationToken cancellationToken = default
    );

    Task<BoardDetailDto?> UpdateCanvasDataAsync(
        Guid userId,
        Guid boardId,
        UpdateCanvasDataRequest request,
        CancellationToken cancellationToken = default
    );

    Task<BoardDetailDto?> UpdateCrdtStateAsync(
        Guid userId,
        Guid boardId,
        UpdateCrdtStateRequest request,
        CancellationToken cancellationToken = default
    );

    Task<byte[]?> GetCrdtStateAsync(
        Guid userId,
        Guid boardId,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteBoardAsync(
        Guid userId,
        Guid boardId,
        CancellationToken cancellationToken = default
    );

    Task<bool> TransferOwnershipAsync(
        Guid userId,
        Guid boardId,
        Guid newOwnerId,
        CancellationToken cancellationToken = default
    );

    Task<IReadOnlyList<BoardRevisionSummaryDto>> GetBoardRevisionsAsync(
        Guid userId,
        Guid boardId,
        CancellationToken cancellationToken = default
    );

    Task<BoardRevisionDto?> GetBoardRevisionByIdAsync(
        Guid userId,
        Guid boardId,
        Guid revisionId,
        CancellationToken cancellationToken = default
    );

    Task<BoardRevisionDto> CreateBoardRevisionAsync(
        Guid userId,
        Guid boardId,
        CreateBoardRevisionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<BoardDetailDto?> RestoreBoardRevisionAsync(
        Guid userId,
        Guid boardId,
        Guid revisionId,
        CancellationToken cancellationToken = default
    );

    Task<BoardDetailDto?> DuplicateBoardAsync(
        Guid userId,
        Guid boardId,
        DuplicateBoardRequest? request = null,
        CancellationToken cancellationToken = default
    );

    Task<bool> SetFavoriteAsync(
        Guid userId,
        Guid boardId,
        bool isFavorite,
        CancellationToken cancellationToken = default
    );

    Task<BoardDetailDto?> RestoreBoardRevisionAsNewBoardAsync(
        Guid userId,
        Guid boardId,
        Guid revisionId,
        string? newBoardName = null,
        CancellationToken cancellationToken = default
    );
}
