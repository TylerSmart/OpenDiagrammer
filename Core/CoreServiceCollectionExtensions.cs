using App.Core.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace App.Core;

public static class CoreServiceCollectionExtensions
{
    public static IServiceCollection AddCoreServices(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IPasswordHasher, PasswordHasher>();
        services.AddSingleton<Boards.ICrdtMergeService, Boards.YDotNetCrdtMergeService>();
        services.AddSingleton<Boards.IYDotNetDiagramCodec, Boards.YDotNetDiagramCodec>();
        services.TryAddSingleton<Boards.IBoardRealtimeNotifier, Boards.NullBoardRealtimeNotifier>();
        services.TryAddSingleton<IRoleCatalog, OpenDiagrammerRoleCatalog>();

        return services;
    }
}
