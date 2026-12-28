namespace App.Core.Boards;

public interface IBoardCommentService
{
    Task<IReadOnlyList<BoardCommentDto>> GetCommentsAsync(
        Guid userId,
        Guid boardId,
        CancellationToken cancellationToken = default
    );

    Task<BoardCommentDto> CreateCommentAsync(
        Guid userId,
        Guid boardId,
        CreateBoardCommentRequest request,
        CancellationToken cancellationToken = default
    );

    Task<BoardCommentDto?> SetResolvedAsync(
        Guid userId,
        Guid boardId,
        Guid commentId,
        bool isResolved,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteCommentAsync(
        Guid userId,
        Guid boardId,
        Guid commentId,
        CancellationToken cancellationToken = default
    );
}
