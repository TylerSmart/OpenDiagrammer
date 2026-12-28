using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using App.Core.Authentication;
using App.Core.Boards;
using App.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class BoardShareLinksIntegrationTests
{
    private CustomWebApplicationFactory _factory = null!;
    private HttpClient _ownerClient = null!;
    private HttpClient _editorClient = null!;
    private HttpClient _anonClient = null!;

    [TestInitialize]
    public void Setup()
    {
        _factory = new CustomWebApplicationFactory();
        _ownerClient = _factory.CreateClient();
        _editorClient = _factory.CreateClient();
        _anonClient = _factory.CreateClient();
    }

    [TestCleanup]
    public void Cleanup()
    {
        _ownerClient.Dispose();
        _editorClient.Dispose();
        _anonClient.Dispose();
        _factory.Dispose();
    }

    [TestMethod]
    public async Task ShareLinks_RbacPublicReadSvgPngEtagAndRevokeWorkEndToEnd()
    {
        // Register owner & editor
        var ownerAuth = await RegisterAsync(_ownerClient, "sl_owner@example.com", "slowner");
        await RegisterAsync(_editorClient, "sl_editor@example.com", "sleditor");

        // Owner creates board with two shapes (one inside frame, one outside)
        var createBoardResp = await _ownerClient.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Shared Architecture", null, null, null, null)
        );
        Assert.AreEqual(HttpStatusCode.Created, createBoardResp.StatusCode);
        var board = (await createBoardResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;

        var canvasJson = JsonSerializer.Serialize(
            new
            {
                shapes = new object[]
                {
                    new
                    {
                        id = "frame-a",
                        type = "frame",
                        x = 0,
                        y = 0,
                        width = 400,
                        height = 300,
                        fillColor = "transparent",
                        strokeColor = "#666",
                        strokeWidth = 2,
                        text = "Public Frame",
                        zIndex = 0,
                    },
                    new
                    {
                        id = "s-in",
                        type = "rectangle",
                        x = 50,
                        y = 80,
                        width = 160,
                        height = 80,
                        fillColor = "#eff6ff",
                        strokeColor = "#2563eb",
                        strokeWidth = 2,
                        text = "Inside Shape",
                        zIndex = 1,
                    },
                    new
                    {
                        id = "s-out",
                        type = "rectangle",
                        x = 900,
                        y = 80,
                        width = 160,
                        height = 80,
                        fillColor = "#fef2f2",
                        strokeColor = "#dc2626",
                        strokeWidth = 2,
                        text = "Secret Outside Shape",
                        zIndex = 2,
                    },
                },
                connections = Array.Empty<object>(),
            }
        );
        var saveCanvasResp = await _ownerClient.PutAsJsonAsync(
            $"/api/boards/{board.Id}/canvas",
            new UpdateCanvasDataRequest(canvasJson)
        );
        Assert.AreEqual(HttpStatusCode.OK, saveCanvasResp.StatusCode);

        // Add editor member -> editor must get 403 on share-link management
        await _ownerClient.PostAsJsonAsync(
            $"/api/boards/{board.Id}/members",
            new AddBoardMemberRequest("sleditor", BoardRole.Editor)
        );
        var editorListResp = await _editorClient.GetAsync($"/api/boards/{board.Id}/share-links");
        Assert.AreEqual(HttpStatusCode.Forbidden, editorListResp.StatusCode);
        var editorCreateResp = await _editorClient.PostAsJsonAsync(
            $"/api/boards/{board.Id}/share-links",
            new CreateBoardShareLinkRequest(Label: "Nope")
        );
        Assert.AreEqual(HttpStatusCode.Forbidden, editorCreateResp.StatusCode);

        // Owner creates frame-scoped share link
        var createLinkResp = await _ownerClient.PostAsJsonAsync(
            $"/api/boards/{board.Id}/share-links",
            new CreateBoardShareLinkRequest(
                Label: "Frame A Link",
                FrameId: "frame-a",
                AllowEmbed: true,
                ExpiresInDays: 7
            )
        );
        Assert.AreEqual(HttpStatusCode.Created, createLinkResp.StatusCode);
        var link = (await createLinkResp.Content.ReadFromJsonAsync<BoardShareLinkDto>())!;
        Assert.IsTrue(link.IsActive);
        Assert.AreEqual("frame-a", link.FrameId);

        // Anonymous GET JSON -> sees ONLY Inside Shape (not Secret Outside Shape)
        var pubJsonResp = await _anonClient.GetAsync($"/api/public/share/{link.Token}");
        Assert.AreEqual(HttpStatusCode.OK, pubJsonResp.StatusCode);
        var pubBoard = (await pubJsonResp.Content.ReadFromJsonAsync<PublicSharedBoardDto>())!;
        Assert.AreEqual(board.Id, pubBoard.BoardId);
        StringAssert.Contains(pubBoard.CanvasDataJson, "Inside Shape");
        Assert.IsFalse(pubBoard.CanvasDataJson!.Contains("Secret Outside Shape"));

        // Anonymous GET SVG with spoofed ?frame= -> still scoped to frame-a, security headers + ETag + 304
        var svgResp = await _anonClient.GetAsync(
            $"/api/public/share/{link.Token}/svg?frame=other-frame&theme=light"
        );
        Assert.AreEqual(HttpStatusCode.OK, svgResp.StatusCode);
        Assert.AreEqual("image/svg+xml", svgResp.Content.Headers.ContentType?.MediaType);
        Assert.AreEqual(
            "sandbox",
            string.Join(",", svgResp.Headers.GetValues("Content-Security-Policy"))
        );
        Assert.AreEqual(
            "nosniff",
            string.Join(",", svgResp.Headers.GetValues("X-Content-Type-Options"))
        );
        var etag = svgResp.Headers.ETag?.Tag;
        Assert.IsFalse(string.IsNullOrWhiteSpace(etag));
        var svgText = await svgResp.Content.ReadAsStringAsync();
        StringAssert.Contains(svgText, "Inside Shape");
        Assert.IsFalse(svgText.Contains("Secret Outside Shape"));

        using var condReq = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/public/share/{link.Token}/svg?frame=other-frame&theme=light"
        );
        condReq.Headers.TryAddWithoutValidation("If-None-Match", etag);
        var notModResp = await _anonClient.SendAsync(condReq);
        Assert.AreEqual(HttpStatusCode.NotModified, notModResp.StatusCode);

        // Anonymous GET PNG -> valid PNG signature bytes + 304
        var pngResp = await _anonClient.GetAsync($"/api/public/share/{link.Token}/png");
        Assert.AreEqual(HttpStatusCode.OK, pngResp.StatusCode);
        Assert.AreEqual("image/png", pngResp.Content.Headers.ContentType?.MediaType);
        var pngBytes = await pngResp.Content.ReadAsByteArrayAsync();
        Assert.IsGreaterThan(8, pngBytes.Length);
        Assert.AreEqual(0x89, pngBytes[0]);
        Assert.AreEqual((byte)'P', pngBytes[1]);
        Assert.AreEqual((byte)'N', pngBytes[2]);
        Assert.AreEqual((byte)'G', pngBytes[3]);

        // Revoke -> anonymous JSON/SVG/PNG all return 404
        var revokeResp = await _ownerClient.DeleteAsync(
            $"/api/boards/{board.Id}/share-links/{link.Id}"
        );
        Assert.AreEqual(HttpStatusCode.NoContent, revokeResp.StatusCode);

        Assert.AreEqual(
            HttpStatusCode.NotFound,
            (await _anonClient.GetAsync($"/api/public/share/{link.Token}")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.NotFound,
            (await _anonClient.GetAsync($"/api/public/share/{link.Token}/svg")).StatusCode
        );
        Assert.AreEqual(
            HttpStatusCode.NotFound,
            (await _anonClient.GetAsync($"/api/public/share/{link.Token}/png")).StatusCode
        );

        // Verify expired link also returns 404
        var expResp = await _ownerClient.PostAsJsonAsync(
            $"/api/boards/{board.Id}/share-links",
            new CreateBoardShareLinkRequest(Label: "Will Expire")
        );
        var expLink = (await expResp.Content.ReadFromJsonAsync<BoardShareLinkDto>())!;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.BoardShareLinks.FirstAsync(l => l.Id == expLink.Id);
            entity.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-5);
            await db.SaveChangesAsync();
        }
        Assert.AreEqual(
            HttpStatusCode.NotFound,
            (await _anonClient.GetAsync($"/api/public/share/{expLink.Token}")).StatusCode
        );

        Assert.IsNotNull(ownerAuth);
    }

    [TestMethod]
    public async Task ShareLinks_BlindThinkMode_RedactsStickyNoteTextAndAuthor()
    {
        await RegisterAsync(_ownerClient, "blind_owner@example.com", "blindowner");
        var createBoardResp = await _ownerClient.PostAsJsonAsync(
            "/api/boards",
            new CreateBoardRequest("Blind Think Board", null, null, null, null)
        );
        var board = (await createBoardResp.Content.ReadFromJsonAsync<BoardDetailDto>())!;

        var canvasJson = JsonSerializer.Serialize(
            new
            {
                shapes = new object[]
                {
                    new
                    {
                        id = "sticky-1",
                        type = "sticky-note",
                        x = 100,
                        y = 100,
                        width = 140,
                        height = 140,
                        fillColor = "#fffbeb",
                        strokeColor = "#d97706",
                        strokeWidth = 2,
                        text = "Super Secret Idea",
                        authorName = "blindowner",
                        showAuthor = true,
                        zIndex = 1,
                    },
                },
                connections = Array.Empty<object>(),
            }
        );
        await _ownerClient.PutAsJsonAsync(
            $"/api/boards/{board.Id}/canvas",
            new UpdateCanvasDataRequest(canvasJson)
        );
        await _ownerClient.PutAsJsonAsync(
            $"/api/boards/{board.Id}",
            new UpdateBoardRequest(
                Name: board.Name,
                Description: null,
                BackgroundType: board.BackgroundType,
                BackgroundColor: null,
                BackgroundOpacity: 1,
                Mode: BoardMode.ThinkMode,
                ThinkModeConfigJson: "{\"hideOthersWriting\":true,\"facilitatorReveal\":false}"
            )
        );

        var linkResp = await _ownerClient.PostAsJsonAsync(
            $"/api/boards/{board.Id}/share-links",
            new CreateBoardShareLinkRequest(Label: "Public Blind View")
        );
        var link = (await linkResp.Content.ReadFromJsonAsync<BoardShareLinkDto>())!;

        var pubJson = await _anonClient.GetStringAsync($"/api/public/share/{link.Token}");
        Assert.IsFalse(pubJson.Contains("Super Secret Idea"));
        Assert.IsFalse(pubJson.Contains("\"authorName\":\"blindowner\""));

        var pubSvg = await _anonClient.GetStringAsync($"/api/public/share/{link.Token}/svg");
        Assert.IsFalse(pubSvg.Contains("Super Secret Idea"));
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
        Assert.AreEqual(HttpStatusCode.OK, resp.StatusCode);
        var auth = (await resp.Content.ReadFromJsonAsync<AuthResponse>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );
        return auth;
    }
}
