using App.Core.Boards;
using Microsoft.AspNetCore.SignalR;

namespace App.API.Hubs;

public sealed class SignalRBoardRealtimeNotifier(IHubContext<BoardHub, IBoardClient> hubContext)
    : IBoardRealtimeNotifier
{
    public async Task NotifyCrdtUpdateAsync(
        Guid boardId,
        byte[] crdtUpdate,
        CancellationToken cancellationToken = default
    )
    {
        if (crdtUpdate is null || crdtUpdate.Length == 0)
        {
            return;
        }

        await hubContext.Clients.Group($"board_{boardId}").ReceiveCrdtUpdate(crdtUpdate);
    }

    public Task NotifyBoardModeUpdateAsync(
        Guid boardId,
        BoardMode mode,
        string? thinkModeConfigJson,
        CancellationToken cancellationToken = default
    ) =>
        hubContext
            .Clients.Group($"board_{boardId}")
            .ReceiveBoardModeUpdate(mode, thinkModeConfigJson);

    public Task NotifyMemberRoleUpdatedAsync(
        Guid boardId,
        Guid userId,
        BoardRole newRole,
        CancellationToken cancellationToken = default
    ) => BoardHub.UpdateUserRoleInBoardAsync(hubContext, boardId, userId, newRole);

    public Task NotifyMemberEvictedAsync(
        Guid boardId,
        Guid userId,
        CancellationToken cancellationToken = default
    ) => BoardHub.EvictUserFromBoardAsync(hubContext, boardId, userId, cancellationToken);
}
