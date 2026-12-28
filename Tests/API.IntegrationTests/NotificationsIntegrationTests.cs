using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Authentication;
using App.Core.Boards;
using App.Core.Notifications;
using App.Core.Push;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class NotificationsIntegrationTests
{
    [TestMethod]
    public async Task Endpoints_RequireAuthentication()
    {
        using var factory = new CustomWebApplicationFactory();
        using var client = factory.CreateClient();

        Assert.AreEqual(
            HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/notifications")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/notifications/unread-count")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/notifications/preferences")).StatusCode
        );
    }

    [TestMethod]
    public async Task BoardEvents_Feed_ReadActions_Preferences_TimeZone_AndTestPush_WorkEndToEnd()
    {
        var pushRecorder = new RecordingPushNotificationService();
        using var baseFactory = new CustomWebApplicationFactory();
        using var factory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IPushNotificationService>();
                services.AddSingleton<IPushNotificationService>(pushRecorder);
            });
        });

        using var ownerClient = factory.CreateClient();
        await RegisterAndAuthorizeAsync(ownerClient, "odowner@example.com", "odowner");

        using var collabClient = factory.CreateClient();
        var collabUser = await RegisterAndAuthorizeAsync(
            collabClient,
            "odcollab@example.com",
            "odcollab"
        );

        // 1. Test push records General in-app notification without triggering Web Push again
        var testPushResp = await collabClient.PostAsync("/api/push/test", null);
        Assert.AreEqual(HttpStatusCode.OK, testPushResp.StatusCode);

        var afterTestFeed = await collabClient.GetFromJsonAsync<NotificationFeedDto>(
            "/api/notifications"
        );
        Assert.IsNotNull(afterTestFeed);
        Assert.AreEqual(1, afterTestFeed.UnreadCount);
        Assert.AreEqual(NotificationType.General, afterTestFeed.Items[0].Type);
        Assert.IsEmpty(pushRecorder.SentToUsers);

        // 2. Owner shares board -> collaborator gets BoardShared + Web Push; role update -> BoardRoleUpdated; removal -> BoardRemoved
        var boardResp = await ownerClient.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Architecture Diagram", "Core services", null, null, null)
        );
        Assert.AreEqual(HttpStatusCode.Created, boardResp.StatusCode);
        var board = await boardResp.Content.ReadFromJsonAsync<BoardDetailDto>();
        Assert.IsNotNull(board);

        var shareResp = await ownerClient.PostAsJsonAsync(
            $"/api/boards/{board.Id}/members",
            new AddBoardMemberRequest("odcollab", BoardRole.Editor)
        );
        Assert.AreEqual(HttpStatusCode.Created, shareResp.StatusCode);
        Assert.HasCount(1, pushRecorder.SentToUsers);

        var roleResp = await ownerClient.PutAsJsonAsync(
            $"/api/boards/{board.Id}/members/{collabUser.Id}",
            new UpdateBoardMemberRoleRequest(BoardRole.Admin)
        );
        Assert.AreEqual(HttpStatusCode.OK, roleResp.StatusCode);
        Assert.HasCount(2, pushRecorder.SentToUsers);

        // Owner receives 0 member notifications for self actions
        var ownerFeed = await ownerClient.GetFromJsonAsync<NotificationFeedDto>(
            "/api/notifications"
        );
        Assert.IsNotNull(ownerFeed);
        Assert.AreEqual(0, ownerFeed.UnreadCount);

        // 3. Timezone sync sets unset TimeZoneId once
        var tzResp = await collabClient.PostAsJsonAsync(
            "/api/notifications/timezone",
            new SyncTimeZoneRequest("America/Denver")
        );
        Assert.AreEqual(HttpStatusCode.NoContent, tzResp.StatusCode);

        var tzResp2 = await collabClient.PostAsJsonAsync(
            "/api/notifications/timezone",
            new SyncTimeZoneRequest("Europe/London")
        );
        Assert.AreEqual(HttpStatusCode.NoContent, tzResp2.StatusCode);

        var prefs = await collabClient.GetFromJsonAsync<UserNotificationPreferenceDto>(
            "/api/notifications/preferences"
        );
        Assert.IsNotNull(prefs);
        Assert.AreEqual("America/Denver", prefs.TimeZoneId);

        // 4. Mark read & mark all read on collaborator feed (General + Shared + RoleUpdated = 3)
        var feed = await collabClient.GetFromJsonAsync<NotificationFeedDto>("/api/notifications");
        Assert.IsNotNull(feed);
        Assert.AreEqual(3, feed.UnreadCount);

        var shareNotif = feed.Items.FirstOrDefault(n => n.Type == NotificationType.BoardShared);
        Assert.IsNotNull(shareNotif);
        Assert.AreEqual($"/board/{board.Id}", shareNotif.ActionUrl);

        var roleNotif = feed.Items.FirstOrDefault(n => n.Type == NotificationType.BoardRoleUpdated);
        Assert.IsNotNull(roleNotif);
        Assert.AreEqual($"/board/{board.Id}", roleNotif.ActionUrl);

        var markOne = await collabClient.PostAsync(
            $"/api/notifications/{feed.Items[0].Id}/read",
            null
        );
        Assert.AreEqual(HttpStatusCode.NoContent, markOne.StatusCode);

        var countAfterOne = await collabClient.GetFromJsonAsync<UnreadCountPayload>(
            "/api/notifications/unread-count"
        );
        Assert.AreEqual(2, countAfterOne?.UnreadCount);

        var markAll = await collabClient.PostAsync("/api/notifications/read-all", null);
        Assert.AreEqual(HttpStatusCode.NoContent, markAll.StatusCode);

        var countAfterAll = await collabClient.GetFromJsonAsync<UnreadCountPayload>(
            "/api/notifications/unread-count"
        );
        Assert.AreEqual(0, countAfterAll?.UnreadCount);

        // 5. Preference toggle suppresses category & quiet hours suppress Web Push bridge
        var currentUtcHour = DateTimeOffset.UtcNow.UtcDateTime.Hour;
        var nextUtcHour = (currentUtcHour + 1) % 24;
        var updatePrefResp = await collabClient.PutAsJsonAsync(
            "/api/notifications/preferences",
            new UpdateNotificationPreferencesRequest(
                NotifyOnGeneral: true,
                NotifyOnBoardShared: true,
                NotifyOnBoardRoleUpdated: false,
                NotifyOnBoardRemoved: true,
                NotifyOnOwnershipTransferred: true,
                EnableWebPush: true,
                QuietHoursStartUtc: currentUtcHour,
                QuietHoursEndUtc: nextUtcHour,
                TimeZoneId: "America/Denver"
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, updatePrefResp.StatusCode);

        // Removing collaborator creates BoardRemoved notification while quiet hours suppress Web Push
        var removeResp = await ownerClient.DeleteAsync(
            $"/api/boards/{board.Id}/members/{collabUser.Id}"
        );
        Assert.AreEqual(HttpStatusCode.NoContent, removeResp.StatusCode);

        var feedAfterRemove = await collabClient.GetFromJsonAsync<NotificationFeedDto>(
            "/api/notifications"
        );
        Assert.IsNotNull(feedAfterRemove);
        Assert.AreEqual(1, feedAfterRemove.UnreadCount);
        Assert.AreEqual(NotificationType.BoardRemoved, feedAfterRemove.Items[0].Type);
        Assert.HasCount(2, pushRecorder.SentToUsers);
    }

    private sealed record UnreadCountPayload(int UnreadCount);

    private sealed class RecordingPushNotificationService : IPushNotificationService
    {
        public List<(Guid UserId, PushNotificationMessage Message)> SentToUsers { get; } = [];

        public Task<PushConfigDto> GetConfigAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new PushConfigDto(true, "test-key"));

        public Task<IReadOnlyList<PushSubscriptionDto>> GetUserSubscriptionsAsync(
            Guid userId,
            CancellationToken cancellationToken = default
        ) => Task.FromResult<IReadOnlyList<PushSubscriptionDto>>([]);

        public Task<PushSubscriptionDto> SubscribeAsync(
            Guid userId,
            RegisterPushSubscriptionRequest request,
            CancellationToken cancellationToken = default
        ) => throw new NotImplementedException();

        public Task<PushSubscriptionDto?> UpdateSubscriptionAsync(
            Guid userId,
            Guid subscriptionId,
            UpdatePushSubscriptionRequest request,
            CancellationToken cancellationToken = default
        ) => Task.FromResult<PushSubscriptionDto?>(null);

        public Task<bool> UnsubscribeByEndpointAsync(
            Guid userId,
            string endpoint,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(false);

        public Task<bool> DeleteSubscriptionAsync(
            Guid userId,
            Guid subscriptionId,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(false);

        public Task<PushDispatchResultDto> SendTestToUserAsync(
            Guid userId,
            Guid? subscriptionId = null,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(new PushDispatchResultDto(1, 1, 0, 0, []));

        public Task<PushDispatchResultDto> SendToUserAsync(
            Guid userId,
            PushNotificationMessage message,
            CancellationToken cancellationToken = default
        )
        {
            SentToUsers.Add((userId, message));
            return Task.FromResult(new PushDispatchResultDto(1, 1, 0, 0, []));
        }

        public Task<PushDispatchResultDto> SendToUsersAsync(
            IEnumerable<Guid> userIds,
            PushNotificationMessage message,
            CancellationToken cancellationToken = default
        )
        {
            foreach (var id in userIds)
            {
                SentToUsers.Add((id, message));
            }
            return Task.FromResult(
                new PushDispatchResultDto(SentToUsers.Count, SentToUsers.Count, 0, 0, [])
            );
        }

        public Task<PushDispatchResultDto> SendToAllSubscribedUsersAsync(
            PushNotificationMessage message,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(new PushDispatchResultDto(0, 0, 0, 0, []));
    }

    private static async Task<AuthResponse> RegisterAndAuthorizeAsync(
        HttpClient client,
        string email,
        string username
    )
    {
        var resp = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, username, "Password123!")
        );
        resp.EnsureSuccessStatusCode();
        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(auth);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );
        return auth;
    }
}
