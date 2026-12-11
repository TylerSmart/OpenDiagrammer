using System.Text.Json;
using Microsoft.Playwright;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace App.Client.E2ETests;

[TestClass]
public sealed class McpAndPatE2ETests : E2ETestBase
{
    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task PersonalAccessToken_MintInUI_ExecuteMcpTools_VerifyLastUsed()
    {
        await RegisterAndLoginAsync();

        await Page.Locator(".user-profile-btn").ClickAsync();
        var tokensMenuItem = Page.Locator(
            "button[mat-menu-item]",
            new() { HasText = "MCP & API Tokens" }
        );
        await Expect(tokensMenuItem).ToBeVisibleAsync();
        await tokensMenuItem.ClickAsync();

        var dialog = Page.Locator("app-account-settings-dialog");
        await Expect(dialog).ToBeVisibleAsync();

        var activeTab = dialog.Locator(".mat-mdc-tab[aria-selected='true']");
        await Expect(activeTab).ToContainTextAsync("MCP Tokens");
        await Expect(dialog.Locator(".mcp-config-card")).ToBeVisibleAsync();

        await dialog.Locator("input[formcontrolname='name']").FillAsync("E2E MCP Client");
        await dialog.Locator("mat-select[formcontrolname='expirationDays']").ClickAsync();
        await Page.Locator("mat-option", new() { HasText = "30 days" }).ClickAsync();
        await dialog.Locator("button.generate-btn").ClickAsync();

        var secretCode = dialog.Locator(".pat-secret-value");
        await Expect(secretCode).ToBeVisibleAsync();
        var plaintextToken = (await secretCode.InnerTextAsync()).Trim();
        Assert.StartsWith("pat_", plaintextToken);

        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(new Uri(ServerUrl), "/api/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string>
                {
                    ["Authorization"] = $"Bearer {plaintextToken}",
                },
            },
            httpClient: httpClient,
            ownsHttpClient: false
        );

        await using var mcpClient = await McpClient.CreateAsync(transport);

        var tools = await mcpClient.ListToolsAsync();
        var toolNames = tools.Select(t => t.Name).ToHashSet();
        Assert.Contains("list_boards", toolNames);
        Assert.Contains("get_board", toolNames);
        Assert.Contains("create_board", toolNames);
        Assert.Contains("list_board_revisions", toolNames);
        Assert.Contains("create_diagram", toolNames);
        Assert.Contains("upsert_shapes", toolNames);
        Assert.Contains("connect_shapes", toolNames);
        Assert.Contains("configure_think_mode", toolNames);

        var boardName = $"MCP Board {Guid.NewGuid():N}"[..20];
        var createResult = await mcpClient.CallToolAsync(
            "create_board",
            new Dictionary<string, object?>
            {
                ["name"] = boardName,
                ["description"] = "Created over E2E MCP",
            }
        );
        Assert.AreNotEqual(true, createResult.IsError);
        StringAssert.Contains(((TextContentBlock)createResult.Content[0]).Text, boardName);

        var listResult = await mcpClient.CallToolAsync("list_boards");
        Assert.AreNotEqual(true, listResult.IsError);
        StringAssert.Contains(((TextContentBlock)listResult.Content[0]).Text, boardName);

        // Close and re-open dialog to verify Last used is populated
        await dialog.Locator("button[aria-label='Close account settings']").ClickAsync();
        await Expect(dialog).ToHaveCountAsync(0);

        await Page.Locator(".user-profile-btn").ClickAsync();
        await Page.Locator("button[mat-menu-item]", new() { HasText = "MCP & API Tokens" })
            .ClickAsync();
        await Expect(dialog).ToBeVisibleAsync();
        await Expect(dialog.Locator(".token-item", new() { HasText = "E2E MCP Client" }))
            .Not.ToContainTextAsync("Never used");
    }

    [TestMethod]
    [Timeout(DefaultTestTimeoutMs, CooperativeCancellation = true)]
    public async Task McpDiagramTools_CreateAndMutateDiagram_RenderLiveInOpenBrowser()
    {
        await RegisterAndLoginAsync();

        await Page.Locator(".user-profile-btn").ClickAsync();
        await Page.Locator("button[mat-menu-item]", new() { HasText = "MCP & API Tokens" })
            .ClickAsync();
        var dialog = Page.Locator("app-account-settings-dialog");
        await Expect(dialog).ToBeVisibleAsync();

        await dialog.Locator("input[formcontrolname='name']").FillAsync("Live Diagram MCP");
        await dialog.Locator("button.generate-btn").ClickAsync();
        var secretCode = dialog.Locator(".pat-secret-value");
        await Expect(secretCode).ToBeVisibleAsync();
        var plaintextToken = (await secretCode.InnerTextAsync()).Trim();

        await dialog.Locator("button[aria-label='Close account settings']").ClickAsync();
        await Expect(dialog).ToHaveCountAsync(0);

        using var httpClient = new HttpClient { BaseAddress = new Uri(ServerUrl) };
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(new Uri(ServerUrl), "/api/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string>
                {
                    ["Authorization"] = $"Bearer {plaintextToken}",
                },
            },
            httpClient: httpClient,
            ownsHttpClient: false
        );

        await using var mcpClient = await McpClient.CreateAsync(transport);

        var diagramResult = await mcpClient.CallToolAsync(
            "create_diagram",
            new Dictionary<string, object?>
            {
                ["name"] = "E2E Live MCP Architecture",
                ["layout"] = "LeftToRight",
                ["frames"] = new object[]
                {
                    new { id = "frame-arch", title = "System Architecture" },
                },
                ["shapes"] = new object[]
                {
                    new
                    {
                        id = "api",
                        type = "rounded-rectangle",
                        text = "API Service",
                        color = "blue",
                        frameId = "frame-arch",
                    },
                    new
                    {
                        id = "db",
                        type = "flowchart-database",
                        text = "Primary DB",
                        color = "amber",
                        frameId = "frame-arch",
                    },
                    new
                    {
                        id = "model",
                        type = "uml-class",
                        color = "purple",
                        frameId = "frame-arch",
                        umlClass = new
                        {
                            className = "DiagramBoard",
                            attributes = new[] { "+ id: Guid" },
                            methods = new[] { "+ sync(): void" },
                        },
                    },
                    new
                    {
                        id = "note",
                        type = "sticky-note",
                        text = "Auto-synced",
                        color = "yellow",
                    },
                },
                ["connections"] = new object[]
                {
                    new
                    {
                        id = "conn-sql",
                        sourceShapeId = "api",
                        targetShapeId = "db",
                        text = "SQL",
                    },
                },
            }
        );
        Assert.AreNotEqual(true, diagramResult.IsError);
        var diagramText = ((TextContentBlock)diagramResult.Content[0]).Text;
        using var diagramJson = JsonDocument.Parse(diagramText);
        var boardId = diagramJson.RootElement.GetProperty("boardId").GetGuid();
        Assert.IsGreaterThan(
            0,
            diagramJson.RootElement.GetProperty("shapeBounds").GetArrayLength()
        );
        Assert.IsGreaterThan(
            0,
            diagramJson.RootElement.GetProperty("connectionRoutes").GetArrayLength()
        );
        Assert.IsTrue(diagramJson.RootElement.TryGetProperty("diagnostics", out _));

        await Page.GotoAsync($"{ServerUrl}/board/{boardId}");
        await Expect(Page.Locator("app-canvas-shape[data-shape-id='frame-arch']"))
            .ToBeVisibleAsync();
        await Expect(Page.Locator("app-canvas-shape[data-shape-id='api']"))
            .ToContainTextAsync("API Service");
        await Expect(Page.Locator("app-canvas-shape[data-shape-id='db']"))
            .ToContainTextAsync("Primary DB");
        await Expect(Page.Locator("app-canvas-shape[data-shape-id='model']"))
            .ToContainTextAsync("DiagramBoard");
        await Expect(Page.Locator("app-canvas-shape[data-shape-id='note']"))
            .ToContainTextAsync("Auto-synced");
        await Expect(Page.Locator("svg.canvas-connections-layer g.connection-group"))
            .ToHaveCountAsync(1);
        await Expect(Page.Locator("svg.canvas-connections-layer text.connection-label-text"))
            .ToContainTextAsync("SQL");

        // Wait until live SignalR / board session has completed JoinBoard and SyncInitialState
        await Expect(Page.Locator(".network-status-badge.status-online")).ToBeVisibleAsync();
        await Expect(Page.Locator(".presence-avatars-group .presence-avatar")).ToHaveCountAsync(1);

        var upsertRes = await mcpClient.CallToolAsync(
            "upsert_shapes",
            new Dictionary<string, object?>
            {
                ["boardId"] = boardId,
                ["shapes"] = new object[]
                {
                    new
                    {
                        id = "live-cache",
                        type = "rounded-rectangle",
                        text = "Live Redis Cache",
                        color = "green",
                        x = 800,
                        y = 220,
                    },
                },
            }
        );
        Assert.AreNotEqual(true, upsertRes.IsError);

        var connectRes = await mcpClient.CallToolAsync(
            "connect_shapes",
            new Dictionary<string, object?>
            {
                ["boardId"] = boardId,
                ["connections"] = new object[]
                {
                    new
                    {
                        id = "conn-cache",
                        sourceShapeId = "api",
                        targetShapeId = "live-cache",
                        text = "Cache Hit",
                    },
                },
            }
        );
        Assert.AreNotEqual(true, connectRes.IsError);

        var thinkRes = await mcpClient.CallToolAsync(
            "configure_think_mode",
            new Dictionary<string, object?>
            {
                ["boardId"] = boardId,
                ["action"] = "start",
                ["timerSeconds"] = 300,
                ["viewerParticipation"] = true,
            }
        );
        Assert.AreNotEqual(true, thinkRes.IsError);

        // Assert live updates appear in the open browser tab without reloading
        await Expect(Page.Locator("app-canvas-shape[data-shape-id='live-cache']"))
            .ToContainTextAsync("Live Redis Cache");
        await Expect(Page.Locator("svg.canvas-connections-layer g.connection-group"))
            .ToHaveCountAsync(2);
        await Expect(Page.Locator("svg.canvas-connections-layer")).ToContainTextAsync("Cache Hit");
        await Expect(Page.Locator(".think-mode-bar")).ToBeVisibleAsync();

        // Render live board as PNG image via MCP and verify ImageContentBlock + diagnostics metadata
        var renderRes = await mcpClient.CallToolAsync(
            "render_board_image",
            new Dictionary<string, object?> { ["boardId"] = boardId, ["includeAnnotations"] = true }
        );
        Assert.AreNotEqual(true, renderRes.IsError);
        var pngBlock = (ImageContentBlock)renderRes.Content[0];
        Assert.AreEqual("image/png", pngBlock.MimeType);
        byte[] pngMagic = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        CollectionAssert.AreEqual(pngMagic, pngBlock.DecodedData.ToArray()[..8]);
        var metaBlock = (TextContentBlock)renderRes.Content[1];
        Assert.IsTrue(
            JsonDocument.Parse(metaBlock.Text).RootElement.TryGetProperty("diagnostics", out _)
        );
    }
}
