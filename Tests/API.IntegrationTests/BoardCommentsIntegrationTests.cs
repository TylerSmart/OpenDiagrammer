using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using App.Core.Authentication;
using App.Core.Boards;
using App.Core.Notifications;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class BoardCommentsIntegrationTests
{
    private CustomWebApplicationFactory _factory = null!;
    private HttpClient _ownerClient = null!;
    private HttpClient _editorClient = null!;
    private HttpClient _viewerClient = null!;
    private HttpClient _strangerClient = null!;

    [TestInitialize]
    public void Setup()
    {
        _factory = new CustomWebApplicationFactory();
        _ownerClient = _factory.CreateClient();
        _editorClient = _factory.CreateClient();
        _viewerClient = _factory.CreateClient();
        _strangerClient = _factory.CreateClient();
    }

    [TestCleanup]
    public void Cleanup()
    {
        _ownerClient.Dispose();
        _editorClient.Dispose();
        _viewerClient.Dispose();
        _strangerClient.Dispose();
        _factory.Dispose();
    }

    private static async Task<AuthResponse> RegisterAsync(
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
        var auth = (await resp.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );
        return auth;
    }

    [TestMethod]
    public async Task Comments_CreateReplyResolveDeleteAndRbac_WorkEndToEnd()
    {
        await RegisterAsync(_ownerClient, "cm_owner@example.com", "cmowner");
        await RegisterAsync(_editorClient, "cm_editor@example.com", "cmeditor");
        await RegisterAsync(_viewerClient, "cm_viewer@example.com", "cmviewer");
        await RegisterAsync(_strangerClient, "cm_stranger@example.com", "cmstranger");

        var createBoardResp = await _ownerClient.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Commented Board", null, null, null, null)
        );
        createBoardResp.EnsureSuccessStatusCode();
        var board = (await createBoardResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;

        (
            await _ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/members",
                new AddBoardMemberRequest("cmeditor", BoardRole.Editor)
            )
        ).EnsureSuccessStatusCode();
        (
            await _ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/members",
                new AddBoardMemberRequest("cmviewer", BoardRole.Viewer)
            )
        ).EnsureSuccessStatusCode();

        // Stranger is forbidden
        var strangerGet = await _strangerClient.GetAsync($"/api/boards/{board.Id}/comments");
        Assert.AreEqual(HttpStatusCode.Forbidden, strangerGet.StatusCode);

        // Owner creates a root comment
        var createResp = await _ownerClient.PostAsJsonAsync(
            $"/api/boards/{board.Id}/comments",
            new CreateBoardCommentRequest("Check database scaling", 120, 240, null, "shape-1")
        );
        Assert.AreEqual(HttpStatusCode.Created, createResp.StatusCode);
        var root = (await createResp.Content.ReadFromJsonAsync<BoardCommentDto>())!;
        Assert.AreEqual("cmowner", root.AuthorUsername);
        Assert.AreEqual(120, root.WorldX);
        Assert.AreEqual(240, root.WorldY);

        // Viewer cannot resolve someone else's comment
        var viewerResolve = await _viewerClient.PatchAsJsonAsync(
            $"/api/boards/{board.Id}/comments/{root.Id}/resolve",
            new ResolveBoardCommentRequest(true)
        );
        Assert.AreEqual(HttpStatusCode.Forbidden, viewerResolve.StatusCode);

        // Viewer can post a reply (inherits root coordinates)
        var replyResp = await _viewerClient.PostAsJsonAsync(
            $"/api/boards/{board.Id}/comments",
            new CreateBoardCommentRequest("Added read replica notes", 999, 999, root.Id, null)
        );
        Assert.AreEqual(HttpStatusCode.Created, replyResp.StatusCode);
        var reply = (await replyResp.Content.ReadFromJsonAsync<BoardCommentDto>())!;
        Assert.AreEqual(root.Id, reply.ParentCommentId);
        Assert.AreEqual(120, reply.WorldX);
        Assert.AreEqual(240, reply.WorldY);

        // Editor can resolve thread
        var resolveResp = await _editorClient.PatchAsJsonAsync(
            $"/api/boards/{board.Id}/comments/{root.Id}/resolve",
            new ResolveBoardCommentRequest(true)
        );
        Assert.AreEqual(HttpStatusCode.OK, resolveResp.StatusCode);
        var resolved = (await resolveResp.Content.ReadFromJsonAsync<BoardCommentDto>())!;
        Assert.IsTrue(resolved.IsResolved);
        Assert.AreEqual("cmeditor", resolved.ResolvedByUsername);

        // Editor cannot delete owner's comment
        var editorDelete = await _editorClient.DeleteAsync(
            $"/api/boards/{board.Id}/comments/{root.Id}"
        );
        Assert.AreEqual(HttpStatusCode.Forbidden, editorDelete.StatusCode);

        // Owner deletes root -> cascades child reply cleanly
        var ownerDelete = await _ownerClient.DeleteAsync(
            $"/api/boards/{board.Id}/comments/{root.Id}"
        );
        Assert.AreEqual(HttpStatusCode.NoContent, ownerDelete.StatusCode);

        var remaining = (
            await _ownerClient.GetFromJsonAsync<List<BoardCommentDto>>(
                $"/api/boards/{board.Id}/comments"
            )
        )!;
        Assert.HasCount(0, remaining);
    }

    [TestMethod]
    public async Task Comments_UsernameMention_CreatesNotificationWithDeepLinkAndExcludesSelf()
    {
        await RegisterAsync(_ownerClient, "mn_owner@example.com", "mnowner");
        await RegisterAsync(_editorClient, "mn_editor@example.com", "mneditor");

        var createBoardResp = await _ownerClient.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Mention Board", null, null, null, null)
        );
        createBoardResp.EnsureSuccessStatusCode();
        var board = (await createBoardResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;

        (
            await _ownerClient.PostAsJsonAsync(
                $"/api/boards/{board.Id}/members",
                new AddBoardMemberRequest("mneditor", BoardRole.Editor)
            )
        ).EnsureSuccessStatusCode();

        // Mention both @mneditor and self (@mnowner)
        var commentResp = await _ownerClient.PostAsJsonAsync(
            $"/api/boards/{board.Id}/comments",
            new CreateBoardCommentRequest("Hey @mneditor please review with @mnowner", 50, 75)
        );
        Assert.AreEqual(HttpStatusCode.Created, commentResp.StatusCode);
        var comment = (await commentResp.Content.ReadFromJsonAsync<BoardCommentDto>())!;

        // Editor received notification with deep link to ?comment=<id>
        var editorFeed = (
            await _editorClient.GetFromJsonAsync<NotificationFeedDto>("/api/notifications")
        )!;
        Assert.IsTrue(
            editorFeed.Items.Any(n =>
                n.ActionUrl == $"/board/{board.Id}?comment={comment.Id}"
                && n.Title.Contains("mnowner", StringComparison.OrdinalIgnoreCase)
            ),
            "Expected mention notification with ?comment= deep link for mentioned member."
        );

        // Self-mention did NOT notify the author
        var ownerFeed = (
            await _ownerClient.GetFromJsonAsync<NotificationFeedDto>("/api/notifications")
        )!;
        Assert.IsFalse(
            ownerFeed.Items.Any(n => n.ActionUrl == $"/board/{board.Id}?comment={comment.Id}"),
            "Author should not receive a self-mention notification."
        );
    }
}
