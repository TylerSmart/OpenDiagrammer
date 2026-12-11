namespace App.Core.Boards;

public interface IBoardRealtimeNotifier
{
    Task NotifyCrdtUpdateAsync(
        Guid boardId,
        byte[] crdtUpdate,
        CancellationToken cancellationToken = default
    );

    Task NotifyBoardModeUpdateAsync(
        Guid boardId,
        BoardMode mode,
        string? thinkModeConfigJson,
        CancellationToken cancellationToken = default
    );

    Task NotifyMemberRoleUpdatedAsync(
        Guid boardId,
        Guid userId,
        BoardRole newRole,
        CancellationToken cancellationToken = default
    );

    Task NotifyMemberEvictedAsync(
        Guid boardId,
        Guid userId,
        CancellationToken cancellationToken = default
    );
}

public sealed class NullBoardRealtimeNotifier : IBoardRealtimeNotifier
{
    public Task NotifyCrdtUpdateAsync(
        Guid boardId,
        byte[] crdtUpdate,
        CancellationToken cancellationToken = default
    ) => Task.CompletedTask;

    public Task NotifyBoardModeUpdateAsync(
        Guid boardId,
        BoardMode mode,
        string? thinkModeConfigJson,
        CancellationToken cancellationToken = default
    ) => Task.CompletedTask;

    public Task NotifyMemberRoleUpdatedAsync(
        Guid boardId,
        Guid userId,
        BoardRole newRole,
        CancellationToken cancellationToken = default
    ) => Task.CompletedTask;

    public Task NotifyMemberEvictedAsync(
        Guid boardId,
        Guid userId,
        CancellationToken cancellationToken = default
    ) => Task.CompletedTask;
}
