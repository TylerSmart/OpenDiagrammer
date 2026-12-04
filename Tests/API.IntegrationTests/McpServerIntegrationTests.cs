using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using App.Core.Authentication;
using App.Core.Boards;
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
            new StringContent("{}", System.Text.Encoding.UTF8, "application/json")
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
            Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json"),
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
            Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json"),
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

        var testClient = _factory.CreateClient();
        var transport = new HttpClientTransport(
            new HttpClientTransportOptions
            {
                Endpoint = new Uri(testClient.BaseAddress!, "/api/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp,
                AdditionalHeaders = new Dictionary<string, string>
                {
                    ["Authorization"] = $"Bearer {pat.PlaintextToken}",
                },
            },
            httpClient: testClient,
            ownsHttpClient: false
        );

        await using var mcpClient = await McpClient.CreateAsync(transport);

        var tools = await mcpClient.ListToolsAsync();
        Assert.IsNotNull(tools);
        var toolNames = tools.Select(t => t.Name).ToHashSet();
        Assert.IsTrue(toolNames.Contains("list_boards"));
        Assert.IsTrue(toolNames.Contains("get_board"));
        Assert.IsTrue(toolNames.Contains("create_board"));
        Assert.IsTrue(toolNames.Contains("list_board_revisions"));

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

    private async Task<AuthResponse> RegisterAndAuthorizeAsync(
        string email,
        string username,
        string password
    )
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new RegisterRequest(email, username, password)
        );
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        Assert.IsNotNull(auth);
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            auth.Token
        );
        return auth;
    }

    private async Task<CreatedPersonalAccessTokenDto> CreatePatAsync(string name)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/account/tokens",
            new CreatePersonalAccessTokenRequest(name)
        );
        Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<CreatedPersonalAccessTokenDto>();
        Assert.IsNotNull(created);
        return created;
    }
}
