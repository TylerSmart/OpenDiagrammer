using App.Core.Account;
using App.Core.Authentication;
using App.Core.Boards;
using App.Core.Notifications;
using App.Core.Push;
using App.Data.Auditing;
using App.Data.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace App.Data;

public static class DataServiceCollectionExtensions
{
    public static IServiceCollection AddDataServices(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<RegistrationOptions>(options =>
        {
            var section = configuration.GetSection(RegistrationOptions.SectionName);
            var modeValue = section["Mode"];
            if (Enum.TryParse<RegistrationMode>(modeValue, ignoreCase: true, out var parsedMode))
            {
                options.Mode = parsedMode;
            }

            var allowedEmails = section
                .GetSection("AllowedEmails")
                .GetChildren()
                .Select(c => c.Value)
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v!)
                .ToArray();
            if (allowedEmails.Length > 0)
            {
                options.AllowedEmails = allowedEmails;
            }

            if (
                bool.TryParse(
                    section["GrantAdminOnOpenRegistration"],
                    out var grantAdminOnOpenRegistration
                )
            )
            {
                options.GrantAdminOnOpenRegistration = grantAdminOnOpenRegistration;
            }
        });
        services.AddScoped<AuditSaveChangesInterceptor>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<IPersonalAccessTokenService, PersonalAccessTokenService>();
        services.AddScoped<IMcpOAuthService, McpOAuthService>();
        services.AddScoped<IBoardService, BoardService>();
        services.AddScoped<IBoardDiagramService, BoardDiagramService>();
        services.AddSingleton<IBoardCrdtRoomManager, BoardCrdtRoomManager>();
        services.AddScoped<IBoardMemberService, BoardMemberService>();
        services.AddScoped<IBoardShareLinkService, BoardShareLinkService>();
        services.AddScoped<IBoardCommentService, BoardCommentService>();
        services.AddScoped<IUserInviteService, UserInviteService>();
        services.AddScoped<IUserManagementService, UserManagementService>();
        services.AddScoped<IUserDeletionHandler, OpenDiagrammerUserDeletionHandler>();
        services.AddScoped<IPushNotificationService, PushNotificationService>();
        services.AddScoped<INotificationService, NotificationService>();

        if (
            string.Equals(
                configuration["UseInMemoryDatabase"],
                "true",
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            var inMemoryDbName = configuration["InMemoryDatabaseName"] ?? "OpenDiagrammer_Testing";
            services.AddDbContext<AppDbContext>(
                (provider, options) =>
                {
                    options.UseInMemoryDatabase(inMemoryDbName);
                    options.AddInterceptors(
                        provider.GetRequiredService<AuditSaveChangesInterceptor>()
                    );
                }
            );

            return services;
        }

        var connectionString =
            ResolveConfiguredConnectionString(configuration)
            ?? "Server=localhost,14831;Database=OpenDiagrammer;User Id=sa;Password=OpenDiagrammer_Local_Dev_1;TrustServerCertificate=True;Encrypt=True;Application Name=OpenDiagrammer;";

        services.AddDbContext<AppDbContext>(
            (provider, options) =>
            {
                options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure());
                options.AddInterceptors(provider.GetRequiredService<AuditSaveChangesInterceptor>());
            }
        );

        return services;
    }

    public static string? ResolveConfiguredConnectionString(IConfiguration configuration)
    {
        var appName = configuration["App:Name"];
        return FirstConfigured(
            configuration.GetConnectionString("DefaultConnection"),
            configuration["ConnectionString:DefaultConnection"],
            configuration.GetConnectionString("OpenDiagrammer"),
            configuration["ConnectionString:OpenDiagrammer"],
            !string.IsNullOrWhiteSpace(appName) ? configuration.GetConnectionString(appName) : null,
            !string.IsNullOrWhiteSpace(appName)
                ? configuration[$"ConnectionString:{appName}"]
                : null
        );
    }

    private static string? FirstConfigured(params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (
                !string.IsNullOrWhiteSpace(candidate)
                && !string.Equals(candidate, "REPLACE_ME", StringComparison.OrdinalIgnoreCase)
            )
            {
                return candidate;
            }
        }

        return null;
    }
}
