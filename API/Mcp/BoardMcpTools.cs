using System.ComponentModel;
using System.Security.Claims;
using App.Core.Boards;
using App.Core.Exceptions;
using App.Core.Interfaces;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace App.API.Mcp;

[McpServerToolType]
public sealed class BoardMcpTools(
    IBoardService boardService,
    IBoardDiagramService boardDiagramService,
    IBoardMemberService boardMemberService,
    IBoardShareLinkService boardShareLinkService,
    IBoardRealtimeNotifier realtimeNotifier,
    IUserContext userContext
)
{
    private Guid CurrentUserId => Guid.Parse(userContext.UserId);

    [McpServerTool(
        Name = "get_diagram_catalog",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "List all supported OpenDiagrammer shape types, aliases, theme-adaptive color presets, frame presets, anchor positions, connector routings, patterns, markers, and layout modes."
    )]
    public Task<CallToolResult> GetDiagramCatalogAsync(ClaimsPrincipal? user = null)
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            () => Task.FromResult<object?>(DiagramCatalog.GetCatalog())
        );
    }

    [McpServerTool(
        Name = "list_boards",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "List diagram boards accessible to the authenticated user, with optional case-insensitive search filtering on board name or description."
    )]
    public Task<CallToolResult> ListBoardsAsync(
        [Description(
            "Optional case-insensitive filter matched against board name and description."
        )]
            string? search = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                var boards = await boardService.GetBoardsAsync(
                    CurrentUserId,
                    cancellationToken: cancellationToken
                );
                if (string.IsNullOrWhiteSpace(search))
                {
                    return boards;
                }

                var term = search.Trim();
                return boards
                    .Where(b =>
                        b.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                        || (
                            b.Description is not null
                            && b.Description.Contains(term, StringComparison.OrdinalIgnoreCase)
                        )
                    )
                    .ToList();
            }
        );
    }

    [McpServerTool(
        Name = "get_board",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Get detailed metadata, Think Mode configuration, members, and live CRDT-decoded diagram shapes, frames, connectors, explicit shapeBounds, effective connectionRoutes (including computed polylines, labelBounds, and anchor points), and layout diagnostics for a board."
    )]
    public Task<CallToolResult> GetBoardAsync(
        [Description("Board unique ID (Guid).")] Guid boardId,
        [Description(
            "Whether to include decoded shapes, frames, and connections (defaults to true)."
        )]
            bool includeDiagram = true,
        [Description("Optional frame ID to inspect only elements inside that frame.")]
            string? frameId = null,
        [Description(
            "Optional case-insensitive text search across shape labels, IDs, types, and connector labels."
        )]
            string? searchText = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await boardDiagramService.GetMcpBoardDetailAsync(
                    CurrentUserId,
                    boardId,
                    includeDiagram,
                    frameId,
                    searchText,
                    cancellationToken
                ) ?? throw new NotFoundException($"Board '{boardId}' was not found.")
        );
    }

    [McpServerTool(
        Name = "create_board",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description("Create a new empty diagram board owned by the authenticated user.")]
    public Task<CallToolResult> CreateBoardAsync(
        [Description("Board name (max 200 chars).")] string name,
        [Description("Optional board description (max 2000 chars).")] string? description = null,
        [Description("Optional canvas background type: GridLines, GridDots, or None.")]
            BoardBackgroundType? backgroundType = null,
        [Description("Optional custom background color.")] string? backgroundColor = null,
        [Description("Optional background opacity between 0.0 and 1.0.")]
            double? backgroundOpacity = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                if (string.IsNullOrWhiteSpace(name))
                {
                    throw new DomainValidationException(
                        "Board name cannot be empty.",
                        "Invalid board name"
                    );
                }

                var created = await boardService.CreateBoardAsync(
                    CurrentUserId,
                    new CreateBoardRequest(
                        Name: name.Trim(),
                        Description: description,
                        BackgroundType: backgroundType,
                        BackgroundColor: backgroundColor,
                        BackgroundOpacity: backgroundOpacity
                    ),
                    cancellationToken
                );

                return new McpBoardCreatedDto(
                    Id: created.Id,
                    Name: created.Name,
                    Description: created.Description,
                    OwnerId: created.OwnerId,
                    OwnerUsername: created.OwnerUsername,
                    UserRole: created.UserRole,
                    BackgroundType: created.BackgroundType,
                    BackgroundColor: created.BackgroundColor,
                    BackgroundOpacity: created.BackgroundOpacity,
                    Mode: created.Mode,
                    BoardPath: $"/board/{created.Id}",
                    CreatedAt: created.CreatedAt,
                    ModifiedAt: created.ModifiedAt
                );
            }
        );
    }

    [McpServerTool(
        Name = "update_board_settings",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("Update board metadata (name, description, and canvas background settings).")]
    public Task<CallToolResult> UpdateBoardSettingsAsync(
        [Description("Board unique ID (Guid).")] Guid boardId,
        [Description("Optional new board name (1-200 chars).")] string? name = null,
        [Description("Optional new board description (max 2000 chars).")]
            string? description = null,
        [Description("Optional background type: GridLines, GridDots, or None.")]
            BoardBackgroundType? backgroundType = null,
        [Description("Optional background color string.")] string? backgroundColor = null,
        [Description("Optional background opacity (0.0 to 1.0).")] double? backgroundOpacity = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                var existing =
                    await boardService.GetBoardByIdAsync(CurrentUserId, boardId, cancellationToken)
                    ?? throw new NotFoundException($"Board '{boardId}' was not found.");

                var nextName = name is not null ? name.Trim() : existing.Name;
                if (string.IsNullOrWhiteSpace(nextName) || nextName.Length > 200)
                {
                    throw new DomainValidationException(
                        "Board name must be between 1 and 200 characters.",
                        "Invalid board name"
                    );
                }

                await boardService.UpdateBoardAsync(
                    CurrentUserId,
                    boardId,
                    new UpdateBoardRequest(
                        Name: nextName,
                        Description: description ?? existing.Description,
                        BackgroundType: backgroundType ?? existing.BackgroundType,
                        BackgroundColor: backgroundColor ?? existing.BackgroundColor,
                        BackgroundOpacity: backgroundOpacity ?? existing.BackgroundOpacity,
                        Mode: existing.Mode,
                        ThinkModeConfigJson: existing.ThinkModeConfigJson,
                        CanvasDataJson: null
                    ),
                    cancellationToken
                );

                return await boardDiagramService.GetMcpBoardDetailAsync(
                    CurrentUserId,
                    boardId,
                    includeDiagram: false,
                    cancellationToken: cancellationToken
                );
            }
        );
    }

    [McpServerTool(
        Name = "delete_board",
        ReadOnly = false,
        Destructive = true,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description("Permanently delete a board (requires board Owner or instance Admin).")]
    public Task<CallToolResult> DeleteBoardAsync(
        [Description("Board unique ID (Guid).")] Guid boardId,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                var deleted = await boardService.DeleteBoardAsync(
                    CurrentUserId,
                    boardId,
                    cancellationToken
                );
                if (!deleted)
                {
                    throw new NotFoundException($"Board '{boardId}' was not found.");
                }

                return new { boardId, deleted = true };
            }
        );
    }

    [McpServerTool(
        Name = "create_diagram",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Create a complete, automatically laid-out diagram on a new board or an existing board in a single call with frames, shapes (flowchart, UML, sticky notes, basic), connectors (with automatic shared-trunk separation), shapeBounds, connectionRoutes, diagnostics, and live SignalR CRDT broadcast."
    )]
    public Task<CallToolResult> CreateDiagramAsync(
        [Description("New board name (required if boardId is omitted).")] string? name = null,
        [Description("Optional new board description.")] string? description = null,
        [Description("Optional existing board ID to populate instead of creating a new board.")]
            Guid? boardId = null,
        [Description(
            "When targeting an existing boardId, whether to replace its existing shapes and connections (defaults to true)."
        )]
            bool clearExisting = true,
        [Description(
            "Optional canvas background type for new boards: GridLines, GridDots, or None."
        )]
            BoardBackgroundType? backgroundType = null,
        [Description("Optional custom background color for new boards.")]
            string? backgroundColor = null,
        [Description("Optional background opacity (0.0 to 1.0) for new boards.")]
            double? backgroundOpacity = null,
        [Description("Optional frames/pages to group shapes into sections.")]
            IReadOnlyList<DiagramFrameInput>? frames = null,
        [Description(
            "Shapes to create (give each a symbolic id like 'api', 'db' so connections can reference them)."
        )]
            IReadOnlyList<DiagramShapeInput>? shapes = null,
        [Description("Connections linking sourceShapeId to targetShapeId (or targetPoint).")]
            IReadOnlyList<DiagramConnectionInput>? connections = null,
        [Description("Automatic layout mode: TopToBottom (default), LeftToRight, Grid, or Manual.")]
            DiagramLayoutMode layout = DiagramLayoutMode.TopToBottom,
        [Description("Horizontal spacing between laid-out shapes in pixels (default 80).")]
            double horizontalSpacing = 80,
        [Description("Vertical spacing between laid-out shapes in pixels (default 80).")]
            double verticalSpacing = 80,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await boardDiagramService.CreateDiagramAsync(
                    CurrentUserId,
                    new CreateDiagramRequest(
                        Name: name,
                        Description: description,
                        BoardId: boardId,
                        ClearExisting: clearExisting,
                        BackgroundType: backgroundType,
                        BackgroundColor: backgroundColor,
                        BackgroundOpacity: backgroundOpacity,
                        Frames: frames,
                        Shapes: shapes,
                        Connections: connections,
                        Layout: layout,
                        HorizontalSpacing: horizontalSpacing,
                        VerticalSpacing: verticalSpacing
                    ),
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "apply_diagram_changes",
        ReadOnly = false,
        Destructive = true,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Apply a transactional batch of diagram edits (upserting frames, shapes, and connections; deleting elements; optionally clearing existing content, running auto-layout, or saving a named revision), returning updated shapeBounds, connectionRoutes, and diagnostics while broadcasting changes live."
    )]
    public Task<CallToolResult> ApplyDiagramChangesAsync(
        [Description("Board unique ID (Guid).")] Guid boardId,
        [Description(
            "If true, clears all existing shapes and connections before applying upserts."
        )]
            bool clearExisting = false,
        [Description("Frames to create or update.")]
            IReadOnlyList<DiagramFrameInput>? upsertFrames = null,
        [Description("Shapes to create or partially update (match existing id to patch fields).")]
            IReadOnlyList<DiagramShapeInput>? upsertShapes = null,
        [Description("Connections to create or update.")]
            IReadOnlyList<DiagramConnectionInput>? upsertConnections = null,
        [Description("Shape/frame IDs to delete (also removes attached connections).")]
            IReadOnlyList<string>? deleteShapeIds = null,
        [Description("Connection IDs to delete.")]
            IReadOnlyList<string>? deleteConnectionIds = null,
        [Description(
            "Optional auto-layout to apply after changes: TopToBottom, LeftToRight, Grid, or Manual."
        )]
            DiagramLayoutMode? layout = null,
        [Description("Optional frame ID to restrict auto-layout to.")] string? layoutFrameId = null,
        [Description("Horizontal spacing in pixels when running layout (default 80).")]
            double horizontalSpacing = 80,
        [Description("Vertical spacing in pixels when running layout (default 80).")]
            double verticalSpacing = 80,
        [Description("Optional revision title to snapshot the resulting board state.")]
            string? saveRevisionTitle = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await boardDiagramService.ApplyDiagramChangesAsync(
                    CurrentUserId,
                    boardId,
                    new ApplyDiagramChangesRequest(
                        ClearExisting: clearExisting,
                        UpsertFrames: upsertFrames,
                        UpsertShapes: upsertShapes,
                        UpsertConnections: upsertConnections,
                        DeleteShapeIds: deleteShapeIds,
                        DeleteConnectionIds: deleteConnectionIds,
                        Layout: layout,
                        LayoutFrameId: layoutFrameId,
                        HorizontalSpacing: horizontalSpacing,
                        VerticalSpacing: verticalSpacing,
                        SaveRevisionTitle: saveRevisionTitle
                    ),
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "upsert_shapes",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Add new shapes (rectangles, flowchart nodes, UML classes/interfaces, sticky notes) or partially update existing shapes on a board."
    )]
    public Task<CallToolResult> UpsertShapesAsync(
        [Description("Board unique ID (Guid).")] Guid boardId,
        [Description("List of shapes to add or update.")] IReadOnlyList<DiagramShapeInput> shapes,
        [Description("Optional layout mode to apply after upserting shapes.")]
            DiagramLayoutMode? layout = null,
        [Description("Optional frame ID to restrict layout to.")] string? layoutFrameId = null,
        [Description("Horizontal spacing in pixels (default 80).")] double horizontalSpacing = 80,
        [Description("Vertical spacing in pixels (default 80).")] double verticalSpacing = 80,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await boardDiagramService.ApplyDiagramChangesAsync(
                    CurrentUserId,
                    boardId,
                    new ApplyDiagramChangesRequest(
                        UpsertShapes: shapes,
                        Layout: layout,
                        LayoutFrameId: layoutFrameId,
                        HorizontalSpacing: horizontalSpacing,
                        VerticalSpacing: verticalSpacing
                    ),
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "connect_shapes",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Create or update connectors between shapes on a board, automatically selecting optimal anchors when omitted."
    )]
    public Task<CallToolResult> ConnectShapesAsync(
        [Description("Board unique ID (Guid).")] Guid boardId,
        [Description("List of connections to create or update.")]
            IReadOnlyList<DiagramConnectionInput> connections,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await boardDiagramService.ApplyDiagramChangesAsync(
                    CurrentUserId,
                    boardId,
                    new ApplyDiagramChangesRequest(UpsertConnections: connections),
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "create_frame",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Create or update a frame/page on a board using a preset or custom dimensions, optionally wrapping existing shapes."
    )]
    public Task<CallToolResult> CreateFrameAsync(
        [Description("Board unique ID (Guid).")] Guid boardId,
        [Description("Optional frame title.")] string? title = null,
        [Description("Optional stable/existing frame ID.")] string? id = null,
        [Description(
            "Optional preset: custom, presentation-16-9, presentation-4-3, desktop, tablet, mobile, a4."
        )]
            string? preset = null,
        [Description("Optional X coordinate.")] double? x = null,
        [Description("Optional Y coordinate.")] double? y = null,
        [Description("Optional width.")] double? width = null,
        [Description("Optional height.")] double? height = null,
        [Description("Optional shape IDs that this frame should wrap/contain.")]
            IReadOnlyList<string>? containShapeIds = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await boardDiagramService.ApplyDiagramChangesAsync(
                    CurrentUserId,
                    boardId,
                    new ApplyDiagramChangesRequest(
                        UpsertFrames:
                        [
                            new DiagramFrameInput(
                                Id: id,
                                Title: title,
                                Preset: preset,
                                X: x,
                                Y: y,
                                Width: width,
                                Height: height,
                                ContainShapeIds: containShapeIds
                            ),
                        ]
                    ),
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "delete_diagram_elements",
        ReadOnly = false,
        Destructive = true,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Delete shapes/frames (and automatically remove attached connections) or delete specific connections from a board."
    )]
    public Task<CallToolResult> DeleteDiagramElementsAsync(
        [Description("Board unique ID (Guid).")] Guid boardId,
        [Description("Optional list of shape or frame IDs to delete.")]
            IReadOnlyList<string>? shapeIds = null,
        [Description("Optional list of connection IDs to delete.")]
            IReadOnlyList<string>? connectionIds = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await boardDiagramService.ApplyDiagramChangesAsync(
                    CurrentUserId,
                    boardId,
                    new ApplyDiagramChangesRequest(
                        DeleteShapeIds: shapeIds,
                        DeleteConnectionIds: connectionIds
                    ),
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "auto_layout_diagram",
        ReadOnly = false,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Automatically arrange shapes and frames cleanly using TopToBottom, LeftToRight, or Grid layout, recompute connector anchors, separate shared orthogonal connector trunks, and return updated shapeBounds, connectionRoutes, and diagnostics."
    )]
    public Task<CallToolResult> AutoLayoutDiagramAsync(
        [Description("Board unique ID (Guid).")] Guid boardId,
        [Description("Layout direction: TopToBottom, LeftToRight, or Grid.")]
            DiagramLayoutMode layout = DiagramLayoutMode.TopToBottom,
        [Description("Optional frame ID to lay out only shapes inside that frame.")]
            string? frameId = null,
        [Description("Horizontal spacing between nodes in pixels (default 80).")]
            double horizontalSpacing = 80,
        [Description("Vertical spacing between nodes in pixels (default 80).")]
            double verticalSpacing = 80,
        [Description("Whether to update connector anchors to match the new layout (default true).")]
            bool recomputeAnchors = true,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await boardDiagramService.AutoLayoutDiagramAsync(
                    CurrentUserId,
                    boardId,
                    new AutoLayoutDiagramRequest(
                        Layout: layout,
                        FrameId: frameId,
                        HorizontalSpacing: horizontalSpacing,
                        VerticalSpacing: verticalSpacing,
                        RecomputeAnchors: recomputeAnchors
                    ),
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "configure_think_mode",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Start, update, or end Think Mode brainstorming on a board (timer, viewer sticky-note participation, blind ideation, and breakout groups) with live SignalR sync."
    )]
    public Task<CallToolResult> ConfigureThinkModeAsync(
        [Description("Board unique ID (Guid).")] Guid boardId,
        [Description("Action: start, update, or end.")] string action,
        [Description("Optional timer duration in seconds (0 disables timer, max 14400).")]
            int? timerSeconds = null,
        [Description("Whether Viewers can add sticky notes during Think Mode.")]
            bool? viewerParticipation = null,
        [Description("Whether to hide other participants' sticky notes during blind ideation.")]
            bool? hideOthersWriting = null,
        [Description("Optional breakout participant groups.")]
            IReadOnlyList<ThinkModeGroupDto>? groups = null,
        [Description("Optional Think Mode 2.0 phase: ideate, cluster, vote, or discuss.")]
            string? phase = null,
        [Description("Optional dot votes allowed per participant during Vote phase (1-20).")]
            int? votesPerUser = null,
        [Description("Whether sticky notes hide author badges (true anonymous mode).")]
            bool? anonymousStickies = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await boardDiagramService.ConfigureThinkModeAsync(
                    CurrentUserId,
                    boardId,
                    new ConfigureThinkModeRequest(
                        Action: action,
                        TimerSeconds: timerSeconds,
                        ViewerParticipation: viewerParticipation,
                        HideOthersWriting: hideOthersWriting,
                        Groups: groups,
                        Phase: phase,
                        VotesPerUser: votesPerUser,
                        AnonymousStickies: anonymousStickies
                    ),
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "synthesize_think_mode",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Cluster Think Mode sticky notes into themed frames sorted by dot-vote count (auto-clusters by shared keywords if clusters are omitted, or accepts explicit AI-curated clusters)."
    )]
    public Task<CallToolResult> SynthesizeThinkModeAsync(
        [Description("Board unique ID (Guid).")] Guid boardId,
        [Description("Optional explicit cluster groupings with titles and sticky note IDs.")]
            IReadOnlyList<ThinkModeClusterInput>? clusters = null,
        [Description("Optional flag to tint sticky notes with their cluster frame color.")]
            bool applyClusterColors = false,
        [Description("Optional revision title to save after clustering.")]
            string? saveRevisionTitle = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await boardDiagramService.SynthesizeThinkModeAsync(
                    CurrentUserId,
                    boardId,
                    new SynthesizeThinkModeRequest(
                        Clusters: clusters,
                        ApplyClusterColors: applyClusterColors,
                        SaveRevisionTitle: saveRevisionTitle
                    ),
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "list_board_revisions",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("List saved revision history snapshots for a board.")]
    public Task<CallToolResult> ListBoardRevisionsAsync(
        [Description("Board unique ID (Guid).")] Guid boardId,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await boardService.GetBoardRevisionsAsync(CurrentUserId, boardId, cancellationToken)
        );
    }

    [McpServerTool(
        Name = "create_board_revision",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description("Save a named point-in-time revision snapshot of a board's current state.")]
    public Task<CallToolResult> CreateBoardRevisionAsync(
        [Description("Board unique ID (Guid).")] Guid boardId,
        [Description("Revision title (1-200 chars).")] string title,
        [Description("Optional revision description (max 2000 chars).")] string? description = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                if (string.IsNullOrWhiteSpace(title))
                {
                    throw new DomainValidationException(
                        "Revision title cannot be empty.",
                        "Invalid revision title"
                    );
                }

                var rev = await boardService.CreateBoardRevisionAsync(
                    CurrentUserId,
                    boardId,
                    new CreateBoardRevisionRequest(title.Trim(), description),
                    cancellationToken
                );

                return new BoardRevisionSummaryDto(
                    rev.Id,
                    rev.BoardId,
                    rev.Title,
                    rev.Description,
                    rev.CreatedById,
                    rev.CreatedByUsername,
                    rev.CreatedAt
                );
            }
        );
    }

    [McpServerTool(
        Name = "restore_board_revision",
        ReadOnly = false,
        Destructive = true,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Restore a saved revision snapshot onto a board (automatically creates a pre-restore backup revision and broadcasts CRDT updates live)."
    )]
    public Task<CallToolResult> RestoreBoardRevisionAsync(
        [Description("Board unique ID (Guid).")] Guid boardId,
        [Description("Revision ID (Guid) to restore.")] Guid revisionId,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await boardDiagramService.RestoreRevisionWithRealtimeSyncAsync(
                    CurrentUserId,
                    boardId,
                    revisionId,
                    cancellationToken
                ) ?? throw new NotFoundException($"Board '{boardId}' was not found.")
        );
    }

    [McpServerTool(
        Name = "export_board_svg",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description("Export an entire board or a specific frame as a standalone SVG graphic.")]
    public Task<CallToolResult> ExportBoardSvgAsync(
        [Description("Board unique ID (Guid).")] Guid boardId,
        [Description("Optional frame ID to export only that frame.")] string? frameId = null,
        [Description("Color theme for CSS variable resolution: light (default) or dark.")]
            string theme = "light",
        [Description("Whether to omit the background fill rectangle (default false).")]
            bool transparentBackground = false,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                var normalizedTheme = theme?.Trim().ToLowerInvariant() ?? "light";
                if (normalizedTheme is not ("light" or "dark"))
                {
                    throw new DomainValidationException(
                        $"Unknown SVG export theme '{theme}'. Valid options: light, dark.",
                        "Invalid theme"
                    );
                }

                return await boardDiagramService.ExportBoardSvgAsync(
                    CurrentUserId,
                    boardId,
                    frameId,
                    normalizedTheme == "dark",
                    transparentBackground,
                    cancellationToken
                );
            }
        );
    }

    [McpServerTool(
        Name = "render_board_image",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Render the board (or a specific frame) as a PNG image for visual inspection along with layout geometry metadata and diagnostics (shape overlaps, shared connector trunks, and connector-shape crossings). Set includeAnnotations=true to overlay shape IDs, connector IDs, and 200px world coordinate grid lines."
    )]
    public Task<CallToolResult> RenderBoardImageAsync(
        [Description("Board unique ID (Guid).")] Guid boardId,
        [Description("Optional frame ID to render only that frame.")] string? frameId = null,
        [Description("Color theme: light (default) or dark.")] string theme = "light",
        [Description("Raster scale factor between 0.25 and 3.0 (default 1.5).")] double scale = 1.5,
        [Description("Maximum output pixel width or height between 256 and 2400 (default 1600).")]
            int maxDimension = 1600,
        [Description(
            "Overlay shape ID pills, connector ID badges, and 200px coordinate grid lines for visual debugging (default false)."
        )]
            bool includeAnnotations = false,
        [Description("Omit opaque background fill (default false).")]
            bool transparentBackground = false,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteCallToolResultAsync(
            user,
            async () =>
            {
                var normalizedTheme = theme?.Trim().ToLowerInvariant() ?? "light";
                if (normalizedTheme is not ("light" or "dark"))
                {
                    throw new DomainValidationException(
                        $"Unknown image render theme '{theme}'. Valid options: light, dark.",
                        "Invalid theme"
                    );
                }

                var rendered = await boardDiagramService.RenderBoardImageAsync(
                    CurrentUserId,
                    boardId,
                    frameId,
                    normalizedTheme == "dark",
                    transparentBackground,
                    scale,
                    maxDimension,
                    includeAnnotations,
                    cancellationToken
                );

                var metadata = new
                {
                    boardId = rendered.BoardId,
                    boardName = rendered.BoardName,
                    frameId = rendered.FrameId,
                    theme = rendered.Theme,
                    logicalWidth = rendered.LogicalWidth,
                    logicalHeight = rendered.LogicalHeight,
                    pixelWidth = rendered.PixelWidth,
                    pixelHeight = rendered.PixelHeight,
                    scale = rendered.Scale,
                    mimeType = rendered.MimeType,
                    includeAnnotations = rendered.IncludeAnnotations,
                    bounds = rendered.Geometry.Bounds,
                    diagnostics = rendered.Geometry.Diagnostics,
                };

                return new CallToolResult
                {
                    IsError = false,
                    Content =
                    [
                        ImageContentBlock.FromBytes(rendered.ImageBytes, rendered.MimeType),
                        new TextContentBlock { Text = McpToolResultHelper.SerializeJson(metadata) },
                    ],
                };
            }
        );
    }

    [McpServerTool(
        Name = "manage_board_members",
        ReadOnly = false,
        Destructive = true,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "List, add, update roles, or remove board members with live SignalR role/eviction enforcement."
    )]
    public Task<CallToolResult> ManageBoardMembersAsync(
        [Description("Board unique ID (Guid).")] Guid boardId,
        [Description("Action: list, add, update_role, or remove.")] string action,
        [Description("Target user's email or username (required for 'add').")]
            string? emailOrUsername = null,
        [Description("Target member's user ID (Guid; required for 'update_role' and 'remove').")]
            Guid? targetUserId = null,
        [Description("Role to assign (Admin, Editor, or Viewer; used by 'add' and 'update_role').")]
            BoardRole? role = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                var normalized = action?.Trim().ToLowerInvariant();
                switch (normalized)
                {
                    case "list":
                        return await boardMemberService.GetMembersAsync(
                                CurrentUserId,
                                boardId,
                                cancellationToken
                            ) ?? throw new NotFoundException($"Board '{boardId}' was not found.");

                    case "add":
                        if (string.IsNullOrWhiteSpace(emailOrUsername))
                        {
                            throw new DomainValidationException(
                                "emailOrUsername is required when adding a board member.",
                                "Missing emailOrUsername"
                            );
                        }

                        var addRole = role ?? BoardRole.Editor;
                        if (addRole == BoardRole.Owner)
                        {
                            throw new DomainValidationException(
                                "Cannot assign Owner role via add member.",
                                "Invalid role"
                            );
                        }

                        return await boardMemberService.AddMemberAsync(
                                CurrentUserId,
                                boardId,
                                new AddBoardMemberRequest(emailOrUsername.Trim(), addRole),
                                cancellationToken
                            ) ?? throw new NotFoundException($"Board '{boardId}' was not found.");

                    case "update_role":
                        if (!targetUserId.HasValue || !role.HasValue)
                        {
                            throw new DomainValidationException(
                                "targetUserId and role are required for update_role.",
                                "Missing parameters"
                            );
                        }

                        var updated =
                            await boardMemberService.UpdateMemberRoleAsync(
                                CurrentUserId,
                                boardId,
                                targetUserId.Value,
                                new UpdateBoardMemberRoleRequest(role.Value),
                                cancellationToken
                            ) ?? throw new NotFoundException($"Board '{boardId}' was not found.");

                        await realtimeNotifier.NotifyMemberRoleUpdatedAsync(
                            boardId,
                            targetUserId.Value,
                            updated.Role,
                            cancellationToken
                        );
                        return updated;

                    case "remove":
                        if (!targetUserId.HasValue)
                        {
                            throw new DomainValidationException(
                                "targetUserId is required for remove.",
                                "Missing targetUserId"
                            );
                        }

                        var removed = await boardMemberService.RemoveMemberAsync(
                            CurrentUserId,
                            boardId,
                            targetUserId.Value,
                            cancellationToken
                        );
                        if (!removed)
                        {
                            throw new NotFoundException(
                                $"Member '{targetUserId.Value}' was not found on board '{boardId}'."
                            );
                        }

                        await realtimeNotifier.NotifyMemberEvictedAsync(
                            boardId,
                            targetUserId.Value,
                            cancellationToken
                        );
                        return new
                        {
                            boardId,
                            userId = targetUserId.Value,
                            removed = true,
                        };

                    default:
                        throw new DomainValidationException(
                            $"Unknown member action '{action}'. Valid actions: list, add, update_role, remove.",
                            "Invalid member action"
                        );
                }
            }
        );
    }

    [McpServerTool(
        Name = "export_mermaid",
        ReadOnly = true,
        Destructive = false,
        Idempotent = true,
        OpenWorld = false
    )]
    [Description(
        "Export an OpenDiagrammer board as Mermaid syntax (auto, flowchart, flowchart-lr, flowchart-td, classDiagram, or erDiagram)."
    )]
    public Task<CallToolResult> ExportMermaidAsync(
        [Description("Board unique ID (Guid).")] Guid boardId,
        [Description(
            "Mermaid output type: auto (default), flowchart, flowchart-lr, flowchart-td, classDiagram, or erDiagram."
        )]
            string? diagramType = "auto",
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await boardDiagramService.ExportMermaidAsync(
                    CurrentUserId,
                    boardId,
                    diagramType,
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "import_mermaid",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Parse Mermaid syntax (flowchart/graph, classDiagram, or erDiagram) and create a new board or append/replace on an existing board."
    )]
    public Task<CallToolResult> ImportMermaidAsync(
        [Description("Mermaid diagram source code (markdown fences allowed).")] string mermaidCode,
        [Description("New board name when boardId is omitted.")] string? name = null,
        [Description("Optional new board description.")] string? description = null,
        [Description("Existing board ID to import into; omit to create a new board.")]
            Guid? boardId = null,
        [Description("Replace existing shapes on boardId instead of appending (default false).")]
            bool replaceExisting = false,
        [Description("Optional layout override: TopToBottom, LeftToRight, or Grid.")]
            DiagramLayoutMode? layout = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await boardDiagramService.ImportMermaidAsync(
                    CurrentUserId,
                    new ImportMermaidRequest(
                        MermaidCode: mermaidCode,
                        Name: name,
                        Description: description,
                        BoardId: boardId,
                        ReplaceExisting: replaceExisting,
                        Layout: layout
                    ),
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "import_sql_erd",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Parse SQL DDL (CREATE TABLE and ALTER TABLE FOREIGN KEY) and generate ER tables with crow's-foot relationship connectors."
    )]
    public Task<CallToolResult> ImportSqlErdAsync(
        [Description("SQL DDL script containing CREATE TABLE statements.")] string sqlDdl,
        [Description("New board name when boardId is omitted.")] string? name = null,
        [Description("Optional new board description.")] string? description = null,
        [Description("Existing board ID to import into; omit to create a new board.")]
            Guid? boardId = null,
        [Description("Replace existing shapes on boardId instead of appending (default false).")]
            bool replaceExisting = false,
        [Description("Optional layout override: TopToBottom, LeftToRight, or Grid.")]
            DiagramLayoutMode? layout = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await boardDiagramService.ImportSqlErdAsync(
                    CurrentUserId,
                    new ImportSqlErdRequest(
                        SqlDdl: sqlDdl,
                        Name: name,
                        Description: description,
                        BoardId: boardId,
                        ReplaceExisting: replaceExisting,
                        Layout: layout
                    ),
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "import_architecture_spec",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Parse a docker-compose YAML or OpenAPI 3.x / Swagger 2.0 JSON/YAML specification into a tiered architecture diagram."
    )]
    public Task<CallToolResult> ImportArchitectureSpecAsync(
        [Description("docker-compose YAML or OpenAPI JSON/YAML spec text.")] string specContent,
        [Description("Spec format: auto (default), docker-compose, or openapi.")]
            string format = "auto",
        [Description("New board name when boardId is omitted.")] string? name = null,
        [Description("Optional new board description.")] string? description = null,
        [Description("Existing board ID to import into; omit to create a new board.")]
            Guid? boardId = null,
        [Description("Replace existing shapes on boardId instead of appending (default false).")]
            bool replaceExisting = false,
        [Description("Optional layout override: TopToBottom, LeftToRight, or Grid.")]
            DiagramLayoutMode? layout = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
                await boardDiagramService.ImportArchitectureSpecAsync(
                    CurrentUserId,
                    new ImportArchitectureSpecRequest(
                        SpecContent: specContent,
                        Format: format,
                        Name: name,
                        Description: description,
                        BoardId: boardId,
                        ReplaceExisting: replaceExisting,
                        Layout: layout
                    ),
                    cancellationToken
                )
        );
    }

    [McpServerTool(
        Name = "manage_share_links",
        ReadOnly = false,
        Destructive = true,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "List, create, or revoke public read-only share links for a board, including iframe embed paths and live Markdown SVG/PNG URLs."
    )]
    public Task<CallToolResult> ManageShareLinksAsync(
        [Description("Board unique ID (Guid).")] Guid boardId,
        [Description("Action: list, create, or revoke.")] string action,
        [Description("Optional human-readable label when creating a share link.")]
            string? label = null,
        [Description("Optional frame ID to restrict the public share link to a single frame.")]
            string? frameId = null,
        [Description("Whether iframe embedding (/embed/{token}) is allowed (default true).")]
            bool allowEmbed = true,
        [Description("Optional expiration in days (1-3650) when creating a share link.")]
            int? expiresInDays = null,
        [Description("Share link ID (Guid; required for 'revoke').")] Guid? shareLinkId = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                var normalized = action?.Trim().ToLowerInvariant();
                switch (normalized)
                {
                    case "list":
                    {
                        var links = await boardShareLinkService.GetShareLinksAsync(
                            CurrentUserId,
                            boardId,
                            cancellationToken
                        );
                        return links.Select(EnrichShareLink).ToList();
                    }

                    case "create":
                    {
                        var created = await boardShareLinkService.CreateShareLinkAsync(
                            CurrentUserId,
                            boardId,
                            new CreateBoardShareLinkRequest(
                                Label: label,
                                FrameId: frameId,
                                AllowEmbed: allowEmbed,
                                ExpiresInDays: expiresInDays
                            ),
                            cancellationToken
                        );
                        return EnrichShareLink(created);
                    }

                    case "revoke":
                    {
                        if (!shareLinkId.HasValue)
                        {
                            throw new DomainValidationException(
                                "shareLinkId is required for revoke.",
                                "Missing shareLinkId"
                            );
                        }

                        var revoked = await boardShareLinkService.RevokeShareLinkAsync(
                            CurrentUserId,
                            boardId,
                            shareLinkId.Value,
                            cancellationToken
                        );
                        if (!revoked)
                        {
                            throw new NotFoundException(
                                $"Share link '{shareLinkId.Value}' was not found on board '{boardId}'."
                            );
                        }

                        return new
                        {
                            boardId,
                            shareLinkId = shareLinkId.Value,
                            revoked = true,
                        };
                    }

                    default:
                        throw new DomainValidationException(
                            $"Unknown share link action '{action}'. Valid actions: list, create, revoke.",
                            "Invalid share link action"
                        );
                }
            }
        );
    }

    [McpServerTool(
        Name = "duplicate_board",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false
    )]
    [Description(
        "Duplicate an existing board (including its diagram shapes, connections, frames, and background settings) into a new board owned by the caller."
    )]
    public Task<CallToolResult> DuplicateBoardAsync(
        [Description("Source board unique ID (Guid).")] Guid boardId,
        [Description("Optional name for the duplicated board (defaults to '<Name> (Copy)').")]
            string? name = null,
        ClaimsPrincipal? user = null,
        CancellationToken cancellationToken = default
    )
    {
        return McpToolResultHelper.ExecuteAsync(
            user,
            async () =>
            {
                var copy = await boardService.DuplicateBoardAsync(
                    CurrentUserId,
                    boardId,
                    new DuplicateBoardRequest(name),
                    cancellationToken
                );
                if (copy is null)
                {
                    throw new NotFoundException($"Board '{boardId}' was not found.");
                }

                return new
                {
                    id = copy.Id,
                    name = copy.Name,
                    description = copy.Description,
                    boardPath = $"/board/{copy.Id}",
                    sourceBoardId = boardId,
                };
            }
        );
    }

    private static object EnrichShareLink(BoardShareLinkDto link)
    {
        var alt = string.IsNullOrWhiteSpace(link.Label) ? "diagram" : link.Label.Trim();
        return new
        {
            link.Id,
            link.BoardId,
            link.Token,
            link.Label,
            link.FrameId,
            link.AllowEmbed,
            link.ExpiresAt,
            link.RevokedAt,
            link.CreatedById,
            link.CreatedByUsername,
            link.CreatedAt,
            link.IsActive,
            sharePath = $"/share/{link.Token}",
            embedPath = $"/embed/{link.Token}",
            svgPath = $"/api/public/share/{link.Token}/svg",
            pngPath = $"/api/public/share/{link.Token}/png",
            markdownSnippet = $"![{alt}](/api/public/share/{link.Token}/svg)",
        };
    }
}
