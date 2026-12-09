using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using App.Core.Authentication;
using App.Core.Boards;
using Microsoft.AspNetCore.Hosting;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class OpenDiagrammerSecurityHardeningIntegrationTests
{
    private CustomWebApplicationFactory _factory = null!;
    private HttpClient _client = null!;

    [TestInitialize]
    public void Setup()
    {
        _factory = new CustomWebApplicationFactory();
        _client = _factory.CreateClient();
    }

    [TestCleanup]
    public void Cleanup()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [TestMethod]
    public async Task BoardHub_ViewerSendCrdtUpdate_IsRejectedBeforeBroadcast_AndAccessTokenScopedToHubs()
    {
        // Register owner & viewer
        var ownerReg = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("od_owner@example.com", "od_owner", "Password123!")
        );
        ownerReg.EnsureSuccessStatusCode();
        var owner = await ownerReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(owner);

        var viewerReg = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("od_viewer@example.com", "od_viewer", "Password123!")
        );
        viewerReg.EnsureSuccessStatusCode();
        var viewer = await viewerReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(viewer);

        // 1. Query ?access_token= must be rejected on REST endpoints
        using var queryRestResp = await _client.GetAsync(
            $"/api/boards?access_token={Uri.EscapeDataString(owner.Token)}"
        );
        Assert.AreEqual(HttpStatusCode.Unauthorized, queryRestResp.StatusCode);

        // Create board & add viewer
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            owner.Token
        );
        var createBoardResp = await _client.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Security Hub Board", null, null, null, null)
        );
        Assert.AreEqual(HttpStatusCode.Created, createBoardResp.StatusCode);
        var board = await createBoardResp.Content.ReadFromJsonAsync<BoardDetailDto>();
        Assert.IsNotNull(board);

        var addViewerResp = await _client.PostAsJsonAsync(
            $"/api/boards/{board.Id}/members",
            new AddBoardMemberRequest(viewer.Email, BoardRole.Viewer)
        );
        Assert.AreEqual(HttpStatusCode.Created, addViewerResp.StatusCode);

        // 2. Connect both owner & viewer over SignalR WebSocket using ?access_token=
        var (ownerWs, ownerInitial) = await ConnectSignalRAsync(owner.Token, board.Id);
        using (ownerWs)
        {
            var (viewerWs, _) = await ConnectSignalRAsync(viewer.Token, board.Id);
            using (viewerWs)
            {
                // Drain owner's UserJoined notification from viewer joining
                var joinedText = await ReceiveSignalRMessagesUntilAsync(
                    ownerWs,
                    s => s.Contains("UserJoined", StringComparison.Ordinal),
                    TimeSpan.FromSeconds(2)
                );
                StringAssert.Contains(joinedText, "UserJoined");

                // Viewer sends CRDT update -> must fail before any ReceiveCrdtUpdate broadcast!
                var updateInvoke =
                    $"{{\"type\":1,\"invocationId\":\"2\",\"target\":\"SendCrdtUpdate\",\"arguments\":[\"{board.Id}\",\"AQID\"]}}\u001e";
                await viewerWs.SendAsync(
                    Encoding.UTF8.GetBytes(updateInvoke),
                    WebSocketMessageType.Text,
                    true,
                    CancellationToken.None
                );

                var viewerCompletion = await ReceiveSignalRMessagesUntilAsync(
                    viewerWs,
                    s => s.Contains("\"invocationId\":\"2\"", StringComparison.Ordinal),
                    TimeSpan.FromSeconds(3)
                );
                StringAssert.Contains(viewerCompletion, "\"error\"");
                StringAssert.Contains(viewerCompletion, "permission");

                // Owner must NOT receive any ReceiveCrdtUpdate frame
                var ownerAfter = await ReceiveSignalRMessagesUntilAsync(
                    ownerWs,
                    s => s.Contains("ReceiveCrdtUpdate", StringComparison.Ordinal),
                    TimeSpan.FromMilliseconds(400)
                );
                Assert.IsFalse(
                    ownerAfter.Contains("ReceiveCrdtUpdate", StringComparison.Ordinal),
                    $"Owner unexpectedly received ReceiveCrdtUpdate from unauthorized Viewer: {ownerAfter}"
                );
            }
        }
    }

    [TestMethod]
    public async Task EditorCannotModifyThinkModeConfigJson_WhenModeIsUnchanged()
    {
        var ownerReg = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("tm_owner@example.com", "tm_owner", "Password123!")
        );
        var owner = await ownerReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(owner);

        var editorReg = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("tm_editor@example.com", "tm_editor", "Password123!")
        );
        var editor = await editorReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(editor);

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            owner.Token
        );
        var createResp = await _client.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("ThinkMode Guard Board", null, null, null, null)
        );
        var board = await createResp.Content.ReadFromJsonAsync<BoardDetailDto>();
        Assert.IsNotNull(board);

        await _client.PostAsJsonAsync(
            $"/api/boards/{board.Id}/members",
            new AddBoardMemberRequest(editor.Email, BoardRole.Editor)
        );

        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            editor.Token
        );
        var editorConfigTamper = await _client.PutAsJsonAsync(
            $"/api/boards/{board.Id}",
            new UpdateBoardRequest(
                Name: board.Name,
                Description: board.Description,
                BackgroundType: board.BackgroundType,
                BackgroundColor: board.BackgroundColor,
                BackgroundOpacity: board.BackgroundOpacity,
                Mode: BoardMode.Normal,
                ThinkModeConfigJson: "{\"viewerParticipation\":true}"
            )
        );
        Assert.AreEqual(HttpStatusCode.Forbidden, editorConfigTamper.StatusCode);
    }

    private async Task<(WebSocket Socket, string JoinResponse)> ConnectSignalRAsync(
        string token,
        Guid boardId
    )
    {
        using var negReq = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/hubs/board/negotiate?negotiateVersion=1"
        );
        negReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var negResp = await _client.SendAsync(negReq);
        negResp.EnsureSuccessStatusCode();
        using var negDoc = JsonDocument.Parse(await negResp.Content.ReadAsStringAsync());
        var connToken = negDoc.RootElement.GetProperty("connectionToken").GetString()!;

        var wsClient = _factory.Server.CreateWebSocketClient();
        var ws = await wsClient.ConnectAsync(
            new Uri(
                _factory.Server.BaseAddress!,
                $"/api/hubs/board?id={Uri.EscapeDataString(connToken)}&access_token={Uri.EscapeDataString(token)}"
            ),
            CancellationToken.None
        );

        await ws.SendAsync(
            Encoding.UTF8.GetBytes("{\"protocol\":\"json\",\"version\":1}\u001e"),
            WebSocketMessageType.Text,
            true,
            CancellationToken.None
        );
        var handshakeAck = new byte[512];
        await ws.ReceiveAsync(handshakeAck, CancellationToken.None);

        var joinMsg =
            $"{{\"type\":1,\"invocationId\":\"1\",\"target\":\"JoinBoard\",\"arguments\":[\"{boardId}\"]}}\u001e";
        await ws.SendAsync(
            Encoding.UTF8.GetBytes(joinMsg),
            WebSocketMessageType.Text,
            true,
            CancellationToken.None
        );
        var joinResp = await ReceiveSignalRMessagesUntilAsync(
            ws,
            s => s.Contains("\"invocationId\":\"1\"", StringComparison.Ordinal),
            TimeSpan.FromSeconds(3)
        );
        StringAssert.Contains(joinResp, boardId.ToString());
        return (ws, joinResp);
    }

    private static async Task<string> ReceiveSignalRMessagesUntilAsync(
        WebSocket ws,
        Func<string, bool> predicate,
        TimeSpan timeout
    )
    {
        using var cts = new CancellationTokenSource(timeout);
        var sb = new StringBuilder();
        var buffer = new byte[8192];
        try
        {
            while (!cts.IsCancellationRequested)
            {
                var result = await ws.ReceiveAsync(buffer, cts.Token);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }

                sb.Append(Encoding.UTF8.GetString(buffer, 0, result.Count));
                var accumulated = sb.ToString();
                if (predicate(accumulated))
                {
                    return accumulated;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Timeout waiting for frame; return whatever arrived so assertions can inspect it
        }

        return sb.ToString();
    }

    [TestMethod]
    public async Task GuestCannotCreateBoards_AdminHasGlobalOversight_AndUserDeletionReassignsBoards()
    {
        using var factory = new CustomWebApplicationFactory().WithWebHostBuilder(builder =>
            builder.UseSetting("Authentication:Registration:Mode", "FirstUserOnly")
        );

        using var adminClient = factory.CreateClient();
        var adminReg = await adminClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest("od_admin@example.com", "od_admin", "Password123!")
        );
        adminReg.EnsureSuccessStatusCode();
        var admin = await adminReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(admin);
        Assert.IsTrue(admin.IsAdmin);
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            admin.Token
        );

        // Invite a standard User and a Guest
        var userInviteResp = await adminClient.PostAsJsonAsync(
            "/api/account/invites",
            new CreateUserInviteRequest("Standard User", Role: AppRoles.User)
        );
        userInviteResp.EnsureSuccessStatusCode();
        var userInvite = await userInviteResp.Content.ReadFromJsonAsync<CreatedUserInviteDto>();
        Assert.IsNotNull(userInvite);

        var guestInviteResp = await adminClient.PostAsJsonAsync(
            "/api/account/invites",
            new CreateUserInviteRequest("External Guest", Role: OpenDiagrammerRoleCatalog.GuestRole)
        );
        guestInviteResp.EnsureSuccessStatusCode();
        var guestInvite = await guestInviteResp.Content.ReadFromJsonAsync<CreatedUserInviteDto>();
        Assert.IsNotNull(guestInvite);

        using var userClient = factory.CreateClient();
        var userReg = await userClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(
                "od_user@example.com",
                "od_user",
                "Password123!",
                userInvite.PlaintextToken
            )
        );
        userReg.EnsureSuccessStatusCode();
        var standardUser = await userReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(standardUser);
        Assert.AreEqual(AppRoles.User, standardUser.Role);
        userClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            standardUser.Token
        );

        using var guestClient = factory.CreateClient();
        var guestReg = await guestClient.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(
                "od_guest@example.com",
                "od_guest",
                "Password123!",
                guestInvite.PlaintextToken
            )
        );
        guestReg.EnsureSuccessStatusCode();
        var guest = await guestReg.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(guest);
        Assert.AreEqual(OpenDiagrammerRoleCatalog.GuestRole, guest.Role);
        Assert.IsFalse(guest.IsAdmin);
        guestClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            guest.Token
        );

        // Guest is blocked from creating boards or listing all instance boards
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (
                await guestClient.PostAsJsonAsync(
                    "/api/boards",
                    new CreateBoardRequest("Guest Denied", null, null, null, null)
                )
            ).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.Forbidden,
            (await userClient.GetAsync("/api/boards?includeAll=true")).StatusCode
        );

        // Standard User creates two boards and a revision; shares one with Guest
        var board1Resp = await userClient.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Team Architecture", null, null, null, null)
        );
        Assert.AreEqual(HttpStatusCode.Created, board1Resp.StatusCode);
        var board1 = await board1Resp.Content.ReadFromJsonAsync<BoardDetailDto>();
        Assert.IsNotNull(board1);

        var revResp = await userClient.PostAsJsonAsync(
            $"/api/boards/{board1.Id}/revisions",
            new CreateBoardRevisionRequest("Initial Draft")
        );
        revResp.EnsureSuccessStatusCode();

        var shareResp = await userClient.PostAsJsonAsync(
            $"/api/boards/{board1.Id}/members",
            new AddBoardMemberRequest(guest.Email, BoardRole.Editor)
        );
        Assert.AreEqual(HttpStatusCode.Created, shareResp.StatusCode);

        // Guest CAN read the shared board
        var guestReadResp = await guestClient.GetAsync($"/api/boards/{board1.Id}");
        Assert.AreEqual(HttpStatusCode.OK, guestReadResp.StatusCode);

        var board2Resp = await userClient.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Disposable Board", null, null, null, null)
        );
        Assert.AreEqual(HttpStatusCode.Created, board2Resp.StatusCode);
        var board2 = await board2Resp.Content.ReadFromJsonAsync<BoardDetailDto>();
        Assert.IsNotNull(board2);

        // Admin can list all instance boards via ?includeAll=true, inspect board2, and delete board2
        var allBoards = await adminClient.GetFromJsonAsync<List<BoardSummaryDto>>(
            "/api/boards?includeAll=true"
        );
        Assert.IsNotNull(allBoards);
        Assert.IsTrue(allBoards.Any(b => b.Id == board1.Id));
        Assert.IsTrue(allBoards.Any(b => b.Id == board2.Id));

        var oversightRead = await adminClient.GetAsync($"/api/boards/{board2.Id}");
        Assert.AreEqual(HttpStatusCode.OK, oversightRead.StatusCode);
        var oversightDelete = await adminClient.DeleteAsync($"/api/boards/{board2.Id}");
        Assert.AreEqual(HttpStatusCode.NoContent, oversightDelete.StatusCode);

        // Deleting standardUser reassigns board1 and its revisions cleanly to admin
        var deleteUserResp = await adminClient.DeleteAsync($"/api/account/users/{standardUser.Id}");
        Assert.AreEqual(HttpStatusCode.NoContent, deleteUserResp.StatusCode);

        var reassignedBoard = await adminClient.GetFromJsonAsync<BoardDetailDto>(
            $"/api/boards/{board1.Id}"
        );
        Assert.IsNotNull(reassignedBoard);
        Assert.AreEqual(admin.Id, reassignedBoard.OwnerId);
        Assert.AreEqual(BoardRole.Owner, reassignedBoard.UserRole);
    }
}
