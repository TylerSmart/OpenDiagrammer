namespace App.Core.Boards;

public sealed record SerializedBoardMutation<TResult>(
    TResult Result,
    byte[]? NewCrdtState,
    string? NewCanvasDataJson,
    bool Persist
);

public interface IBoardCrdtRoomManager
{
    Task<(byte[]? CrdtState, string? CanvasDataJson)> GetLatestStateAsync(
        Guid boardId,
        byte[]? dbCrdtState,
        string? dbCanvasDataJson,
        CancellationToken cancellationToken = default
    );

    Task<byte[]> ApplyClientUpdateAsync(
        Guid userId,
        Guid boardId,
        byte[] update,
        bool flushImmediately = false,
        CancellationToken cancellationToken = default
    );

    Task<TResult> ExecuteSerializedAsync<TResult>(
        Guid boardId,
        Func<byte[]?, string?, CancellationToken, Task<SerializedBoardMutation<TResult>>> action,
        CancellationToken cancellationToken = default
    );

    Task<BoardDetailDto?> UpdateCanvasDataAsync(
        Guid userId,
        Guid boardId,
        string? canvasDataJson,
        CancellationToken cancellationToken = default
    );

    Task RegisterConnectionAsync(Guid boardId, CancellationToken cancellationToken = default);

    Task UnregisterConnectionAsync(Guid boardId, CancellationToken cancellationToken = default);

    Task FlushBoardAsync(Guid boardId, CancellationToken cancellationToken = default);

    Task FlushAllAsync(CancellationToken cancellationToken = default);

    void InvalidateBoard(Guid boardId);
}
