using System.ComponentModel;

namespace App.Core.Boards;

public enum DiagramLayoutMode
{
    Manual = 0,
    TopToBottom = 1,
    LeftToRight = 2,
    Grid = 3,
}

public sealed record CanvasPointDto(
    [property: Description("X coordinate in world canvas space.")] double X,
    [property: Description("Y coordinate in world canvas space.")] double Y
);

public sealed record CanvasShapeDto(
    string Id,
    string Type,
    double X,
    double Y,
    double Width,
    double Height,
    string FillColor,
    string StrokeColor,
    double StrokeWidth,
    string? Text = null,
    string? TextAlign = null,
    string? VerticalAlign = null,
    double? FontSize = null,
    bool? IsBold = null,
    bool? IsItalic = null,
    bool? IsUnderline = null,
    string? AuthorName = null,
    bool? ShowAuthor = null,
    int ZIndex = 1,
    bool? Locked = null,
    string? GroupId = null,
    string? StrokePattern = null,
    string? TextColor = null,
    string? ImageUrl = null,
    string? LinkBoardId = null,
    string? LinkFrameId = null,
    string? ExternalUrl = null,
    IReadOnlyDictionary<string, int>? Votes = null
);

public sealed record CanvasConnectionDto(
    string Id,
    string SourceShapeId,
    string SourceAnchor,
    string? TargetShapeId = null,
    string? TargetAnchor = null,
    CanvasPointDto? TargetPoint = null,
    string Routing = "orthogonal",
    string StrokeColor = "var(--canvas-color-default-stroke)",
    double StrokeWidth = 2,
    string Pattern = "solid",
    string EndMarker = "arrow",
    string? StartMarker = null,
    string? Text = null,
    IReadOnlyList<CanvasPointDto>? Waypoints = null
);

public sealed record CanvasDiagramDataDto(
    IReadOnlyList<CanvasShapeDto> Shapes,
    IReadOnlyList<CanvasConnectionDto> Connections,
    double? Zoom = null,
    double? PanX = null,
    double? PanY = null
);

public sealed record DiagramBoundsDto(
    double MinX,
    double MinY,
    double MaxX,
    double MaxY,
    double Width,
    double Height
);

public sealed record ShapeCatalogItemDto(
    string Type,
    string Category,
    string Label,
    double DefaultWidth,
    double DefaultHeight,
    string? DefaultText,
    IReadOnlyList<string> Aliases
);

public sealed record ColorPresetItemDto(
    string Id,
    string Label,
    string FillCssVar,
    string StrokeCssVar,
    string LightFillHex,
    string LightStrokeHex,
    string DarkFillHex,
    string DarkStrokeHex
);

public sealed record FramePresetItemDto(
    string Id,
    string Name,
    double Width,
    double Height,
    string Description
);

public sealed record DiagramCatalogDto(
    IReadOnlyList<ShapeCatalogItemDto> Shapes,
    IReadOnlyList<ColorPresetItemDto> Colors,
    IReadOnlyList<FramePresetItemDto> FramePresets,
    IReadOnlyList<string> AnchorPositions,
    IReadOnlyList<string> ConnectionRoutings,
    IReadOnlyList<string> ConnectionPatterns,
    IReadOnlyList<string> ConnectionMarkers,
    IReadOnlyList<string> LayoutModes
);

public sealed record UmlClassSectionInput(
    [property: Description("Class name displayed in the top compartment.")] string ClassName,
    [property: Description("Optional list of attribute lines (e.g. '+ id: Guid').")]
        IReadOnlyList<string>? Attributes = null,
    [property: Description("Optional list of method lines (e.g. '+ save(): Task').")]
        IReadOnlyList<string>? Methods = null
);

public sealed record UmlInterfaceSectionInput(
    [property: Description("Interface name displayed in the top compartment.")]
        string InterfaceName,
    [property: Description("Optional list of method signatures (e.g. '+ handle(): void').")]
        IReadOnlyList<string>? Methods = null
);

public sealed record ErTableSectionInput(
    [property: Description("Table or entity name displayed in the ER header.")] string TableName,
    [property: Description(
        "Optional list of column definitions (e.g. 'PK id: uuid', 'FK user_id: uuid', 'email: varchar(255)')."
    )]
        IReadOnlyList<string>? Columns = null
);

public sealed record DiagramFrameInput(
    [property: Description("Optional stable symbolic or existing frame ID (e.g. 'frame-api').")]
        string? Id = null,
    [property: Description("Frame title displayed in its header badge.")] string? Title = null,
    [property: Description(
        "Optional preset: custom, presentation-16-9, presentation-4-3, desktop, tablet, mobile, a4."
    )]
        string? Preset = null,
    [property: Description("Optional X coordinate; omitted when auto-layout or wrapping shapes.")]
        double? X = null,
    [property: Description("Optional Y coordinate; omitted when auto-layout or wrapping shapes.")]
        double? Y = null,
    [property: Description("Optional frame width.")] double? Width = null,
    [property: Description("Optional frame height.")] double? Height = null,
    [property: Description("Optional list of shape IDs that this frame should wrap/contain.")]
        IReadOnlyList<string>? ContainShapeIds = null
);

public sealed record DiagramShapeInput(
    [property: Description(
        "Optional stable symbolic or existing shape ID (e.g. 'api-gw', 'db-1')."
    )]
        string? Id = null,
    [property: Description(
        "Shape type from catalog or alias (e.g. 'rectangle', 'rounded-rectangle', 'ellipse', 'diamond', 'text-block', 'image', 'flowchart-process', 'flowchart-decision', 'flowchart-terminal', 'flowchart-io', 'flowchart-document', 'flowchart-database', 'uml-class', 'uml-interface', 'uml-actor', 'uml-usecase', 'uml-package', 'er-table', 'sticky-note', 'sticky-pad', 'frame')."
    )]
        string? Type = null,
    [property: Description(
        "Text label inside the shape. For UML shapes, you may use '---' separators or pass UmlClass/UmlInterface."
    )]
        string? Text = null,
    [property: Description("Optional X coordinate (overridden when Layout is not Manual).")]
        double? X = null,
    [property: Description("Optional Y coordinate (overridden when Layout is not Manual).")]
        double? Y = null,
    [property: Description("Optional width; auto-sized to fit text if omitted.")]
        double? Width = null,
    [property: Description("Optional height; auto-sized to fit text/compartments if omitted.")]
        double? Height = null,
    [property: Description(
        "Semantic theme-adaptive color preset name: default, inverse, blue, teal, green, lime, yellow, amber, orange, red, pink, purple."
    )]
        string? Color = null,
    [property: Description(
        "Optional explicit CSS fill color override (prefer Color preset for theme adaptability)."
    )]
        string? FillColor = null,
    [property: Description("Optional explicit CSS stroke color override.")]
        string? StrokeColor = null,
    [property: Description("Optional stroke width in pixels.")] double? StrokeWidth = null,
    [property: Description("Optional horizontal text alignment: left, center, right.")]
        string? TextAlign = null,
    [property: Description("Optional vertical text alignment: top, middle, bottom.")]
        string? VerticalAlign = null,
    [property: Description("Optional font size in pixels.")] double? FontSize = null,
    [property: Description("Bold text styling.")] bool? IsBold = null,
    [property: Description("Italic text styling.")] bool? IsItalic = null,
    [property: Description("Underline text styling.")] bool? IsUnderline = null,
    [property: Description("Optional author attribution shown on sticky notes.")]
        string? AuthorName = null,
    [property: Description("Whether to display AuthorName on sticky notes.")]
        bool? ShowAuthor = null,
    [property: Description("Optional layer order (frames default to 0, shapes >= 1).")]
        int? ZIndex = null,
    [property: Description("Whether the shape is locked against movement.")] bool? Locked = null,
    [property: Description("Optional group identifier for multi-shape grouping.")]
        string? GroupId = null,
    [property: Description(
        "Optional ID of a frame in the board/request that should contain this shape."
    )]
        string? FrameId = null,
    [property: Description("Structured UML class compartments (overrides raw Text if provided).")]
        UmlClassSectionInput? UmlClass = null,
    [property: Description(
        "Structured UML interface compartments (overrides raw Text if provided)."
    )]
        UmlInterfaceSectionInput? UmlInterface = null,
    [property: Description("Optional border line pattern: solid, dashed, dotted.")]
        string? StrokePattern = null,
    [property: Description("Optional explicit CSS text color override.")] string? TextColor = null,
    [property: Description("Optional sanitized data:image/*;base64 URL for 'image' shapes.")]
        string? ImageUrl = null,
    [property: Description("Structured ER table columns (overrides raw Text if provided).")]
        ErTableSectionInput? ErTable = null,
    [property: Description(
        "Optional linked board ID (Guid) for C4 drill-down navigation. Pass empty string to clear."
    )]
        string? LinkBoardId = null,
    [property: Description(
        "Optional linked frame ID on the target (or current) board for drill-down navigation. Pass empty string to clear."
    )]
        string? LinkFrameId = null,
    [property: Description(
        "Optional external https:// or http:// URL linked to this shape. Pass empty string to clear."
    )]
        string? ExternalUrl = null,
    [property: Description("Optional dot-vote counts keyed by participant username.")]
        IReadOnlyDictionary<string, int>? Votes = null
);

public sealed record DiagramConnectionInput(
    [property: Description("Optional stable symbolic or existing connection ID.")]
        string? Id = null,
    [property: Description("ID of the source shape.")] string SourceShapeId = "",
    [property: Description("ID of the target shape (required unless TargetPoint is set).")]
        string? TargetShapeId = null,
    [property: Description("Optional source anchor: auto, top, right, bottom, left.")]
        string? SourceAnchor = null,
    [property: Description("Optional target anchor: auto, top, right, bottom, left.")]
        string? TargetAnchor = null,
    [property: Description("Optional free endpoint when not connecting to a target shape.")]
        CanvasPointDto? TargetPoint = null,
    [property: Description("Optional label shown on the connector midpoint.")] string? Text = null,
    [property: Description("Routing style: orthogonal, straight, curved.")] string? Routing = null,
    [property: Description(
        "Semantic color preset name (default, blue, teal, green, amber, orange, red, purple, etc.)."
    )]
        string? Color = null,
    [property: Description("Optional explicit CSS stroke color override.")]
        string? StrokeColor = null,
    [property: Description("Optional stroke width in pixels.")] double? StrokeWidth = null,
    [property: Description("Line pattern: solid, dashed, dotted.")] string? Pattern = null,
    [property: Description(
        "Start marker: none, arrow, open-arrow, hollow-triangle, hollow-diamond, filled-diamond, crow-one, crow-many, crow-zero-one, crow-zero-many."
    )]
        string? StartMarker = null,
    [property: Description(
        "End marker: none, arrow, open-arrow, hollow-triangle, hollow-diamond, filled-diamond, crow-one, crow-many, crow-zero-one, crow-zero-many (defaults to arrow)."
    )]
        string? EndMarker = null,
    [property: Description("Optional manual polyline waypoints.")]
        IReadOnlyList<CanvasPointDto>? Waypoints = null
);

public sealed record CreateDiagramRequest(
    string? Name = null,
    string? Description = null,
    Guid? BoardId = null,
    bool ClearExisting = true,
    BoardBackgroundType? BackgroundType = null,
    string? BackgroundColor = null,
    double? BackgroundOpacity = null,
    IReadOnlyList<DiagramFrameInput>? Frames = null,
    IReadOnlyList<DiagramShapeInput>? Shapes = null,
    IReadOnlyList<DiagramConnectionInput>? Connections = null,
    DiagramLayoutMode Layout = DiagramLayoutMode.TopToBottom,
    double HorizontalSpacing = 80,
    double VerticalSpacing = 80
);

public sealed record ApplyDiagramChangesRequest(
    bool ClearExisting = false,
    IReadOnlyList<DiagramFrameInput>? UpsertFrames = null,
    IReadOnlyList<DiagramShapeInput>? UpsertShapes = null,
    IReadOnlyList<DiagramConnectionInput>? UpsertConnections = null,
    IReadOnlyList<string>? DeleteShapeIds = null,
    IReadOnlyList<string>? DeleteConnectionIds = null,
    DiagramLayoutMode? Layout = null,
    string? LayoutFrameId = null,
    double HorizontalSpacing = 80,
    double VerticalSpacing = 80,
    string? SaveRevisionTitle = null
);

public sealed record AutoLayoutDiagramRequest(
    DiagramLayoutMode Layout = DiagramLayoutMode.TopToBottom,
    string? FrameId = null,
    double HorizontalSpacing = 80,
    double VerticalSpacing = 80,
    bool RecomputeAnchors = true
);

public sealed record ThinkModeGroupDto(
    string Id,
    string Name,
    IReadOnlyList<string> MemberUsernames
);

public sealed record ThinkModeConfigDto(
    int? TimerSeconds = null,
    string? TimerStartedAt = null,
    string? TimerEndsAt = null,
    bool? IsTimerRunning = null,
    int? PausedRemainingSeconds = null,
    bool? ViewerParticipation = null,
    bool? HideOthersWriting = null,
    bool? FacilitatorReveal = null,
    IReadOnlyList<ThinkModeGroupDto>? Groups = null,
    string? Phase = null,
    int? VotesPerUser = null,
    bool? AnonymousStickies = null
);

public sealed record ConfigureThinkModeRequest(
    string Action,
    int? TimerSeconds = null,
    bool? ViewerParticipation = null,
    bool? HideOthersWriting = null,
    bool? FacilitatorReveal = null,
    IReadOnlyList<ThinkModeGroupDto>? Groups = null,
    string? Phase = null,
    int? VotesPerUser = null,
    bool? AnonymousStickies = null
);

public sealed record ThinkModeClusterInput(
    [property: Description("Cluster frame title.")] string Title,
    [property: Description("Sticky note shape IDs belonging to this cluster.")]
        IReadOnlyList<string> ShapeIds,
    [property: Description("Optional semantic color preset for the cluster frame/notes.")]
        string? Color = null
);

public sealed record SynthesizeThinkModeRequest(
    IReadOnlyList<ThinkModeClusterInput>? Clusters = null,
    bool ApplyClusterColors = false,
    string? SaveRevisionTitle = null
);

public sealed record ThinkModeClusterSummaryDto(
    string FrameId,
    string Title,
    IReadOnlyList<string> StickyNoteIds,
    int TotalVotes
);

public sealed record ThinkModeVotedIdeaDto(
    string ShapeId,
    string Text,
    int VoteCount,
    string? ClusterTitle
);

public sealed record ThinkModeSynthesisResultDto(
    Guid BoardId,
    string BoardName,
    int ClustersCreated,
    int StickyNotesClustered,
    int TotalVotesCounted,
    IReadOnlyList<ThinkModeClusterSummaryDto> Clusters,
    IReadOnlyList<ThinkModeVotedIdeaDto> TopVotedIdeas
);

public sealed record McpDiagramOverviewDto(
    int ShapeCount,
    int FrameCount,
    int ConnectionCount,
    DiagramBoundsDto? Bounds,
    IReadOnlyList<CanvasShapeDto> Shapes,
    IReadOnlyList<CanvasConnectionDto> Connections,
    IReadOnlyList<ShapeGeometryDto>? ShapeBounds = null,
    IReadOnlyList<ConnectionRouteDto>? ConnectionRoutes = null,
    DiagramLayoutDiagnosticsDto? Diagnostics = null
);

public sealed record ElementBoundsDto(
    double Left,
    double Top,
    double Right,
    double Bottom,
    double Width,
    double Height,
    double CenterX,
    double CenterY
);

public sealed record ShapeGeometryDto(
    string Id,
    string Type,
    string? FrameId,
    ElementBoundsDto Bounds
);

public sealed record ConnectionRouteDto(
    string Id,
    string SourceShapeId,
    string SourceAnchor,
    string? TargetShapeId,
    string? TargetAnchor,
    string Routing,
    CanvasPointDto StartPoint,
    CanvasPointDto EndPoint,
    CanvasPointDto Midpoint,
    IReadOnlyList<CanvasPointDto>? ExplicitWaypoints,
    IReadOnlyList<CanvasPointDto> RoutePoints,
    ElementBoundsDto Bounds,
    ElementBoundsDto? LabelBounds
);

public sealed record ShapeOverlapIssueDto(
    string ShapeIdA,
    string ShapeIdB,
    double OverlapWidth,
    double OverlapHeight
);

public sealed record SharedConnectorTrunkIssueDto(
    string ConnectionIdA,
    string ConnectionIdB,
    string Orientation,
    double Coordinate,
    double SpanStart,
    double SpanEnd,
    double OverlapLength
);

public sealed record ConnectorShapeCrossingIssueDto(string ConnectionId, string ShapeId);

public sealed record DiagramLayoutDiagnosticsDto(
    bool HasIssues,
    IReadOnlyList<ShapeOverlapIssueDto> OverlappingShapes,
    IReadOnlyList<SharedConnectorTrunkIssueDto> SharedConnectorTrunks,
    IReadOnlyList<ConnectorShapeCrossingIssueDto> ConnectorShapeCrossings
);

public sealed record DiagramGeometryReportDto(
    DiagramBoundsDto? Bounds,
    IReadOnlyList<ShapeGeometryDto> ShapeBounds,
    IReadOnlyList<ConnectionRouteDto> ConnectionRoutes,
    DiagramLayoutDiagnosticsDto Diagnostics
);

public sealed record RenderedBoardImageDto(
    int PixelWidth,
    int PixelHeight,
    string MimeType,
    byte[] ImageBytes
);

public sealed record RenderBoardImageResultDto(
    Guid BoardId,
    string BoardName,
    string? FrameId,
    string Theme,
    int LogicalWidth,
    int LogicalHeight,
    int PixelWidth,
    int PixelHeight,
    double Scale,
    string MimeType,
    bool IncludeAnnotations,
    byte[] ImageBytes,
    DiagramGeometryReportDto Geometry
);

public sealed record McpBoardDetailDto(
    Guid Id,
    string Name,
    string? Description,
    Guid OwnerId,
    string OwnerUsername,
    BoardRole UserRole,
    BoardBackgroundType BackgroundType,
    string? BackgroundColor,
    double BackgroundOpacity,
    BoardMode Mode,
    ThinkModeConfigDto? ThinkModeConfig,
    string BoardPath,
    DateTimeOffset CreatedAt,
    DateTimeOffset ModifiedAt,
    IReadOnlyList<BoardMemberDto> Members,
    McpDiagramOverviewDto? Diagram
);

public sealed record McpBoardCreatedDto(
    Guid Id,
    string Name,
    string? Description,
    Guid OwnerId,
    string OwnerUsername,
    BoardRole UserRole,
    BoardBackgroundType BackgroundType,
    string? BackgroundColor,
    double BackgroundOpacity,
    BoardMode Mode,
    string BoardPath,
    DateTimeOffset CreatedAt,
    DateTimeOffset ModifiedAt
);

public sealed record DiagramMutationResultDto(
    Guid BoardId,
    string BoardName,
    string BoardPath,
    int TotalShapes,
    int TotalFrames,
    int TotalConnections,
    IReadOnlyList<string> UpsertedShapeIds,
    IReadOnlyList<string> UpsertedConnectionIds,
    IReadOnlyList<string> DeletedShapeIds,
    IReadOnlyList<string> DeletedConnectionIds,
    Guid? SavedRevisionId = null,
    DiagramBoundsDto? Bounds = null,
    IReadOnlyList<ShapeGeometryDto>? ShapeBounds = null,
    IReadOnlyList<ConnectionRouteDto>? ConnectionRoutes = null,
    DiagramLayoutDiagnosticsDto? Diagnostics = null
);

public sealed record ExportBoardSvgResultDto(
    Guid BoardId,
    string BoardName,
    string? FrameId,
    int Width,
    int Height,
    string Svg
);

public sealed record ParsedDiagramSpec(
    string DiagramType,
    DiagramLayoutMode SuggestedLayout,
    IReadOnlyList<DiagramFrameInput> Frames,
    IReadOnlyList<DiagramShapeInput> Shapes,
    IReadOnlyList<DiagramConnectionInput> Connections
);

public sealed record ImportMermaidRequest(
    string MermaidCode,
    string? Name = null,
    string? Description = null,
    Guid? BoardId = null,
    bool ReplaceExisting = false,
    DiagramLayoutMode? Layout = null
);

public sealed record ImportBoardMermaidRequest(
    string MermaidCode,
    bool ReplaceExisting = false,
    DiagramLayoutMode? Layout = null
);

public sealed record ExportMermaidResultDto(
    Guid BoardId,
    string BoardName,
    string DiagramType,
    string MermaidCode
);

public sealed record ImportSqlErdRequest(
    string SqlDdl,
    string? Name = null,
    string? Description = null,
    Guid? BoardId = null,
    bool ReplaceExisting = false,
    DiagramLayoutMode? Layout = null
);

public sealed record ImportBoardSqlErdRequest(
    string SqlDdl,
    bool ReplaceExisting = false,
    DiagramLayoutMode? Layout = null
);

public sealed record ImportArchitectureSpecRequest(
    string SpecContent,
    string Format = "auto",
    string? Name = null,
    string? Description = null,
    Guid? BoardId = null,
    bool ReplaceExisting = false,
    DiagramLayoutMode? Layout = null
);

public sealed record ImportBoardArchitectureRequest(
    string SpecContent,
    string Format = "auto",
    bool ReplaceExisting = false,
    DiagramLayoutMode? Layout = null
);

public sealed record BoardSvgPreviewResultDto(bool HasContent, string? Svg, string? ETag);
