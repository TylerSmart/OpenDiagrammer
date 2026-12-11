using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using App.API.Hubs;
using App.Core.Boards;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace App.API.Mcp;

public static class McpServiceCollectionExtensions
{
    private const string ServerInstructionsText = """
        OpenDiagrammer is a real-time collaborative diagramming canvas synced via Yjs CRDTs and SignalR.

        Recommended workflow:
        1. Call `get_diagram_catalog` (or read `opendiagrammer://catalog/shapes-and-styles`) when you need exact shape types, theme-adaptive color preset names (`default`, `inverse`, `blue`, `teal`, `green`, `lime`, `yellow`, `amber`, `orange`, `red`, `pink`, `purple`), or frame presets.
        2. Use `create_diagram` to build a complete new diagram (or populate an existing board) in a single call. Assign short symbolic `id`s (e.g. `"api"`, `"db"`, `"auth"`) to shapes and frames so `connections` (`sourceShapeId`, `targetShapeId`) and `frameId` can reference them cleanly, and pick `layout` (`TopToBottom`, `LeftToRight`, or `Grid`) instead of hand-calculating coordinates unless exact manual placement is needed.
        3. Use `apply_diagram_changes`, `upsert_shapes`, `connect_shapes`, `create_frame`, `delete_diagram_elements`, and `auto_layout_diagram` for iterative edits on an existing board. All mutations persist both CRDT state and JSON snapshots and broadcast live to connected browsers.
        4. For `uml-class` and `uml-interface` shapes, pass structured `umlClass` / `umlInterface` inputs (or `---` compartment separators in `text`) so compartment heights auto-size without clipping.
        5. Always inspect `diagnostics` (`overlappingShapes`, `sharedConnectorTrunks`, `connectorShapeCrossings`), `shapeBounds`, and `connectionRoutes` returned by `get_board` and mutation/layout tools, and call `render_board_image` (use `includeAnnotations: true` if debugging IDs/coordinates) to visually verify diagram readability before finishing.
        6. When manually refining orthogonal connector routes via `apply_diagram_changes` / `connect_shapes`, pass axis-aligned waypoint pairs (`[{x: startX, y: laneY}, {x: endX, y: laneY}]` or `[{x: laneX, y: startY}, {x: laneX, y: endY}]`) derived from `shapeBounds` and `connectionRoutes`.
        7. Use `configure_think_mode` for facilitated brainstorming timers, `create_board_revision` / `restore_board_revision` for snapshots, `export_board_svg` for vector rendering, and `manage_board_members` for collaboration access.
        """;

    private static readonly JsonSerializerOptions McpJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        TypeInfoResolver = McpJsonUtilities.DefaultOptions.TypeInfoResolver is { } mcpResolver
            ? JsonTypeInfoResolver.Combine(mcpResolver, new DefaultJsonTypeInfoResolver())
            : new DefaultJsonTypeInfoResolver(),
        Converters = { new JsonStringEnumConverter() },
    };

    public static IServiceCollection AddAppMcpServer(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        var appName = configuration["App:Name"] ?? "OpenDiagrammer";
        services.AddSingleton<IBoardRealtimeNotifier, SignalRBoardRealtimeNotifier>();

        services
            .AddMcpServer(options =>
            {
                options.ServerInfo = new Implementation
                {
                    Name = $"{appName} MCP Server",
                    Version = "2.0.0",
                };
                options.ServerInstructions = ServerInstructionsText;
            })
            .WithHttpTransport(options =>
            {
                options.Stateless = true;
            })
            .WithTools<BoardMcpTools>(McpJsonOptions)
            .WithPrompts<DiagramMcpPrompts>(McpJsonOptions)
            .WithResources<DiagramMcpResources>();

        return services;
    }
}
