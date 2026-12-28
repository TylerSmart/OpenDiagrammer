using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using App.Core.Authentication;
using App.Core.Boards;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class BoardWorkspacePolishIntegrationTests
{
    private CustomWebApplicationFactory _factory = null!;
    private HttpClient _ownerClient = null!;
    private HttpClient _otherClient = null!;

    [TestInitialize]
    public void Setup()
    {
        _factory = new CustomWebApplicationFactory();
        _ownerClient = _factory.CreateClient();
        _otherClient = _factory.CreateClient();
    }

    [TestCleanup]
    public void Cleanup()
    {
        _ownerClient.Dispose();
        _otherClient.Dispose();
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

    private static string SampleCanvasJson(string label = "Service A") =>
        JsonSerializer.Serialize(
            new
            {
                shapes = new object[]
                {
                    new
                    {
                        id = "s-1",
                        type = "rounded-rectangle",
                        x = 100,
                        y = 100,
                        width = 180,
                        height = 90,
                        fillColor = "#dbeafe",
                        strokeColor = "#2563eb",
                        strokeWidth = 2,
                        text = label,
                        zIndex = 1,
                    },
                },
                connections = Array.Empty<object>(),
            }
        );

    [TestMethod]
    public async Task BoardThumbnail_EmptyReturns204_PopulatedReturnsSvgWithETagAnd304()
    {
        await RegisterAsync(_ownerClient, "thumb_owner@example.com", "thumbowner");
        await RegisterAsync(_otherClient, "thumb_other@example.com", "thumbother");

        var createResp = await _ownerClient.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Empty Thumb", null, null, null, null)
        );
        Assert.AreEqual(HttpStatusCode.Created, createResp.StatusCode);
        var board = (await createResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;

        // Empty board returns 204
        var emptyThumb = await _ownerClient.GetAsync($"/api/boards/{board.Id}/thumbnail");
        Assert.AreEqual(HttpStatusCode.NoContent, emptyThumb.StatusCode);

        // Stranger gets 403
        var forbiddenThumb = await _otherClient.GetAsync($"/api/boards/{board.Id}/thumbnail");
        Assert.AreEqual(HttpStatusCode.Forbidden, forbiddenThumb.StatusCode);

        // Populate board canvas
        var putCanvas = await _ownerClient.PutAsJsonAsync(
            $"/api/boards/{board.Id}/canvas",
            new UpdateCanvasDataRequest(SampleCanvasJson("Thumb Node"))
        );
        putCanvas.EnsureSuccessStatusCode();

        // Thumbnail returns SVG with ETag and sandbox CSP
        var svgResp = await _ownerClient.GetAsync($"/api/boards/{board.Id}/thumbnail?theme=dark");
        Assert.AreEqual(HttpStatusCode.OK, svgResp.StatusCode);
        Assert.AreEqual("image/svg+xml", svgResp.Content.Headers.ContentType?.MediaType);
        Assert.IsTrue(svgResp.Headers.TryGetValues("Content-Security-Policy", out var cspValues));
        StringAssert.Contains(string.Join(",", cspValues), "sandbox");
        var etag = svgResp.Headers.ETag?.Tag;
        Assert.IsFalse(string.IsNullOrWhiteSpace(etag));
        var svgText = await svgResp.Content.ReadAsStringAsync();
        StringAssert.Contains(svgText, "Thumb Node");

        // Conditional GET with If-None-Match returns 304
        var condReq = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/boards/{board.Id}/thumbnail?theme=dark"
        );
        condReq.Headers.TryAddWithoutValidation("If-None-Match", etag);
        var notModifiedResp = await _ownerClient.SendAsync(condReq);
        Assert.AreEqual(HttpStatusCode.NotModified, notModifiedResp.StatusCode);
    }

    [TestMethod]
    public async Task CreateBoard_WithTemplateCanvasDataJson_PersistsDiagramAndThumbnail()
    {
        await RegisterAsync(_ownerClient, "tpl_owner@example.com", "tplowner");

        var createResp = await _ownerClient.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest(
                "Templated ERD",
                "Generated from template",
                BoardBackgroundType.GridDots,
                null,
                1.0,
                SampleCanvasJson("Template Entity")
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, createResp.StatusCode);
        var board = (await createResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;

        Assert.IsNotNull(board.CanvasDataJson);
        StringAssert.Contains(board.CanvasDataJson, "Template Entity");
        Assert.IsNotNull(board.CrdtState);
        Assert.IsGreaterThan(0, board.CrdtState.Length);

        var thumbResp = await _ownerClient.GetAsync($"/api/boards/{board.Id}/thumbnail");
        Assert.AreEqual(HttpStatusCode.OK, thumbResp.StatusCode);
        var svg = await thumbResp.Content.ReadAsStringAsync();
        StringAssert.Contains(svg, "Template Entity");
    }

    [TestMethod]
    public async Task DuplicateBoard_CopiesDiagramAndCreatesNewOwnedBoard()
    {
        await RegisterAsync(_ownerClient, "dup_owner@example.com", "dupowner");

        var createResp = await _ownerClient.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest(
                "Source Architecture",
                "Original",
                BoardBackgroundType.GridLines,
                null,
                1.0,
                SampleCanvasJson("Original Box")
            )
        );
        createResp.EnsureSuccessStatusCode();
        var source = (await createResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;

        var dupResp = await _ownerClient.PostAsJsonAsync(
            $"/api/boards/{source.Id}/duplicate",
            new DuplicateBoardRequest()
        );
        Assert.AreEqual(HttpStatusCode.Created, dupResp.StatusCode);
        var copy = (await dupResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;

        Assert.AreNotEqual(source.Id, copy.Id);
        Assert.AreEqual("Source Architecture (Copy)", copy.Name);
        Assert.AreEqual(source.Description, copy.Description);
        Assert.AreEqual(BoardRole.Owner, copy.UserRole);
        StringAssert.Contains(copy.CanvasDataJson!, "Original Box");
    }

    [TestMethod]
    public async Task FavoriteBoard_ToggleAndListBoardsReflectsIsFavorite()
    {
        await RegisterAsync(_ownerClient, "fav_owner@example.com", "favowner");

        var createResp = await _ownerClient.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Starred Board", null, null, null, null)
        );
        createResp.EnsureSuccessStatusCode();
        var board = (await createResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;

        var favResp = await _ownerClient.PostAsync($"/api/boards/{board.Id}/favorite", null);
        Assert.AreEqual(HttpStatusCode.OK, favResp.StatusCode);

        var listAfterFav = (
            await _ownerClient.GetFromJsonAsync<List<BoardSummaryDto>>("/api/boards")
        )!;
        Assert.IsTrue(listAfterFav.Single(b => b.Id == board.Id).IsFavorite);

        var unfavResp = await _ownerClient.DeleteAsync($"/api/boards/{board.Id}/favorite");
        Assert.AreEqual(HttpStatusCode.OK, unfavResp.StatusCode);

        var listAfterUnfav = (
            await _ownerClient.GetFromJsonAsync<List<BoardSummaryDto>>("/api/boards")
        )!;
        Assert.IsFalse(listAfterUnfav.Single(b => b.Id == board.Id).IsFavorite);
    }

    [TestMethod]
    public async Task RevisionSvgAndRestoreAsNewBoard_WorksEndToEnd()
    {
        await RegisterAsync(_ownerClient, "rev_owner@example.com", "revowner");

        var createResp = await _ownerClient.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest(
                "Versioned Board",
                null,
                null,
                null,
                null,
                SampleCanvasJson("Snapshot V1")
            )
        );
        createResp.EnsureSuccessStatusCode();
        var board = (await createResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;

        var revResp = await _ownerClient.PostAsJsonAsync(
            $"/api/boards/{board.Id}/revisions",
            new CreateBoardRevisionRequest("V1 Release", "Before refactor")
        );
        Assert.AreEqual(HttpStatusCode.Created, revResp.StatusCode);
        var rev = (await revResp.Content.ReadFromJsonAsync<BoardRevisionDto>())!;

        // Fetch revision SVG preview
        var svgResp = await _ownerClient.GetAsync($"/api/boards/{board.Id}/revisions/{rev.Id}/svg");
        Assert.AreEqual(HttpStatusCode.OK, svgResp.StatusCode);
        Assert.AreEqual("image/svg+xml", svgResp.Content.Headers.ContentType?.MediaType);
        var svg = await svgResp.Content.ReadAsStringAsync();
        StringAssert.Contains(svg, "Snapshot V1");

        // Restore as new board
        var cloneResp = await _ownerClient.PostAsJsonAsync(
            $"/api/boards/{board.Id}/revisions/{rev.Id}/restore-as-new",
            new RestoreRevisionAsNewBoardRequest("Branched V1")
        );
        Assert.AreEqual(HttpStatusCode.Created, cloneResp.StatusCode);
        var clonedBoard = (await cloneResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;
        Assert.AreNotEqual(board.Id, clonedBoard.Id);
        Assert.AreEqual("Branched V1", clonedBoard.Name);
        StringAssert.Contains(clonedBoard.CanvasDataJson!, "Snapshot V1");
    }

    [TestMethod]
    public async Task ConfigureThinkMode_EndAction_CreatesAutomaticRevisionCheckpoint()
    {
        var auth = await RegisterAsync(_ownerClient, "tm_auto@example.com", "tmauto");
        var patResp = await _ownerClient.PostAsJsonAsync(
            "/api/account/tokens",
            new CreatePersonalAccessTokenRequest("Think Checkpoint Token", null)
        );
        patResp.EnsureSuccessStatusCode();
        var pat = (await patResp.Content.ReadFromJsonAsync<CreatedPersonalAccessTokenDto>())!;
        Assert.IsNotNull(auth.Token);

        var createResp = await _ownerClient.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest(
                "Retro Board",
                null,
                null,
                null,
                null,
                SampleCanvasJson("Sticky Idea")
            )
        );
        createResp.EnsureSuccessStatusCode();
        var board = (await createResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;

        await using var mcpClient = await McpServerIntegrationTests.CreateMcpClientAsync(
            _factory,
            pat.PlaintextToken
        );

        await mcpClient.CallToolAsync(
            "configure_think_mode",
            new Dictionary<string, object?>
            {
                ["boardId"] = board.Id.ToString(),
                ["action"] = "start",
                ["phase"] = "ideate",
            }
        );
        await mcpClient.CallToolAsync(
            "configure_think_mode",
            new Dictionary<string, object?>
            {
                ["boardId"] = board.Id.ToString(),
                ["action"] = "end",
            }
        );

        var revisions = (
            await _ownerClient.GetFromJsonAsync<List<BoardRevisionSummaryDto>>(
                $"/api/boards/{board.Id}/revisions"
            )
        )!;
        Assert.IsTrue(
            revisions.Any(r =>
                r.Title.StartsWith("Think Mode Checkpoint", StringComparison.Ordinal)
            ),
            "Expected automatic Think Mode checkpoint revision after ending Think Mode."
        );
    }
}
