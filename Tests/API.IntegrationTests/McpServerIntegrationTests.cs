using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using App.Core.Authentication;
using App.Core.Boards;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace App.API.IntegrationTests;

[TestClass]
public sealed class McpServerIntegrationTests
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
    public async Task McpEndpoint_WhenUnauthenticated_ReturnsUnauthorized()
    {
        var response = await _client.PostAsync(
            "/api/mcp",
            new StringContent("{}", Encoding.UTF8, "application/json")
        );
        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task McpEndpoint_WhenUsingJwtToken_ReturnsUnauthorized()
    {
        var auth = await RegisterAndAuthorizeAsync(
            "jwttest@example.com",
            "jwttest",
            "Password123!"
        );
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/mcp")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.Token);

        var response = await _client.SendAsync(request);
        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task McpEndpoint_WhenUsingRevokedPat_ReturnsUnauthorized()
    {
        await RegisterAndAuthorizeAsync("revoked@example.com", "revokeduser", "Password123!");
        var pat = await CreatePatAsync("Revokable");

        var revokeResponse = await _client.PostAsync(
            $"/api/account/tokens/{pat.Token.Id}/revoke",
            null
        );
        Assert.AreEqual(HttpStatusCode.OK, revokeResponse.StatusCode);

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/mcp")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pat.PlaintextToken);

        var response = await _client.SendAsync(request);
        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    public async Task McpClient_ListAndExecuteBoardTools_EnforcesOwnershipAndUpdatesLastUsed()
    {
        await RegisterAndAuthorizeAsync("tooltester@example.com", "tooltester", "Password123!");
        var pat = await CreatePatAsync("Tool Tester");

        await using var mcpClient = await CreateMcpClientAsync(_factory, pat.PlaintextToken);

        var tools = await mcpClient.ListToolsAsync();
        Assert.IsNotNull(tools);

        var expectedAnnotations = new Dictionary<
            string,
            (bool ReadOnly, bool Destructive, bool Idempotent, bool OpenWorld)
        >(StringComparer.Ordinal)
        {
            ["get_diagram_catalog"] = (true, false, true, false),
            ["list_boards"] = (true, false, true, false),
            ["get_board"] = (true, false, true, false),
            ["create_board"] = (false, false, false, false),
            ["update_board_settings"] = (false, false, true, false),
            ["delete_board"] = (false, true, false, false),
            ["create_diagram"] = (false, false, false, false),
            ["apply_diagram_changes"] = (false, true, false, false),
            ["upsert_shapes"] = (false, false, true, false),
            ["connect_shapes"] = (false, false, true, false),
            ["create_frame"] = (false, false, false, false),
            ["delete_diagram_elements"] = (false, true, true, false),
            ["auto_layout_diagram"] = (false, false, true, false),
            ["configure_think_mode"] = (false, false, false, false),
            ["list_board_revisions"] = (true, false, true, false),
            ["create_board_revision"] = (false, false, false, false),
            ["restore_board_revision"] = (false, true, false, false),
            ["export_board_svg"] = (true, false, true, false),
            ["render_board_image"] = (true, false, true, false),
            ["manage_board_members"] = (false, true, false, false),
            ["export_mermaid"] = (true, false, true, false),
            ["import_mermaid"] = (false, false, false, false),
            ["import_sql_erd"] = (false, false, false, false),
            ["import_architecture_spec"] = (false, false, false, false),
            ["manage_share_links"] = (false, true, false, false),
            ["synthesize_think_mode"] = (false, false, false, false),
            ["duplicate_board"] = (false, false, false, false),
        };

        Assert.HasCount(expectedAnnotations.Count, tools);
        foreach (var expected in expectedAnnotations)
        {
            var tool = tools.FirstOrDefault(t => t.Name == expected.Key);
            Assert.IsNotNull(tool, $"Missing expected MCP tool: {expected.Key}");
            var annotations = tool.ProtocolTool.Annotations;
            Assert.IsNotNull(
                annotations,
                $"Expected explicit ToolAnnotations for '{expected.Key}'."
            );
            Assert.AreEqual(
                expected.Value.ReadOnly,
                annotations.ReadOnlyHint,
                $"ReadOnlyHint mismatch for '{expected.Key}'."
            );
            Assert.AreEqual(
                expected.Value.Destructive,
                annotations.DestructiveHint,
                $"DestructiveHint mismatch for '{expected.Key}'."
            );
            Assert.AreEqual(
                expected.Value.Idempotent,
                annotations.IdempotentHint,
                $"IdempotentHint mismatch for '{expected.Key}'."
            );
            Assert.AreEqual(
                expected.Value.OpenWorld,
                annotations.OpenWorldHint,
                $"OpenWorldHint mismatch for '{expected.Key}'."
            );
        }

        var createResult = await mcpClient.CallToolAsync(
            "create_board",
            new Dictionary<string, object?>
            {
                ["name"] = "MCP Automated Board",
                ["description"] = "Created over Streamable HTTP MCP",
            }
        );
        Assert.AreNotEqual(true, createResult.IsError);
        var createdJson = ((TextContentBlock)createResult.Content[0]).Text;
        using var createdDoc = JsonDocument.Parse(createdJson);
        var boardId = createdDoc.RootElement.GetProperty("id").GetGuid();

        var listResult = await mcpClient.CallToolAsync("list_boards");
        Assert.AreNotEqual(true, listResult.IsError);
        var listJson = ((TextContentBlock)listResult.Content[0]).Text;
        StringAssert.Contains(listJson, "MCP Automated Board");

        var getResult = await mcpClient.CallToolAsync(
            "get_board",
            new Dictionary<string, object?> { ["boardId"] = boardId }
        );
        Assert.AreNotEqual(true, getResult.IsError);
        StringAssert.Contains(
            ((TextContentBlock)getResult.Content[0]).Text,
            "Created over Streamable HTTP MCP"
        );

        var revResult = await mcpClient.CallToolAsync(
            "list_board_revisions",
            new Dictionary<string, object?> { ["boardId"] = boardId }
        );
        Assert.AreNotEqual(true, revResult.IsError);

        var boardsAfter = await _client.GetFromJsonAsync<List<BoardSummaryDto>>("/api/boards");
        Assert.IsNotNull(boardsAfter);
        Assert.IsTrue(boardsAfter.Any(b => b.Id == boardId && b.Name == "MCP Automated Board"));

        var tokensAfter = await _client.GetFromJsonAsync<List<PersonalAccessTokenDto>>(
            "/api/account/tokens"
        );
        Assert.IsNotNull(tokensAfter);
        Assert.IsTrue(tokensAfter.Any(t => t.Id == pat.Token.Id && t.LastUsedAt is not null));
    }

    [TestMethod]
    public async Task McpClient_PromptsResourcesAndFullDiagramLifecycle_WorkEndToEnd()
    {
        await RegisterAndAuthorizeAsync("architect@example.com", "architect", "Password123!");
        var pat = await CreatePatAsync("Diagram Designer");
        await using var mcpClient = await CreateMcpClientAsync(_factory, pat.PlaintextToken);

        // 1. Verify Prompts & Resources
        var prompts = await mcpClient.ListPromptsAsync();
        var promptNames = prompts.Select(p => p.Name).ToHashSet();
        Assert.Contains("architecture_diagram", promptNames);
        Assert.Contains("flowchart_diagram", promptNames);
        Assert.Contains("uml_class_diagram", promptNames);
        Assert.Contains("brainstorm_session", promptNames);

        var archPrompt = await mcpClient.GetPromptAsync(
            "architecture_diagram",
            new Dictionary<string, object?>
            {
                ["systemDescription"] = "Web UI -> API -> SQL Server",
                ["boardName"] = "Order Architecture",
            }
        );
        Assert.IsNotEmpty(archPrompt.Messages);
        StringAssert.Contains(
            ((TextContentBlock)archPrompt.Messages[0].Content).Text,
            "create_diagram"
        );

        var resources = await mcpClient.ListResourcesAsync();
        Assert.IsTrue(resources.Any(r => r.Uri == "opendiagrammer://catalog/shapes-and-styles"));
        var templates = await mcpClient.ListResourceTemplatesAsync();
        Assert.IsTrue(templates.Any(t => t.UriTemplate == "opendiagrammer://boards/{boardId}/svg"));
        Assert.IsTrue(
            templates.Any(t => t.UriTemplate == "opendiagrammer://boards/{boardId}/image")
        );

        var catalogRes = await mcpClient.ReadResourceAsync(
            "opendiagrammer://catalog/shapes-and-styles"
        );
        var catalogText = ((TextResourceContents)catalogRes.Contents[0]).Text;
        StringAssert.Contains(catalogText, "flowchart-database");
        StringAssert.Contains(catalogText, "uml-class");

        var catalogToolRes = await mcpClient.CallToolAsync("get_diagram_catalog");
        Assert.AreNotEqual(true, catalogToolRes.IsError);
        StringAssert.Contains(
            ((TextContentBlock)catalogToolRes.Content[0]).Text,
            "presentation-16-9"
        );

        // 2. One-shot create_diagram with frames, UML, flowchart, sticky notes, and LeftToRight layout
        var createDiagramResult = await mcpClient.CallToolAsync(
            "create_diagram",
            new Dictionary<string, object?>
            {
                ["name"] = "Payment Platform",
                ["description"] = "Generated via MCP",
                ["layout"] = "LeftToRight",
                ["frames"] = new object[]
                {
                    new { id = "frame-edge", title = "Edge Layer" },
                    new { id = "frame-core", title = "Core Services" },
                },
                ["shapes"] = new object[]
                {
                    new
                    {
                        id = "client",
                        type = "uml-actor",
                        text = "Customer",
                        color = "blue",
                        frameId = "frame-edge",
                    },
                    new
                    {
                        id = "gateway",
                        type = "rounded-rectangle",
                        text = "API Gateway",
                        color = "teal",
                        frameId = "frame-edge",
                    },
                    new
                    {
                        id = "order-class",
                        type = "uml-class",
                        color = "purple",
                        frameId = "frame-core",
                        umlClass = new
                        {
                            className = "OrderService",
                            attributes = new[] { "+ repo: IOrderRepo" },
                            methods = new[] { "+ createOrder(): Guid" },
                        },
                    },
                    new
                    {
                        id = "db",
                        type = "flowchart-database",
                        text = "Orders DB",
                        color = "amber",
                        frameId = "frame-core",
                    },
                    new
                    {
                        id = "note-1",
                        type = "sticky-note",
                        text = "Idempotent retries",
                        color = "yellow",
                    },
                },
                ["connections"] = new object[]
                {
                    new
                    {
                        id = "c-1",
                        sourceShapeId = "client",
                        targetShapeId = "gateway",
                        text = "HTTPS",
                    },
                    new
                    {
                        id = "c-2",
                        sourceShapeId = "gateway",
                        targetShapeId = "order-class",
                        text = "gRPC",
                    },
                    new
                    {
                        id = "c-3",
                        sourceShapeId = "order-class",
                        targetShapeId = "db",
                        text = "EF Core",
                    },
                },
            }
        );
        Assert.AreNotEqual(true, createDiagramResult.IsError, GetToolText(createDiagramResult));
        using var createDoc = JsonDocument.Parse(GetToolText(createDiagramResult));
        var boardId = createDoc.RootElement.GetProperty("boardId").GetGuid();
        Assert.AreEqual(7, createDoc.RootElement.GetProperty("totalShapes").GetInt32());
        Assert.AreEqual(2, createDoc.RootElement.GetProperty("totalFrames").GetInt32());
        Assert.AreEqual(3, createDoc.RootElement.GetProperty("totalConnections").GetInt32());
        Assert.IsTrue(
            createDoc.RootElement.TryGetProperty("shapeBounds", out var createShapeBounds)
                && createShapeBounds.GetArrayLength() == 7
        );
        Assert.IsTrue(
            createDoc.RootElement.TryGetProperty("connectionRoutes", out var createConnRoutes)
                && createConnRoutes.GetArrayLength() == 3
                && createConnRoutes[0].GetProperty("routePoints").GetArrayLength() >= 2
        );
        Assert.IsTrue(createDoc.RootElement.TryGetProperty("diagnostics", out _));

        // 3. Verify get_board excludes raw crdtState/canvasDataJson and includes structured diagram
        var getBoardResult = await mcpClient.CallToolAsync(
            "get_board",
            new Dictionary<string, object?> { ["boardId"] = boardId }
        );
        var getBoardText = GetToolText(getBoardResult);
        Assert.IsFalse(getBoardText.Contains("crdtState", StringComparison.OrdinalIgnoreCase));
        StringAssert.Contains(getBoardText, "OrderService");
        StringAssert.Contains(getBoardText, "Orders DB");
        using (var getDoc = JsonDocument.Parse(getBoardText))
        {
            var diagEl = getDoc.RootElement.GetProperty("diagram");
            Assert.AreEqual(7, diagEl.GetProperty("shapeBounds").GetArrayLength());
            Assert.AreEqual(3, diagEl.GetProperty("connectionRoutes").GetArrayLength());
            Assert.IsTrue(diagEl.TryGetProperty("diagnostics", out _));
        }

        // Verify REST board endpoint persisted both CanvasDataJson and CrdtState
        var restBoard = await _client.GetFromJsonAsync<BoardDetailDto>($"/api/boards/{boardId}");
        Assert.IsNotNull(restBoard);
        Assert.IsFalse(string.IsNullOrWhiteSpace(restBoard.CanvasDataJson));
        Assert.IsNotNull(restBoard.CrdtState);
        Assert.IsNotEmpty(restBoard.CrdtState);

        // 4. Save revision 1, then iteratively mutate (upsert_shapes, connect_shapes, create_frame, auto_layout, delete_diagram_elements)
        var rev1Res = await mcpClient.CallToolAsync(
            "create_board_revision",
            new Dictionary<string, object?> { ["boardId"] = boardId, ["title"] = "Baseline v1" }
        );
        Assert.AreNotEqual(true, rev1Res.IsError, GetToolText(rev1Res));
        var rev1Id = JsonDocument
            .Parse(GetToolText(rev1Res))
            .RootElement.GetProperty("id")
            .GetGuid();

        var upsertRes = await mcpClient.CallToolAsync(
            "upsert_shapes",
            new Dictionary<string, object?>
            {
                ["boardId"] = boardId,
                ["shapes"] = new object[]
                {
                    new
                    {
                        id = "cache",
                        type = "flowchart-database",
                        text = "Redis Cache",
                        color = "red",
                        frameId = "frame-core",
                    },
                    new { id = "gateway", text = "Edge API Gateway" },
                },
            }
        );
        Assert.AreNotEqual(true, upsertRes.IsError, GetToolText(upsertRes));

        var connectRes = await mcpClient.CallToolAsync(
            "connect_shapes",
            new Dictionary<string, object?>
            {
                ["boardId"] = boardId,
                ["connections"] = new object[]
                {
                    new
                    {
                        id = "c-cache",
                        sourceShapeId = "order-class",
                        targetShapeId = "cache",
                        routing = "curved",
                        pattern = "dashed",
                        text = "cache",
                    },
                },
            }
        );
        Assert.AreNotEqual(true, connectRes.IsError, GetToolText(connectRes));

        var createFrameRes = await mcpClient.CallToolAsync(
            "create_frame",
            new Dictionary<string, object?>
            {
                ["boardId"] = boardId,
                ["id"] = "frame-notes",
                ["title"] = "Notes",
                ["containShapeIds"] = new[] { "note-1" },
            }
        );
        Assert.AreNotEqual(true, createFrameRes.IsError, GetToolText(createFrameRes));

        var layoutRes = await mcpClient.CallToolAsync(
            "auto_layout_diagram",
            new Dictionary<string, object?> { ["boardId"] = boardId, ["layout"] = "TopToBottom" }
        );
        Assert.AreNotEqual(true, layoutRes.IsError, GetToolText(layoutRes));
        using (var layoutDoc = JsonDocument.Parse(GetToolText(layoutRes)))
        {
            Assert.IsTrue(layoutDoc.RootElement.TryGetProperty("shapeBounds", out _));
            Assert.IsTrue(layoutDoc.RootElement.TryGetProperty("connectionRoutes", out _));
            Assert.IsTrue(layoutDoc.RootElement.TryGetProperty("diagnostics", out _));
        }

        var deleteElRes = await mcpClient.CallToolAsync(
            "delete_diagram_elements",
            new Dictionary<string, object?>
            {
                ["boardId"] = boardId,
                ["shapeIds"] = new[] { "cache" },
            }
        );
        Assert.AreNotEqual(true, deleteElRes.IsError, GetToolText(deleteElRes));
        using var delDoc = JsonDocument.Parse(GetToolText(deleteElRes));
        Assert.IsTrue(
            delDoc
                .RootElement.GetProperty("deletedConnectionIds")
                .EnumerateArray()
                .Any(x => x.GetString() == "c-cache")
        );

        // 5. Apply batch changes with saveRevisionTitle, then export SVG via tool and resource
        var applyRes = await mcpClient.CallToolAsync(
            "apply_diagram_changes",
            new Dictionary<string, object?>
            {
                ["boardId"] = boardId,
                ["upsertShapes"] = new object[]
                {
                    new
                    {
                        id = "audit",
                        type = "flowchart-document",
                        text = "Audit Log",
                        color = "green",
                    },
                },
                ["saveRevisionTitle"] = "With Audit Log",
            }
        );
        Assert.AreNotEqual(true, applyRes.IsError, GetToolText(applyRes));
        Assert.AreNotEqual(
            JsonValueKind.Null,
            JsonDocument
                .Parse(GetToolText(applyRes))
                .RootElement.GetProperty("savedRevisionId")
                .ValueKind
        );

        var svgToolRes = await mcpClient.CallToolAsync(
            "export_board_svg",
            new Dictionary<string, object?> { ["boardId"] = boardId, ["theme"] = "dark" }
        );
        Assert.AreNotEqual(true, svgToolRes.IsError, GetToolText(svgToolRes));
        var svgToolText = JsonDocument
            .Parse(GetToolText(svgToolRes))
            .RootElement.GetProperty("svg")
            .GetString()!;
        StringAssert.Contains(svgToolText, "Edge API");
        StringAssert.Contains(svgToolText, "Gateway");
        StringAssert.Contains(svgToolText, "Audit Log");

        var svgResourceRes = await mcpClient.ReadResourceAsync(
            $"opendiagrammer://boards/{boardId}/svg"
        );
        StringAssert.Contains(
            ((TextResourceContents)svgResourceRes.Contents[0]).Text,
            "<svg xmlns=\"http://www.w3.org/2000/svg\""
        );

        var imageResourceRes = await mcpClient.ReadResourceAsync(
            $"opendiagrammer://boards/{boardId}/image"
        );
        var imageBlob = (BlobResourceContents)imageResourceRes.Contents[0];
        Assert.AreEqual("image/png", imageBlob.MimeType);
        byte[] pngMagic = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        CollectionAssert.AreEqual(pngMagic, imageBlob.DecodedData.ToArray()[..8]);

        var renderLightRes = await mcpClient.CallToolAsync(
            "render_board_image",
            new Dictionary<string, object?>
            {
                ["boardId"] = boardId,
                ["theme"] = "light",
                ["includeAnnotations"] = true,
                ["scale"] = 1.5,
            }
        );
        Assert.AreNotEqual(true, renderLightRes.IsError);
        var lightImageBlock = (ImageContentBlock)renderLightRes.Content[0];
        Assert.AreEqual("image/png", lightImageBlock.MimeType);
        CollectionAssert.AreEqual(pngMagic, lightImageBlock.DecodedData.ToArray()[..8]);
        var lightMetaBlock = (TextContentBlock)renderLightRes.Content[1];
        using (var metaDoc = JsonDocument.Parse(lightMetaBlock.Text))
        {
            Assert.AreEqual("light", metaDoc.RootElement.GetProperty("theme").GetString());
            Assert.IsTrue(metaDoc.RootElement.GetProperty("includeAnnotations").GetBoolean());
            Assert.IsGreaterThan(0, metaDoc.RootElement.GetProperty("pixelWidth").GetInt32());
            Assert.IsTrue(metaDoc.RootElement.TryGetProperty("diagnostics", out _));
        }

        var renderDarkFrameRes = await mcpClient.CallToolAsync(
            "render_board_image",
            new Dictionary<string, object?>
            {
                ["boardId"] = boardId,
                ["frameId"] = "frame-core",
                ["theme"] = "dark",
            }
        );
        Assert.AreNotEqual(true, renderDarkFrameRes.IsError);
        var darkImageBlock = (ImageContentBlock)renderDarkFrameRes.Content[0];
        Assert.AreEqual("image/png", darkImageBlock.MimeType);
        CollectionAssert.AreEqual(pngMagic, darkImageBlock.DecodedData.ToArray()[..8]);

        // Another unrelated user cannot render private board image
        using var outsiderClient = _factory.CreateClient();
        var outsiderAuth = await RegisterAsync(
            outsiderClient,
            "outsider_img@example.com",
            "outsider_img",
            "Password123!"
        );
        outsiderClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            outsiderAuth.Token
        );
        var outsiderPat = await CreatePatAsync(outsiderClient, "Outsider PAT");
        await using var outsiderMcp = await CreateMcpClientAsync(
            _factory,
            outsiderPat.PlaintextToken
        );
        var unauthorizedRender = await outsiderMcp.CallToolAsync(
            "render_board_image",
            new Dictionary<string, object?> { ["boardId"] = boardId }
        );
        Assert.IsTrue(unauthorizedRender.IsError);

        // 6. Restore Baseline v1 revision
        var restoreRes = await mcpClient.CallToolAsync(
            "restore_board_revision",
            new Dictionary<string, object?> { ["boardId"] = boardId, ["revisionId"] = rev1Id }
        );
        Assert.AreNotEqual(true, restoreRes.IsError, GetToolText(restoreRes));
        var restoredText = GetToolText(restoreRes);
        Assert.IsFalse(restoredText.Contains("Audit Log", StringComparison.Ordinal));
        StringAssert.Contains(restoredText, "API Gateway");

        // 7. Update board settings & delete board
        var updateSettingsRes = await mcpClient.CallToolAsync(
            "update_board_settings",
            new Dictionary<string, object?>
            {
                ["boardId"] = boardId,
                ["name"] = "Payment Platform v2",
                ["backgroundType"] = "GridDots",
            }
        );
        Assert.AreNotEqual(true, updateSettingsRes.IsError, GetToolText(updateSettingsRes));
        StringAssert.Contains(GetToolText(updateSettingsRes), "Payment Platform v2");

        var deleteBoardRes = await mcpClient.CallToolAsync(
            "delete_board",
            new Dictionary<string, object?> { ["boardId"] = boardId }
        );
        Assert.AreNotEqual(true, deleteBoardRes.IsError, GetToolText(deleteBoardRes));

        var missingGet = await mcpClient.CallToolAsync(
            "get_board",
            new Dictionary<string, object?> { ["boardId"] = boardId }
        );
        Assert.IsTrue(missingGet.IsError);
    }

    [TestMethod]
    public async Task McpClient_EnforcesRbac_ThinkModeViewerParticipation_AndBroadcastsLiveSignalR()
    {
        using var factory = new CustomWebApplicationFactory().WithWebHostBuilder(builder =>
            builder.UseSetting("Authentication:Registration:Mode", "FirstUserOnly")
        );

        using var ownerClient = factory.CreateClient();
        var ownerAuth = await RegisterAsync(
            ownerClient,
            "mcp_owner@example.com",
            "mcp_owner",
            "Password123!"
        );
        ownerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            ownerAuth.Token
        );

        // Create invite for standard User (who will be a board Viewer) and Guest
        var viewerInviteResp = await ownerClient.PostAsJsonAsync(
            "/api/account/invites",
            new CreateUserInviteRequest("Viewer User", Role: AppRoles.User)
        );
        viewerInviteResp.EnsureSuccessStatusCode();
        var viewerInvite = (
            await viewerInviteResp.Content.ReadFromJsonAsync<CreatedUserInviteDto>()
        )!;

        var guestInviteResp = await ownerClient.PostAsJsonAsync(
            "/api/account/invites",
            new CreateUserInviteRequest("Guest User", Role: OpenDiagrammerRoleCatalog.GuestRole)
        );
        guestInviteResp.EnsureSuccessStatusCode();
        var guestInvite = (
            await guestInviteResp.Content.ReadFromJsonAsync<CreatedUserInviteDto>()
        )!;

        using var viewerClient = factory.CreateClient();
        var viewerAuth = await RegisterAsync(
            viewerClient,
            "mcp_viewer@example.com",
            "mcp_viewer",
            "Password123!",
            viewerInvite.PlaintextToken
        );
        viewerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            viewerAuth.Token
        );

        using var guestClient = factory.CreateClient();
        var guestAuth = await RegisterAsync(
            guestClient,
            "mcp_guest@example.com",
            "mcp_guest",
            "Password123!",
            guestInvite.PlaintextToken
        );
        guestClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            guestAuth.Token
        );

        var ownerPat = await CreatePatAsync(ownerClient, "Owner PAT");
        var viewerPat = await CreatePatAsync(viewerClient, "Viewer PAT");
        var guestPat = await CreatePatAsync(guestClient, "Guest PAT");

        await using var ownerMcp = await CreateMcpClientAsync(factory, ownerPat.PlaintextToken);
        await using var viewerMcp = await CreateMcpClientAsync(factory, viewerPat.PlaintextToken);
        await using var guestMcp = await CreateMcpClientAsync(factory, guestPat.PlaintextToken);

        // Guest cannot create boards or diagrams over MCP
        var guestCreateBoard = await guestMcp.CallToolAsync(
            "create_board",
            new Dictionary<string, object?> { ["name"] = "Guest Blocked" }
        );
        Assert.IsTrue(guestCreateBoard.IsError);

        var guestCreateDiagram = await guestMcp.CallToolAsync(
            "create_diagram",
            new Dictionary<string, object?> { ["name"] = "Guest Diagram Blocked" }
        );
        Assert.IsTrue(guestCreateDiagram.IsError);

        // Owner creates a board and adds Viewer via manage_board_members
        var created = await ownerMcp.CallToolAsync(
            "create_diagram",
            new Dictionary<string, object?>
            {
                ["name"] = "Live SignalR MCP Board",
                ["shapes"] = new object[]
                {
                    new
                    {
                        id = "n1",
                        type = "rectangle",
                        text = "Initial Node",
                        color = "blue",
                    },
                },
            }
        );
        Assert.AreNotEqual(true, created.IsError, GetToolText(created));
        var boardId = JsonDocument
            .Parse(GetToolText(created))
            .RootElement.GetProperty("boardId")
            .GetGuid();

        var addViewer = await ownerMcp.CallToolAsync(
            "manage_board_members",
            new Dictionary<string, object?>
            {
                ["boardId"] = boardId,
                ["action"] = "add",
                ["emailOrUsername"] = viewerAuth.Email,
                ["role"] = "Viewer",
            }
        );
        Assert.AreNotEqual(true, addViewer.IsError, GetToolText(addViewer));

        // Viewer is blocked from editing in Normal mode or changing Think Mode
        var viewerBlocked = await viewerMcp.CallToolAsync(
            "upsert_shapes",
            new Dictionary<string, object?>
            {
                ["boardId"] = boardId,
                ["shapes"] = new object[]
                {
                    new
                    {
                        id = "v1",
                        type = "rectangle",
                        text = "Nope",
                    },
                },
            }
        );
        Assert.IsTrue(viewerBlocked.IsError);

        var viewerThinkBlocked = await viewerMcp.CallToolAsync(
            "configure_think_mode",
            new Dictionary<string, object?>
            {
                ["boardId"] = boardId,
                ["action"] = "start",
                ["timerSeconds"] = 300,
            }
        );
        Assert.IsTrue(viewerThinkBlocked.IsError);

        // Connect live SignalR WebSocket as Owner to verify MCP broadcasts ReceiveCrdtUpdate & ReceiveBoardModeUpdate
        var (ws, _) = await ConnectSignalRAsync(factory, ownerClient, ownerAuth.Token, boardId);
        using (ws)
        {
            var startThinkRes = await ownerMcp.CallToolAsync(
                "configure_think_mode",
                new Dictionary<string, object?>
                {
                    ["boardId"] = boardId,
                    ["action"] = "start",
                    ["timerSeconds"] = 300,
                    ["viewerParticipation"] = true,
                    ["hideOthersWriting"] = false,
                }
            );
            Assert.AreNotEqual(true, startThinkRes.IsError, GetToolText(startThinkRes));

            var modeFrame = await ReceiveSignalRMessagesUntilAsync(
                ws,
                s => s.Contains("ReceiveBoardModeUpdate", StringComparison.Ordinal),
                TimeSpan.FromSeconds(3)
            );
            StringAssert.Contains(modeFrame, "ReceiveBoardModeUpdate");

            // Now Viewer CAN add a sticky-note during Think Mode with viewerParticipation=true, and SignalR receives CRDT update!
            var viewerSticky = await viewerMcp.CallToolAsync(
                "upsert_shapes",
                new Dictionary<string, object?>
                {
                    ["boardId"] = boardId,
                    ["shapes"] = new object[]
                    {
                        new
                        {
                            id = "v-note",
                            type = "sticky-note",
                            text = "Viewer Idea",
                            color = "green",
                        },
                    },
                }
            );
            Assert.AreNotEqual(true, viewerSticky.IsError, GetToolText(viewerSticky));

            var crdtFrame = await ReceiveSignalRMessagesUntilAsync(
                ws,
                s => s.Contains("ReceiveCrdtUpdate", StringComparison.Ordinal),
                TimeSpan.FromSeconds(3)
            );
            StringAssert.Contains(crdtFrame, "ReceiveCrdtUpdate");
        }
    }

    private static string GetToolText(CallToolResult result) =>
        ((TextContentBlock)result.Content[0]).Text;

    internal static async Task<McpClient> CreateMcpClientAsync(
        WebApplicationFactory<Program> factory,
        string token
    )
    {
        var testClient = factory.CreateClient();
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(testClient.BaseAddress!, "/api/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string>
                {
                    ["Authorization"] = $"Bearer {token}",
                },
            },
            httpClient: testClient,
            ownsHttpClient: true
        );
        return await McpClient.CreateAsync(transport);
    }

    private async Task<AuthResponse> RegisterAndAuthorizeAsync(
        string email,
        string username,
        string password
    )
    {
        var auth = await RegisterAsync(_client, email, username, password);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );
        return auth;
    }

    private static async Task<AuthResponse> RegisterAsync(
        HttpClient client,
        string email,
        string username,
        string password,
        string? inviteToken = null
    )
    {
        var response = await client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, username, password, inviteToken)
        );
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(auth);
        return auth;
    }

    private Task<CreatedPersonalAccessTokenDto> CreatePatAsync(string name) =>
        CreatePatAsync(_client, name);

    private static async Task<CreatedPersonalAccessTokenDto> CreatePatAsync(
        HttpClient client,
        string name
    )
    {
        var response = await client.PostAsJsonAsync(
            "/api/account/tokens",
            new CreatePersonalAccessTokenRequest(name)
        );
        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<CreatedPersonalAccessTokenDto>();
        Assert.IsNotNull(created);
        return created;
    }

    private static async Task<(WebSocket Socket, string JoinResponse)> ConnectSignalRAsync(
        WebApplicationFactory<Program> factory,
        HttpClient client,
        string token,
        Guid boardId
    )
    {
        using var negReq = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/hubs/board/negotiate?negotiateVersion=1"
        );
        negReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var negResp = await client.SendAsync(negReq);
        negResp.EnsureSuccessStatusCode();
        using var negDoc = JsonDocument.Parse(await negResp.Content.ReadAsStringAsync());
        var connToken = negDoc.RootElement.GetProperty("connectionToken").GetString()!;

        var wsClient = factory.Server.CreateWebSocketClient();
        var ws = await wsClient.ConnectAsync(
            new Uri(
                factory.Server.BaseAddress!,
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
            // Return buffered frames on timeout
        }

        return sb.ToString();
    }

    [TestMethod]
    public async Task McpAndRest_DiagramAsCodeAndC4Links_RoundTripCleanly()
    {
        await RegisterAndAuthorizeAsync("dac@example.com", "dactester", "Password123!");
        var pat = await CreatePatAsync("DaC Token");
        await using var mcpClient = await CreateMcpClientAsync(_factory, pat.PlaintextToken);

        // 1. MCP import_mermaid creates a new board
        var importMermaidRes = await mcpClient.CallToolAsync(
            "import_mermaid",
            new Dictionary<string, object?>
            {
                ["name"] = "MCP Mermaid Flow",
                ["mermaidCode"] = "flowchart LR\n  a[API] --> b[(DB)]",
            }
        );
        Assert.IsFalse(importMermaidRes.IsError, GetFirstText(importMermaidRes));
        using var mermaidDoc = JsonDocument.Parse(GetFirstText(importMermaidRes));
        var boardId = mermaidDoc.RootElement.GetProperty("boardId").GetGuid();
        Assert.AreEqual(2, mermaidDoc.RootElement.GetProperty("totalShapes").GetInt32());
        Assert.AreEqual(1, mermaidDoc.RootElement.GetProperty("totalConnections").GetInt32());

        // 2. MCP export_mermaid & resource read
        var exportMermaidRes = await mcpClient.CallToolAsync(
            "export_mermaid",
            new Dictionary<string, object?> { ["boardId"] = boardId.ToString() }
        );
        Assert.IsFalse(exportMermaidRes.IsError, GetFirstText(exportMermaidRes));
        using var exportDoc = JsonDocument.Parse(GetFirstText(exportMermaidRes));
        var exportedCode = exportDoc.RootElement.GetProperty("mermaidCode").GetString()!;
        StringAssert.Contains(exportedCode, "flowchart LR");

        var resourceResp = await mcpClient.ReadResourceAsync(
            $"opendiagrammer://boards/{boardId}/mermaid"
        );
        var resourceText = resourceResp.Contents.OfType<TextResourceContents>().First().Text;
        StringAssert.Contains(resourceText, "flowchart");

        // 3. MCP import_sql_erd creates a board with ER tables and crow's-foot connector
        var sqlRes = await mcpClient.CallToolAsync(
            "import_sql_erd",
            new Dictionary<string, object?>
            {
                ["name"] = "MCP SQL ERD",
                ["sqlDdl"] = """
                CREATE TABLE users (id uuid PRIMARY KEY, email varchar(255) UNIQUE NOT NULL);
                CREATE TABLE orders (id uuid PRIMARY KEY, user_id uuid NOT NULL REFERENCES users(id));
                """,
            }
        );
        Assert.IsFalse(sqlRes.IsError, GetFirstText(sqlRes));
        using var sqlDoc = JsonDocument.Parse(GetFirstText(sqlRes));
        var erdBoardId = sqlDoc.RootElement.GetProperty("boardId").GetGuid();
        Assert.AreEqual(2, sqlDoc.RootElement.GetProperty("totalShapes").GetInt32());
        Assert.AreEqual(1, sqlDoc.RootElement.GetProperty("totalConnections").GetInt32());

        // 4. MCP import_architecture_spec (docker-compose)
        var archRes = await mcpClient.CallToolAsync(
            "import_architecture_spec",
            new Dictionary<string, object?>
            {
                ["name"] = "MCP Compose Arch",
                ["specContent"] = """
                services:
                  web:
                    image: nginx:alpine
                    depends_on:
                      - api
                  api:
                    build: ./api
                    depends_on:
                      - db
                  db:
                    image: postgres:16
                """,
            }
        );
        Assert.IsFalse(archRes.IsError, GetFirstText(archRes));
        using var archDoc = JsonDocument.Parse(GetFirstText(archRes));
        Assert.AreEqual(3, archDoc.RootElement.GetProperty("totalFrames").GetInt32());

        // 5. C4 drill-down links round-trip and clear via upsert_shapes
        var upsertLinkRes = await mcpClient.CallToolAsync(
            "upsert_shapes",
            new Dictionary<string, object?>
            {
                ["boardId"] = boardId.ToString(),
                ["shapes"] = new object[]
                {
                    new
                    {
                        id = "a",
                        linkBoardId = erdBoardId.ToString("D"),
                        linkFrameId = "frame-erd",
                        externalUrl = "https://docs.example.com/api",
                    },
                },
            }
        );
        Assert.IsFalse(upsertLinkRes.IsError, GetFirstText(upsertLinkRes));

        var getBoardRes = await mcpClient.CallToolAsync(
            "get_board",
            new Dictionary<string, object?> { ["boardId"] = boardId.ToString() }
        );
        using var boardDoc = JsonDocument.Parse(GetFirstText(getBoardRes));
        var shapeA = boardDoc
            .RootElement.GetProperty("diagram")
            .GetProperty("shapes")
            .EnumerateArray()
            .First(s => s.GetProperty("id").GetString() == "a");
        Assert.AreEqual(erdBoardId.ToString("D"), shapeA.GetProperty("linkBoardId").GetString());
        Assert.AreEqual("frame-erd", shapeA.GetProperty("linkFrameId").GetString());
        Assert.AreEqual(
            "https://docs.example.com/api",
            shapeA.GetProperty("externalUrl").GetString()
        );

        // 6. REST endpoints: GET mermaid, POST append, POST replace, 400 validation
        var getMermaidResp = await _client.GetAsync(
            $"/api/boards/{boardId}/mermaid?type=flowchart-td"
        );
        Assert.AreEqual(HttpStatusCode.OK, getMermaidResp.StatusCode);

        var appendResp = await _client.PostAsJsonAsync(
            $"/api/boards/{boardId}/import/mermaid",
            new ImportBoardMermaidRequest(
                "flowchart LR\n  x[Cache] --> y[(Redis)]",
                ReplaceExisting: false
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, appendResp.StatusCode);
        using var appendDoc = JsonDocument.Parse(await appendResp.Content.ReadAsStringAsync());
        Assert.AreEqual(4, appendDoc.RootElement.GetProperty("totalShapes").GetInt32());

        var replaceResp = await _client.PostAsJsonAsync(
            $"/api/boards/{boardId}/import/sql-erd",
            new ImportBoardSqlErdRequest(
                "CREATE TABLE items (id int PRIMARY KEY);",
                ReplaceExisting: true
            )
        );
        Assert.AreEqual(HttpStatusCode.OK, replaceResp.StatusCode);
        using var replaceDoc = JsonDocument.Parse(await replaceResp.Content.ReadAsStringAsync());
        Assert.AreEqual(1, replaceDoc.RootElement.GetProperty("totalShapes").GetInt32());

        var badMermaidResp = await _client.PostAsJsonAsync(
            $"/api/boards/{boardId}/import/mermaid",
            new ImportBoardMermaidRequest("pie title Invalid")
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, badMermaidResp.StatusCode);

        var badArchResp = await _client.PostAsJsonAsync(
            $"/api/boards/{boardId}/import/architecture",
            new ImportBoardArchitectureRequest("not a valid spec", Format: "auto")
        );
        Assert.AreEqual(HttpStatusCode.BadRequest, badArchResp.StatusCode);

        // 7. MCP manage_share_links (create, list, revoke)
        var createShareRes = await mcpClient.CallToolAsync(
            "manage_share_links",
            new Dictionary<string, object?>
            {
                ["boardId"] = boardId.ToString(),
                ["action"] = "create",
                ["label"] = "MCP Docs Link",
            }
        );
        Assert.IsFalse(createShareRes.IsError, GetFirstText(createShareRes));
        using var createShareDoc = JsonDocument.Parse(GetFirstText(createShareRes));
        var shareLinkId = createShareDoc.RootElement.GetProperty("id").GetGuid();
        var shareToken = createShareDoc.RootElement.GetProperty("token").GetString()!;
        StringAssert.Contains(
            createShareDoc.RootElement.GetProperty("markdownSnippet").GetString(),
            $"/api/public/share/{shareToken}/svg"
        );

        var listShareRes = await mcpClient.CallToolAsync(
            "manage_share_links",
            new Dictionary<string, object?>
            {
                ["boardId"] = boardId.ToString(),
                ["action"] = "list",
            }
        );
        Assert.IsFalse(listShareRes.IsError, GetFirstText(listShareRes));
        StringAssert.Contains(GetFirstText(listShareRes), shareToken);

        var revokeShareRes = await mcpClient.CallToolAsync(
            "manage_share_links",
            new Dictionary<string, object?>
            {
                ["boardId"] = boardId.ToString(),
                ["action"] = "revoke",
                ["shareLinkId"] = shareLinkId.ToString(),
            }
        );
        Assert.IsFalse(revokeShareRes.IsError, GetFirstText(revokeShareRes));

        // 8. Think Mode 2.0 configure + dot votes + synthesize_think_mode (MCP & REST)
        var thinkBoardRes = await mcpClient.CallToolAsync(
            "create_diagram",
            new Dictionary<string, object?>
            {
                ["name"] = "Think Mode 2 Board",
                ["shapes"] = new object[]
                {
                    new
                    {
                        id = "st1",
                        type = "sticky-note",
                        text = "Redis caching speed",
                        votes = new Dictionary<string, int> { ["alice"] = 3 },
                    },
                    new
                    {
                        id = "st2",
                        type = "sticky-note",
                        text = "API caching tier",
                        votes = new Dictionary<string, int> { ["bob"] = 1 },
                    },
                },
            }
        );
        Assert.IsFalse(thinkBoardRes.IsError, GetFirstText(thinkBoardRes));
        using var thinkBoardDoc = JsonDocument.Parse(GetFirstText(thinkBoardRes));
        var thinkBoardId = thinkBoardDoc.RootElement.GetProperty("boardId").GetGuid();

        var cfgThinkRes = await mcpClient.CallToolAsync(
            "configure_think_mode",
            new Dictionary<string, object?>
            {
                ["boardId"] = thinkBoardId.ToString(),
                ["action"] = "start",
                ["phase"] = "vote",
                ["votesPerUser"] = 4,
                ["anonymousStickies"] = true,
            }
        );
        Assert.IsFalse(cfgThinkRes.IsError, GetFirstText(cfgThinkRes));
        using var cfgDoc = JsonDocument.Parse(GetFirstText(cfgThinkRes));
        var cfgEl = cfgDoc.RootElement.GetProperty("thinkModeConfig");
        Assert.AreEqual("vote", cfgEl.GetProperty("phase").GetString());
        Assert.AreEqual(4, cfgEl.GetProperty("votesPerUser").GetInt32());
        Assert.IsTrue(cfgEl.GetProperty("anonymousStickies").GetBoolean());

        var synthRes = await mcpClient.CallToolAsync(
            "synthesize_think_mode",
            new Dictionary<string, object?>
            {
                ["boardId"] = thinkBoardId.ToString(),
                ["applyClusterColors"] = true,
            }
        );
        Assert.IsFalse(synthRes.IsError, GetFirstText(synthRes));
        using var synthDoc = JsonDocument.Parse(GetFirstText(synthRes));
        Assert.AreEqual(1, synthDoc.RootElement.GetProperty("clustersCreated").GetInt32());
        Assert.AreEqual(4, synthDoc.RootElement.GetProperty("totalVotesCounted").GetInt32());

        var restSynthResp = await _client.PostAsJsonAsync(
            $"/api/boards/{thinkBoardId}/think-mode/synthesize",
            new SynthesizeThinkModeRequest(ApplyClusterColors: false)
        );
        Assert.AreEqual(HttpStatusCode.OK, restSynthResp.StatusCode);
    }

    private static string GetFirstText(CallToolResult result) =>
        result.Content.OfType<TextContentBlock>().First().Text;
}
