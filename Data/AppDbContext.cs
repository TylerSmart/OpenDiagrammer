using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();

    public DbSet<PersonalAccessToken> PersonalAccessTokens => Set<PersonalAccessToken>();

    public DbSet<McpOAuthClient> McpOAuthClients => Set<McpOAuthClient>();

    public DbSet<McpOAuthAuthorizationCode> McpOAuthAuthorizationCodes =>
        Set<McpOAuthAuthorizationCode>();

    public DbSet<McpOAuthToken> McpOAuthTokens => Set<McpOAuthToken>();

    public DbSet<Board> Boards => Set<Board>();

    public DbSet<BoardMember> BoardMembers => Set<BoardMember>();

    public DbSet<BoardRevision> BoardRevisions => Set<BoardRevision>();

    public DbSet<BoardShareLink> BoardShareLinks => Set<BoardShareLink>();

    public DbSet<BoardFavorite> BoardFavorites => Set<BoardFavorite>();

    public DbSet<BoardComment> BoardComments => Set<BoardComment>();

    public DbSet<UserInvite> UserInvites => Set<UserInvite>();

    public DbSet<PushVapidConfiguration> PushVapidConfigurations => Set<PushVapidConfiguration>();

    public DbSet<PushSubscription> PushSubscriptions => Set<PushSubscription>();

    public DbSet<UserNotification> UserNotifications => Set<UserNotification>();

    public DbSet<UserNotificationPreference> UserNotificationPreferences =>
        Set<UserNotificationPreference>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }
}
