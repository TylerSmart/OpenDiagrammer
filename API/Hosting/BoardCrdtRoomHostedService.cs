using App.Core.Boards;

namespace App.API.Hosting;

public sealed class BoardCrdtRoomHostedService(IBoardCrdtRoomManager roomManager) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) =>
        roomManager.FlushAllAsync(cancellationToken);
}
