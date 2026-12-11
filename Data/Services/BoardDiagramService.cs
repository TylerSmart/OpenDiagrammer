using System.Text.Json;
using System.Text.Json.Serialization;
using App.Core.Authentication;
using App.Core.Boards;
using App.Core.Exceptions;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace App.Data.Services;

public sealed class BoardDiagramService(
    AppDbContext dbContext,
    IBoardService boardService,
    IYDotNetDiagramCodec codec,
    IBoardRealtimeNotifier realtimeNotifier,
    IBoardImageRenderer imageRenderer
) : IBoardDiagramService
{
    private static readonly JsonSerializerOptions ThinkModeJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false,
    };

    public async Task<McpBoardDetailDto?> GetMcpBoardDetailAsync(
        Guid userId,
        Guid boardId,
        bool includeDiagram = true,
        string? frameId = null,
        string? searchText = null,
        CancellationToken cancellationToken = default
    )
    {
        var board = await boardService.GetBoardByIdAsync(userId, boardId, cancellationToken);
        if (board is null)
        {
            return null;
        }

        McpDiagramOverviewDto? overview = null;
        if (includeDiagram)
        {
            var diagram = codec.ReadDiagram(board.CrdtState, board.CanvasDataJson);
            overview = BuildDiagramOverview(diagram, frameId, searchText);
        }

        return ToMcpBoardDetail(board, overview);
    }

    public async Task<DiagramMutationResultDto> CreateDiagramAsync(
        Guid userId,
        CreateDiagramRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        ValidateCreateDiagramInputs(request);

        Guid boardId;
        if (request.BoardId.HasValue)
        {
            boardId = request.BoardId.Value;
        }
        else
        {
            var name = request.Name!.Trim();
            var created = await boardService.CreateBoardAsync(
                userId,
                new CreateBoardRequest(
                    Name: name,
                    Description: request.Description,
                    BackgroundType: request.BackgroundType,
                    BackgroundColor: request.BackgroundColor,
                    BackgroundOpacity: request.BackgroundOpacity
                ),
                cancellationToken
            );
            boardId = created.Id;
        }

        var changes = new ApplyDiagramChangesRequest(
            ClearExisting: request.BoardId.HasValue && request.ClearExisting,
            UpsertFrames: request.Frames,
            UpsertShapes: request.Shapes,
            UpsertConnections: request.Connections,
            Layout: request.Layout,
            HorizontalSpacing: request.HorizontalSpacing,
            VerticalSpacing: request.VerticalSpacing
        );

        return await ApplyDiagramChangesAsync(userId, boardId, changes, cancellationToken);
    }

    public async Task<DiagramMutationResultDto> ApplyDiagramChangesAsync(
        Guid userId,
        Guid boardId,
        ApplyDiagramChangesRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var board = await dbContext
            .Boards.Include(b => b.Owner)
            .Include(b => b.Members)
            .FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);

        if (board is null)
        {
            throw new NotFoundException($"Board '{boardId}' was not found.");
        }

        var user = await dbContext.Users.FirstAsync(u => u.Id == userId, cancellationToken);
        var member = board.Members.FirstOrDefault(m => m.UserId == userId);
        var userRole = ResolveBoardRole(board, member, user);

        if (userRole is null)
        {
            throw new ForbiddenException("You are not a member of this board.");
        }

        var isViewerParticipant =
            userRole == BoardRole.Viewer
            && board.Mode == BoardMode.ThinkMode
            && IsViewerParticipationEnabled(board.ThinkModeConfigJson);

        if (!userRole.Value.CanEditBoard() && !isViewerParticipant)
        {
            throw new ForbiddenException("You do not have permission to edit this board.");
        }

        if (isViewerParticipant)
        {
            ValidateViewerThinkModeChanges(request, user.Username);
        }

        if (
            !string.IsNullOrWhiteSpace(request.SaveRevisionTitle)
            && !userRole.Value.CanCreateRevision()
        )
        {
            throw new ForbiddenException("Your role does not permit creating revisions.");
        }

        var upsertedShapeIds = new List<string>();
        var upsertedConnectionIds = new List<string>();
        var deletedShapeIds = new List<string>();
        var deletedConnectionIds = new List<string>();

        var hasChanges =
            request.ClearExisting
            || (request.UpsertFrames is { Count: > 0 })
            || (request.UpsertShapes is { Count: > 0 })
            || (request.UpsertConnections is { Count: > 0 })
            || (request.DeleteShapeIds is { Count: > 0 })
            || (request.DeleteConnectionIds is { Count: > 0 })
            || (request.Layout is not null && request.Layout != DiagramLayoutMode.Manual);

        CrdtDiagramTransformResult? transformResult = null;
        if (hasChanges)
        {
            transformResult = codec.ApplyDiagramTransform(
                board.CrdtState,
                board.CanvasDataJson,
                (existingShapes, existingConnections) =>
                    TransformDiagram(
                        existingShapes,
                        existingConnections,
                        request,
                        user.Username,
                        isViewerParticipant,
                        upsertedShapeIds,
                        upsertedConnectionIds,
                        deletedShapeIds,
                        deletedConnectionIds
                    )
            );

            board.CrdtState = transformResult.FullCrdtState;
            board.CanvasDataJson = transformResult.CanvasDataJson;
            board.ModifiedAt = DateTimeOffset.UtcNow;
            board.ModifiedBy = user.Username;
        }

        Guid? savedRevisionId = null;
        if (!string.IsNullOrWhiteSpace(request.SaveRevisionTitle))
        {
            var title = request.SaveRevisionTitle.Trim();
            if (title.Length > 200)
            {
                throw new DomainValidationException(
                    "Revision title must be 200 characters or fewer.",
                    "Invalid revision title"
                );
            }

            var revision = new BoardRevision
            {
                Id = Guid.NewGuid(),
                BoardId = board.Id,
                CreatedById = userId,
                Title = title,
                CanvasDataJson = board.CanvasDataJson,
                CrdtState = board.CrdtState,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            dbContext.BoardRevisions.Add(revision);
            savedRevisionId = revision.Id;
        }

        if (hasChanges || savedRevisionId.HasValue)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        if (transformResult is { DeltaCrdtUpdate.Length: > 0 })
        {
            await realtimeNotifier.NotifyCrdtUpdateAsync(
                board.Id,
                transformResult.DeltaCrdtUpdate,
                cancellationToken
            );
        }

        var finalDiagram =
            transformResult?.Diagram ?? codec.ReadDiagram(board.CrdtState, board.CanvasDataJson);
        var frameCount = finalDiagram.Shapes.Count(s => s.Type == "frame");
        var report = DiagramGeometryAnalyzer.Analyze(finalDiagram.Shapes, finalDiagram.Connections);

        return new DiagramMutationResultDto(
            BoardId: board.Id,
            BoardName: board.Name,
            BoardPath: $"/board/{board.Id}",
            TotalShapes: finalDiagram.Shapes.Count,
            TotalFrames: frameCount,
            TotalConnections: finalDiagram.Connections.Count,
            UpsertedShapeIds: upsertedShapeIds,
            UpsertedConnectionIds: upsertedConnectionIds,
            DeletedShapeIds: deletedShapeIds,
            DeletedConnectionIds: deletedConnectionIds,
            SavedRevisionId: savedRevisionId,
            Bounds: report.Bounds,
            ShapeBounds: report.ShapeBounds,
            ConnectionRoutes: report.ConnectionRoutes,
            Diagnostics: report.Diagnostics
        );
    }

    public async Task<DiagramMutationResultDto> AutoLayoutDiagramAsync(
        Guid userId,
        Guid boardId,
        AutoLayoutDiagramRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var board = await dbContext
            .Boards.Include(b => b.Members)
            .FirstOrDefaultAsync(b => b.Id == boardId, cancellationToken);

        if (board is null)
        {
            throw new NotFoundException($"Board '{boardId}' was not found.");
        }

        var user = await dbContext.Users.FirstAsync(u => u.Id == userId, cancellationToken);
        var member = board.Members.FirstOrDefault(m => m.UserId == userId);
        var userRole = ResolveBoardRole(board, member, user);

        if (userRole is null || !userRole.Value.CanEditBoard())
        {
            throw new ForbiddenException("You do not have permission to edit this board.");
        }

        var transformResult = codec.ApplyDiagramTransform(
            board.CrdtState,
            board.CanvasDataJson,
            (shapes, connections) =>
                DiagramLayoutEngine.ApplyLayout(
                    shapes,
                    connections,
                    request.Layout,
                    request.FrameId,
                    explicitFrameAssignments: null,
                    autoSizedFrameIds: null,
                    request.HorizontalSpacing,
                    request.VerticalSpacing,
                    request.RecomputeAnchors
                )
        );

        board.CrdtState = transformResult.FullCrdtState;
        board.CanvasDataJson = transformResult.CanvasDataJson;
        board.ModifiedAt = DateTimeOffset.UtcNow;
        board.ModifiedBy = user.Username;

        await dbContext.SaveChangesAsync(cancellationToken);

        if (transformResult.DeltaCrdtUpdate.Length > 0)
        {
            await realtimeNotifier.NotifyCrdtUpdateAsync(
                board.Id,
                transformResult.DeltaCrdtUpdate,
                cancellationToken
            );
        }

        var laidOutShapeIds = transformResult.Diagram.Shapes.Select(s => s.Id).ToList();
        var laidOutConnIds = transformResult.Diagram.Connections.Select(c => c.Id).ToList();
        var report = DiagramGeometryAnalyzer.Analyze(
            transformResult.Diagram.Shapes,
            transformResult.Diagram.Connections
        );

        return new DiagramMutationResultDto(
            BoardId: board.Id,
            BoardName: board.Name,
            BoardPath: $"/board/{board.Id}",
            TotalShapes: transformResult.Diagram.Shapes.Count,
            TotalFrames: transformResult.Diagram.Shapes.Count(s => s.Type == "frame"),
            TotalConnections: transformResult.Diagram.Connections.Count,
            UpsertedShapeIds: laidOutShapeIds,
            UpsertedConnectionIds: laidOutConnIds,
            DeletedShapeIds: [],
            DeletedConnectionIds: [],
            Bounds: report.Bounds,
            ShapeBounds: report.ShapeBounds,
            ConnectionRoutes: report.ConnectionRoutes,
            Diagnostics: report.Diagnostics
        );
    }

    public async Task<McpBoardDetailDto> ConfigureThinkModeAsync(
        Guid userId,
        Guid boardId,
        ConfigureThinkModeRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var board = await boardService.GetBoardByIdAsync(userId, boardId, cancellationToken);
        if (board is null)
        {
            throw new NotFoundException($"Board '{boardId}' was not found.");
        }

        if (!board.UserRole.CanChangeBoardMode())
        {
            throw new ForbiddenException(
                "Only board owners and administrators can change Think Mode settings."
            );
        }

        var action = request.Action?.Trim().ToLowerInvariant();
        if (action is not ("start" or "update" or "end"))
        {
            throw new DomainValidationException(
                $"Invalid Think Mode action '{request.Action}'. Valid actions: start, update, end.",
                "Invalid Think Mode action"
            );
        }

        BoardMode nextMode;
        string? nextConfigJson;

        if (action == "end")
        {
            nextMode = BoardMode.Normal;
            nextConfigJson = null;
        }
        else
        {
            nextMode = BoardMode.ThinkMode;
            var existingConfig = ParseThinkModeConfig(board.ThinkModeConfigJson);
            var timerSeconds = request.TimerSeconds ?? existingConfig?.TimerSeconds;
            if (timerSeconds is < 0 or > 14_400)
            {
                throw new DomainValidationException(
                    "TimerSeconds must be between 0 and 14400 seconds (4 hours).",
                    "Invalid Think Mode timer"
                );
            }

            string? timerStartedAt = existingConfig?.TimerStartedAt;
            string? timerEndsAt = existingConfig?.TimerEndsAt;
            bool? isTimerRunning = existingConfig?.IsTimerRunning;

            if (request.TimerSeconds.HasValue)
            {
                if (request.TimerSeconds.Value > 0)
                {
                    var now = DateTimeOffset.UtcNow;
                    timerStartedAt = now.ToString("O");
                    timerEndsAt = now.AddSeconds(request.TimerSeconds.Value).ToString("O");
                    isTimerRunning = true;
                }
                else
                {
                    timerSeconds = null;
                    timerStartedAt = null;
                    timerEndsAt = null;
                    isTimerRunning = false;
                }
            }
            else if (action == "start" && timerSeconds is > 0)
            {
                var now = DateTimeOffset.UtcNow;
                timerStartedAt = now.ToString("O");
                timerEndsAt = now.AddSeconds(timerSeconds.Value).ToString("O");
                isTimerRunning = true;
            }

            var nextConfig = new ThinkModeConfigDto(
                TimerSeconds: timerSeconds,
                TimerStartedAt: timerStartedAt,
                TimerEndsAt: timerEndsAt,
                IsTimerRunning: isTimerRunning,
                ViewerParticipation: request.ViewerParticipation
                    ?? existingConfig?.ViewerParticipation
                    ?? true,
                HideOthersWriting: request.HideOthersWriting
                    ?? existingConfig?.HideOthersWriting
                    ?? false,
                Groups: request.Groups ?? existingConfig?.Groups
            );

            nextConfigJson = JsonSerializer.Serialize(nextConfig, ThinkModeJsonOptions);
        }

        var updated =
            await boardService.UpdateBoardAsync(
                userId,
                boardId,
                new UpdateBoardRequest(
                    Name: board.Name,
                    Description: board.Description,
                    BackgroundType: board.BackgroundType,
                    BackgroundColor: board.BackgroundColor,
                    BackgroundOpacity: board.BackgroundOpacity,
                    Mode: nextMode,
                    ThinkModeConfigJson: nextConfigJson,
                    CanvasDataJson: null
                ),
                cancellationToken
            ) ?? throw new NotFoundException($"Board '{boardId}' was not found.");

        await realtimeNotifier.NotifyBoardModeUpdateAsync(
            boardId,
            updated.Mode,
            updated.ThinkModeConfigJson,
            cancellationToken
        );

        var diagram = codec.ReadDiagram(updated.CrdtState, updated.CanvasDataJson);
        return ToMcpBoardDetail(updated, BuildDiagramOverview(diagram, null, null));
    }

    public async Task<McpBoardDetailDto?> RestoreRevisionWithRealtimeSyncAsync(
        Guid userId,
        Guid boardId,
        Guid revisionId,
        CancellationToken cancellationToken = default
    )
    {
        var preRestoreBoard = await boardService.GetBoardByIdAsync(
            userId,
            boardId,
            cancellationToken
        );
        if (preRestoreBoard is null)
        {
            return null;
        }

        var restoredBoard = await boardService.RestoreBoardRevisionAsync(
            userId,
            boardId,
            revisionId,
            cancellationToken
        );
        if (restoredBoard is null)
        {
            return null;
        }

        var restoredDiagram = codec.ReadDiagram(
            restoredBoard.CrdtState,
            restoredBoard.CanvasDataJson
        );
        var transition = codec.ApplyDiagramTransform(
            preRestoreBoard.CrdtState,
            preRestoreBoard.CanvasDataJson,
            (_, _) => (restoredDiagram.Shapes, restoredDiagram.Connections)
        );

        var trackedBoard = await dbContext.Boards.FirstOrDefaultAsync(
            b => b.Id == boardId,
            cancellationToken
        );
        if (trackedBoard is not null)
        {
            trackedBoard.CrdtState = transition.FullCrdtState;
            trackedBoard.CanvasDataJson = transition.CanvasDataJson;
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        if (transition.DeltaCrdtUpdate.Length > 0)
        {
            await realtimeNotifier.NotifyCrdtUpdateAsync(
                boardId,
                transition.DeltaCrdtUpdate,
                cancellationToken
            );
        }

        return ToMcpBoardDetail(
            restoredBoard with
            {
                CanvasDataJson = transition.CanvasDataJson,
                CrdtState = transition.FullCrdtState,
            },
            BuildDiagramOverview(transition.Diagram, null, null)
        );
    }

    public async Task<ExportBoardSvgResultDto> ExportBoardSvgAsync(
        Guid userId,
        Guid boardId,
        string? frameId = null,
        bool isDark = false,
        bool transparentBackground = false,
        CancellationToken cancellationToken = default
    )
    {
        var board = await boardService.GetBoardByIdAsync(userId, boardId, cancellationToken);
        if (board is null)
        {
            throw new NotFoundException($"Board '{boardId}' was not found.");
        }

        var diagram = codec.ReadDiagram(board.CrdtState, board.CanvasDataJson);
        var (width, height, svg) = BoardSvgExporter.ExportSvg(
            diagram,
            frameId,
            isDark,
            transparentBackground
        );

        return new ExportBoardSvgResultDto(
            BoardId: board.Id,
            BoardName: board.Name,
            FrameId: frameId,
            Width: width,
            Height: height,
            Svg: svg
        );
    }

    public async Task<RenderBoardImageResultDto> RenderBoardImageAsync(
        Guid userId,
        Guid boardId,
        string? frameId = null,
        bool isDark = false,
        bool transparentBackground = false,
        double scale = 1.5,
        int maxDimension = 1600,
        bool includeAnnotations = false,
        CancellationToken cancellationToken = default
    )
    {
        var board = await boardService.GetBoardByIdAsync(userId, boardId, cancellationToken);
        if (board is null)
        {
            throw new NotFoundException($"Board '{boardId}' was not found.");
        }

        var diagram = codec.ReadDiagram(board.CrdtState, board.CanvasDataJson);
        var (width, height, svg) = BoardSvgExporter.ExportSvg(
            diagram,
            frameId,
            isDark,
            transparentBackground,
            includeAnnotations
        );

        var overview = BuildDiagramOverview(diagram, frameId, searchText: null);
        var geometry = new DiagramGeometryReportDto(
            Bounds: overview.Bounds,
            ShapeBounds: overview.ShapeBounds ?? [],
            ConnectionRoutes: overview.ConnectionRoutes ?? [],
            Diagnostics: overview.Diagnostics ?? new DiagramLayoutDiagnosticsDto(false, [], [], [])
        );

        var rendered = imageRenderer.RenderSvgToPng(svg, width, height, scale, maxDimension);
        var effectiveScale = Math.Round(rendered.PixelWidth / (double)Math.Max(1, width), 3);

        return new RenderBoardImageResultDto(
            BoardId: board.Id,
            BoardName: board.Name,
            FrameId: frameId,
            Theme: isDark ? "dark" : "light",
            LogicalWidth: width,
            LogicalHeight: height,
            PixelWidth: rendered.PixelWidth,
            PixelHeight: rendered.PixelHeight,
            Scale: effectiveScale,
            MimeType: rendered.MimeType,
            IncludeAnnotations: includeAnnotations,
            ImageBytes: rendered.ImageBytes,
            Geometry: geometry
        );
    }

    private static void ValidateCreateDiagramInputs(CreateDiagramRequest request)
    {
        if (!request.BoardId.HasValue)
        {
            if (string.IsNullOrWhiteSpace(request.Name))
            {
                throw new DomainValidationException(
                    "Board name is required when creating a new diagram without an existing boardId.",
                    "Invalid board name"
                );
            }

            if (request.Name.Trim().Length > 200)
            {
                throw new DomainValidationException(
                    "Board name must be 200 characters or fewer.",
                    "Invalid board name"
                );
            }

            if (request.Description is { Length: > 2000 })
            {
                throw new DomainValidationException(
                    "Board description must be 2000 characters or fewer.",
                    "Invalid board description"
                );
            }
        }

        if (request.Frames is not null)
        {
            foreach (var frame in request.Frames)
            {
                DiagramCatalog.ResolveFramePreset(frame.Preset);
            }
        }

        if (request.Shapes is not null)
        {
            foreach (var shape in request.Shapes)
            {
                if (!string.IsNullOrWhiteSpace(shape.Type))
                {
                    DiagramCatalog.ResolveShapeType(shape.Type);
                }
                if (!string.IsNullOrWhiteSpace(shape.Color))
                {
                    DiagramCatalog.ResolveColorPreset(shape.Color);
                }
                if (!string.IsNullOrWhiteSpace(shape.TextAlign))
                {
                    DiagramCatalog.ResolveTextAlign(shape.TextAlign);
                }
                if (!string.IsNullOrWhiteSpace(shape.VerticalAlign))
                {
                    DiagramCatalog.ResolveVerticalAlign(shape.VerticalAlign);
                }
            }
        }

        if (request.Connections is not null)
        {
            HashSet<string>? newElementIds = null;
            if (!request.BoardId.HasValue)
            {
                newElementIds = new HashSet<string>(StringComparer.Ordinal);
                if (request.Frames is not null)
                {
                    foreach (var f in request.Frames)
                    {
                        if (!string.IsNullOrWhiteSpace(f.Id))
                        {
                            newElementIds.Add(f.Id.Trim());
                        }
                    }
                }
                if (request.Shapes is not null)
                {
                    foreach (var s in request.Shapes)
                    {
                        if (!string.IsNullOrWhiteSpace(s.Id))
                        {
                            newElementIds.Add(s.Id.Trim());
                        }
                    }
                }
            }

            foreach (var conn in request.Connections)
            {
                if (string.IsNullOrWhiteSpace(conn.SourceShapeId))
                {
                    throw new DomainValidationException(
                        "Each connection requires a non-empty sourceShapeId.",
                        "Invalid connection"
                    );
                }
                if (newElementIds is not null && !newElementIds.Contains(conn.SourceShapeId.Trim()))
                {
                    throw new NotFoundException(
                        $"Connection references missing source shape '{conn.SourceShapeId}'."
                    );
                }
                if (string.IsNullOrWhiteSpace(conn.TargetShapeId) && conn.TargetPoint is null)
                {
                    throw new DomainValidationException(
                        $"Connection from '{conn.SourceShapeId}' requires either targetShapeId or targetPoint.",
                        "Invalid connection"
                    );
                }
                if (
                    newElementIds is not null
                    && !string.IsNullOrWhiteSpace(conn.TargetShapeId)
                    && !newElementIds.Contains(conn.TargetShapeId.Trim())
                )
                {
                    throw new NotFoundException(
                        $"Connection references missing target shape '{conn.TargetShapeId}'."
                    );
                }
                if (!string.IsNullOrWhiteSpace(conn.Routing))
                {
                    DiagramCatalog.ResolveRouting(conn.Routing);
                }
                if (!string.IsNullOrWhiteSpace(conn.Pattern))
                {
                    DiagramCatalog.ResolvePattern(conn.Pattern);
                }
                if (!string.IsNullOrWhiteSpace(conn.StartMarker))
                {
                    DiagramCatalog.ResolveMarker(conn.StartMarker, "none");
                }
                if (!string.IsNullOrWhiteSpace(conn.EndMarker))
                {
                    DiagramCatalog.ResolveMarker(conn.EndMarker, "arrow");
                }
                if (!string.IsNullOrWhiteSpace(conn.Color))
                {
                    DiagramCatalog.ResolveColorPreset(conn.Color);
                }
            }
        }
    }

    private static void ValidateViewerThinkModeChanges(
        ApplyDiagramChangesRequest request,
        string username
    )
    {
        if (
            request.ClearExisting
            || (request.UpsertFrames is { Count: > 0 })
            || (request.UpsertConnections is { Count: > 0 })
            || (request.DeleteShapeIds is { Count: > 0 })
            || (request.DeleteConnectionIds is { Count: > 0 })
            || (request.Layout is not null && request.Layout != DiagramLayoutMode.Manual)
        )
        {
            throw new ForbiddenException(
                "Viewers participating in Think Mode can only add or edit their own sticky notes."
            );
        }

        if (request.UpsertShapes is null)
        {
            return;
        }

        foreach (var shape in request.UpsertShapes)
        {
            if (!string.IsNullOrWhiteSpace(shape.Type))
            {
                var resolved = DiagramCatalog.ResolveShapeType(shape.Type);
                if (resolved.Type != "sticky-note")
                {
                    throw new ForbiddenException(
                        "Viewers participating in Think Mode can only add sticky-note shapes."
                    );
                }
            }

            if (
                !string.IsNullOrWhiteSpace(shape.AuthorName)
                && !string.Equals(
                    shape.AuthorName.Trim(),
                    username,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                throw new ForbiddenException(
                    "Viewers participating in Think Mode cannot attribute sticky notes to another user."
                );
            }
        }
    }

    private static (
        IReadOnlyList<CanvasShapeDto> Shapes,
        IReadOnlyList<CanvasConnectionDto> Connections
    ) TransformDiagram(
        IReadOnlyList<CanvasShapeDto> existingShapes,
        IReadOnlyList<CanvasConnectionDto> existingConnections,
        ApplyDiagramChangesRequest request,
        string actorUsername,
        bool isViewerParticipant,
        List<string> upsertedShapeIds,
        List<string> upsertedConnectionIds,
        List<string> deletedShapeIds,
        List<string> deletedConnectionIds
    )
    {
        var workingShapes = request.ClearExisting
            ? new List<CanvasShapeDto>()
            : existingShapes.ToList();
        var workingConnections = request.ClearExisting
            ? new List<CanvasConnectionDto>()
            : existingConnections.ToList();

        if (request.ClearExisting)
        {
            deletedShapeIds.AddRange(existingShapes.Select(s => s.Id));
            deletedConnectionIds.AddRange(existingConnections.Select(c => c.Id));
        }

        if (request.DeleteShapeIds is { Count: > 0 })
        {
            var deleteSet = request
                .DeleteShapeIds.Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id.Trim())
                .ToHashSet(StringComparer.Ordinal);

            foreach (var s in workingShapes.Where(s => deleteSet.Contains(s.Id)))
            {
                deletedShapeIds.Add(s.Id);
            }
            workingShapes.RemoveAll(s => deleteSet.Contains(s.Id));

            foreach (
                var c in workingConnections.Where(c =>
                    deleteSet.Contains(c.SourceShapeId)
                    || (c.TargetShapeId is not null && deleteSet.Contains(c.TargetShapeId))
                )
            )
            {
                deletedConnectionIds.Add(c.Id);
            }
            workingConnections.RemoveAll(c =>
                deleteSet.Contains(c.SourceShapeId)
                || (c.TargetShapeId is not null && deleteSet.Contains(c.TargetShapeId))
            );
        }

        if (request.DeleteConnectionIds is { Count: > 0 })
        {
            var deleteConnSet = request
                .DeleteConnectionIds.Where(id => !string.IsNullOrWhiteSpace(id))
                .Select(id => id.Trim())
                .ToHashSet(StringComparer.Ordinal);

            foreach (var c in workingConnections.Where(c => deleteConnSet.Contains(c.Id)))
            {
                deletedConnectionIds.Add(c.Id);
            }
            workingConnections.RemoveAll(c => deleteConnSet.Contains(c.Id));
        }

        var explicitFrameAssignments = new Dictionary<string, string>(StringComparer.Ordinal);
        var autoSizedFrameIds = new HashSet<string>(StringComparer.Ordinal);
        var preserveWaypointsConnIds = new HashSet<string>(StringComparer.Ordinal);
        var excludeFromImplicitFrameMembership = new HashSet<string>(StringComparer.Ordinal);
        var maxZ = workingShapes
            .Where(s => s.Type != "frame")
            .Select(s => s.ZIndex)
            .DefaultIfEmpty(0)
            .Max();

        // 1. Upsert Frames
        if (request.UpsertFrames is { Count: > 0 })
        {
            foreach (var frameInput in request.UpsertFrames)
            {
                var id = string.IsNullOrWhiteSpace(frameInput.Id)
                    ? GenerateId("shape")
                    : frameInput.Id.Trim();
                var idx = workingShapes.FindIndex(s => s.Id == id);
                var existing = idx >= 0 ? workingShapes[idx] : null;

                if (existing is not null && existing.Type != "frame")
                {
                    throw new DomainValidationException(
                        $"Element '{id}' already exists as shape type '{existing.Type}' and cannot be updated as a frame.",
                        "Type mismatch"
                    );
                }

                if (existing is not null)
                {
                    var preset = !string.IsNullOrWhiteSpace(frameInput.Preset)
                        ? DiagramCatalog.ResolveFramePreset(frameInput.Preset)
                        : null;
                    var nextWidth = frameInput.Width ?? preset?.Width ?? existing.Width;
                    var nextHeight = frameInput.Height ?? preset?.Height ?? existing.Height;
                    var updated = existing with
                    {
                        Text = frameInput.Title?.Trim() ?? existing.Text,
                        X = frameInput.X.HasValue ? Math.Round(frameInput.X.Value) : existing.X,
                        Y = frameInput.Y.HasValue ? Math.Round(frameInput.Y.Value) : existing.Y,
                        Width = Math.Max(DiagramCatalog.MinShapeWidth, Math.Round(nextWidth)),
                        Height = Math.Max(DiagramCatalog.MinShapeHeight, Math.Round(nextHeight)),
                        ZIndex = 0,
                    };
                    workingShapes[idx] = updated;
                }
                else
                {
                    var preset = DiagramCatalog.ResolveFramePreset(frameInput.Preset);
                    var width = Math.Max(
                        DiagramCatalog.MinShapeWidth,
                        Math.Round(frameInput.Width ?? preset.Width)
                    );
                    var height = Math.Max(
                        DiagramCatalog.MinShapeHeight,
                        Math.Round(frameInput.Height ?? preset.Height)
                    );

                    var hasCustomDimensions =
                        frameInput.Width.HasValue
                        || frameInput.Height.HasValue
                        || (
                            !string.IsNullOrWhiteSpace(frameInput.Preset)
                            && !string.Equals(
                                frameInput.Preset.Trim(),
                                "custom",
                                StringComparison.OrdinalIgnoreCase
                            )
                        );
                    if (!hasCustomDimensions)
                    {
                        autoSizedFrameIds.Add(id);
                    }

                    double x;
                    double y;
                    if (frameInput.X.HasValue && frameInput.Y.HasValue)
                    {
                        x = Math.Round(frameInput.X.Value);
                        y = Math.Round(frameInput.Y.Value);
                    }
                    else if (
                        frameInput.ContainShapeIds is { Count: > 0 }
                        && (request.Layout is null or DiagramLayoutMode.Manual)
                    )
                    {
                        var contained = workingShapes
                            .Where(s =>
                                frameInput.ContainShapeIds.Contains(s.Id, StringComparer.Ordinal)
                            )
                            .ToList();
                        if (contained.Count > 0)
                        {
                            var (minX, minY, maxX, maxY) = DiagramLayoutEngine.ComputeBounds(
                                contained
                            );
                            x = Math.Round(minX - 48);
                            y = Math.Round(minY - 64);
                            width = Math.Max(width, Math.Round(maxX - minX + 96));
                            height = Math.Max(height, Math.Round(maxY - minY + 112));
                        }
                        else
                        {
                            (x, y) = GetNextFramePosition(workingShapes);
                        }
                    }
                    else
                    {
                        (x, y) = GetNextFramePosition(workingShapes);
                        if (frameInput.X.HasValue)
                        {
                            x = Math.Round(frameInput.X.Value);
                        }
                        if (frameInput.Y.HasValue)
                        {
                            y = Math.Round(frameInput.Y.Value);
                        }
                    }

                    var frameCount = workingShapes.Count(s => s.Type == "frame");
                    var title = string.IsNullOrWhiteSpace(frameInput.Title)
                        ? $"Frame {frameCount + 1}"
                        : frameInput.Title.Trim();

                    workingShapes.Add(
                        new CanvasShapeDto(
                            Id: id,
                            Type: "frame",
                            X: x,
                            Y: y,
                            Width: width,
                            Height: height,
                            FillColor: "transparent",
                            StrokeColor: DiagramCatalog.DefaultFrameStroke,
                            StrokeWidth: 2,
                            Text: title,
                            ZIndex: 0
                        )
                    );
                }

                if (frameInput.ContainShapeIds is { Count: > 0 })
                {
                    foreach (var sid in frameInput.ContainShapeIds)
                    {
                        if (!string.IsNullOrWhiteSpace(sid))
                        {
                            explicitFrameAssignments[sid.Trim()] = id;
                        }
                    }
                }

                upsertedShapeIds.Add(id);
            }
        }

        // 2. Upsert Shapes
        if (request.UpsertShapes is { Count: > 0 })
        {
            foreach (var shapeInput in request.UpsertShapes)
            {
                var id = string.IsNullOrWhiteSpace(shapeInput.Id)
                    ? GenerateId("shape")
                    : shapeInput.Id.Trim();
                var idx = workingShapes.FindIndex(s => s.Id == id);
                var existing = idx >= 0 ? workingShapes[idx] : null;

                if (isViewerParticipant)
                {
                    if (existing is not null)
                    {
                        if (
                            existing.Type != "sticky-note"
                            || !string.Equals(
                                existing.AuthorName,
                                actorUsername,
                                StringComparison.OrdinalIgnoreCase
                            )
                        )
                        {
                            throw new ForbiddenException(
                                "Viewers participating in Think Mode can only edit their own sticky notes."
                            );
                        }
                    }
                    else if (string.IsNullOrWhiteSpace(shapeInput.Type))
                    {
                        throw new ForbiddenException(
                            "Viewers participating in Think Mode must specify type 'sticky-note'."
                        );
                    }
                }

                CanvasShapeDto? targetFrame = null;
                if (!string.IsNullOrWhiteSpace(shapeInput.FrameId))
                {
                    var fid = shapeInput.FrameId.Trim();
                    targetFrame = workingShapes.FirstOrDefault(s =>
                        s.Id == fid && s.Type == "frame"
                    );
                    if (targetFrame is null)
                    {
                        throw new NotFoundException($"Frame '{fid}' was not found.");
                    }
                    explicitFrameAssignments[id] = fid;
                }

                if (existing is not null)
                {
                    var catalogItem = !string.IsNullOrWhiteSpace(shapeInput.Type)
                        ? DiagramCatalog.ResolveShapeType(shapeInput.Type)
                        : DiagramCatalog.ResolveShapeType(existing.Type);

                    var (fillColor, strokeColor, strokeWidth) = ResolveColorsForUpdate(
                        existing,
                        catalogItem.Type,
                        shapeInput
                    );

                    var hasTextOrUmlChange =
                        shapeInput.Text is not null
                        || shapeInput.UmlClass is not null
                        || shapeInput.UmlInterface is not null
                        || shapeInput.Type is not null;

                    var fontSize = shapeInput.FontSize ?? existing.FontSize;
                    string? nextText = existing.Text;
                    var nextWidth = shapeInput.Width.HasValue
                        ? Math.Max(DiagramCatalog.MinShapeWidth, Math.Round(shapeInput.Width.Value))
                        : existing.Width;
                    var nextHeight = shapeInput.Height.HasValue
                        ? Math.Max(
                            DiagramCatalog.MinShapeHeight,
                            Math.Round(shapeInput.Height.Value)
                        )
                        : existing.Height;

                    if (
                        hasTextOrUmlChange
                        || shapeInput.Width.HasValue
                        || shapeInput.Height.HasValue
                    )
                    {
                        var (formattedText, autoW, autoH) =
                            DiagramCatalog.FormatShapeTextAndDimensions(
                                catalogItem,
                                shapeInput.Text ?? existing.Text,
                                shapeInput.UmlClass,
                                shapeInput.UmlInterface,
                                shapeInput.Width ?? existing.Width,
                                shapeInput.Height,
                                fontSize
                            );
                        nextText = formattedText;
                        nextWidth = shapeInput.Width.HasValue ? Math.Round(autoW) : existing.Width;
                        if (shapeInput.Height.HasValue)
                        {
                            nextHeight = Math.Round(autoH);
                        }
                        else if (
                            catalogItem.Type is "uml-class" or "uml-interface"
                            && hasTextOrUmlChange
                        )
                        {
                            nextHeight = Math.Max(existing.Height, Math.Round(autoH));
                        }
                    }

                    var nextX = shapeInput.X.HasValue ? Math.Round(shapeInput.X.Value) : existing.X;
                    var nextY = shapeInput.Y.HasValue ? Math.Round(shapeInput.Y.Value) : existing.Y;
                    if (
                        targetFrame is not null
                        && !shapeInput.X.HasValue
                        && !shapeInput.Y.HasValue
                        && (request.Layout is null or DiagramLayoutMode.Manual)
                    )
                    {
                        var cx = existing.X + nextWidth / 2.0;
                        var cy = existing.Y + nextHeight / 2.0;
                        var alreadyInside =
                            cx >= targetFrame.X
                            && cx <= targetFrame.X + targetFrame.Width
                            && cy >= targetFrame.Y
                            && cy <= targetFrame.Y + targetFrame.Height;
                        if (!alreadyInside)
                        {
                            (nextX, nextY) = GetNextShapePosition(
                                workingShapes,
                                targetFrame,
                                nextWidth,
                                nextHeight
                            );
                        }
                    }

                    var updated = existing with
                    {
                        Type = catalogItem.Type,
                        X = nextX,
                        Y = nextY,
                        Width = nextWidth,
                        Height = nextHeight,
                        FillColor = fillColor,
                        StrokeColor = strokeColor,
                        StrokeWidth = strokeWidth,
                        Text = nextText,
                        TextAlign = shapeInput.TextAlign is not null
                            ? DiagramCatalog.ResolveTextAlign(shapeInput.TextAlign)
                            : existing.TextAlign,
                        VerticalAlign = shapeInput.VerticalAlign is not null
                            ? DiagramCatalog.ResolveVerticalAlign(shapeInput.VerticalAlign)
                            : existing.VerticalAlign,
                        FontSize = fontSize,
                        IsBold = shapeInput.IsBold ?? existing.IsBold,
                        IsItalic = shapeInput.IsItalic ?? existing.IsItalic,
                        IsUnderline = shapeInput.IsUnderline ?? existing.IsUnderline,
                        AuthorName = shapeInput.AuthorName ?? existing.AuthorName,
                        ShowAuthor = shapeInput.ShowAuthor ?? existing.ShowAuthor,
                        ZIndex =
                            shapeInput.ZIndex
                            ?? (catalogItem.Type == "frame" ? 0 : existing.ZIndex),
                        Locked = shapeInput.Locked ?? existing.Locked,
                        GroupId = shapeInput.GroupId ?? existing.GroupId,
                    };

                    workingShapes[idx] = updated;
                }
                else
                {
                    var catalogItem = DiagramCatalog.ResolveShapeType(shapeInput.Type);
                    var (fillColor, strokeColor, strokeWidth) = ResolveColorsForCreate(
                        catalogItem.Type,
                        shapeInput
                    );

                    var (formattedText, width, height) =
                        DiagramCatalog.FormatShapeTextAndDimensions(
                            catalogItem,
                            shapeInput.Text,
                            shapeInput.UmlClass,
                            shapeInput.UmlInterface,
                            shapeInput.Width,
                            shapeInput.Height,
                            shapeInput.FontSize
                        );

                    double x;
                    double y;
                    if (shapeInput.X.HasValue && shapeInput.Y.HasValue)
                    {
                        x = Math.Round(shapeInput.X.Value);
                        y = Math.Round(shapeInput.Y.Value);
                    }
                    else
                    {
                        (x, y) = GetNextShapePosition(workingShapes, targetFrame, width, height);
                        if (shapeInput.X.HasValue)
                        {
                            x = Math.Round(shapeInput.X.Value);
                        }
                        if (shapeInput.Y.HasValue)
                        {
                            y = Math.Round(shapeInput.Y.Value);
                        }
                    }

                    var isSticky = catalogItem.Type == "sticky-note";
                    var zIndex = shapeInput.ZIndex ?? (catalogItem.Type == "frame" ? 0 : ++maxZ);

                    if (
                        catalogItem.Type != "frame"
                        && string.IsNullOrWhiteSpace(shapeInput.FrameId)
                        && !shapeInput.X.HasValue
                        && !shapeInput.Y.HasValue
                    )
                    {
                        excludeFromImplicitFrameMembership.Add(id);
                    }

                    workingShapes.Add(
                        new CanvasShapeDto(
                            Id: id,
                            Type: catalogItem.Type,
                            X: x,
                            Y: y,
                            Width: width,
                            Height: height,
                            FillColor: fillColor,
                            StrokeColor: strokeColor,
                            StrokeWidth: strokeWidth,
                            Text: formattedText,
                            TextAlign: shapeInput.TextAlign is not null
                                ? DiagramCatalog.ResolveTextAlign(shapeInput.TextAlign)
                                : null,
                            VerticalAlign: shapeInput.VerticalAlign is not null
                                ? DiagramCatalog.ResolveVerticalAlign(shapeInput.VerticalAlign)
                                : "middle",
                            FontSize: shapeInput.FontSize,
                            IsBold: shapeInput.IsBold,
                            IsItalic: shapeInput.IsItalic,
                            IsUnderline: shapeInput.IsUnderline,
                            AuthorName: shapeInput.AuthorName ?? (isSticky ? actorUsername : null),
                            ShowAuthor: shapeInput.ShowAuthor ?? (isSticky ? true : null),
                            ZIndex: zIndex,
                            Locked: shapeInput.Locked,
                            GroupId: shapeInput.GroupId
                        )
                    );
                }

                upsertedShapeIds.Add(id);
            }
        }

        // Apply layout BEFORE resolving connection anchors when auto-layout is active,
        // or run layout after connections are added so edges guide topological ranking!
        var shapeMap = workingShapes.ToDictionary(s => s.Id, StringComparer.Ordinal);

        // 3. Upsert Connections
        if (request.UpsertConnections is { Count: > 0 })
        {
            foreach (var connInput in request.UpsertConnections)
            {
                var id = string.IsNullOrWhiteSpace(connInput.Id)
                    ? GenerateId("conn")
                    : connInput.Id.Trim();
                var idx = workingConnections.FindIndex(c => c.Id == id);
                var existing = idx >= 0 ? workingConnections[idx] : null;

                var sourceShapeId = !string.IsNullOrWhiteSpace(connInput.SourceShapeId)
                    ? connInput.SourceShapeId.Trim()
                    : existing?.SourceShapeId ?? string.Empty;

                if (!shapeMap.TryGetValue(sourceShapeId, out var sourceShape))
                {
                    throw new NotFoundException(
                        $"Connection '{id}' references missing source shape '{sourceShapeId}'."
                    );
                }

                var targetShapeId = connInput.TargetShapeId is not null
                    ? (
                        string.IsNullOrWhiteSpace(connInput.TargetShapeId)
                            ? null
                            : connInput.TargetShapeId.Trim()
                    )
                    : existing?.TargetShapeId;
                var targetPoint = connInput.TargetPoint ?? existing?.TargetPoint;

                CanvasShapeDto? targetShape = null;
                if (!string.IsNullOrWhiteSpace(targetShapeId))
                {
                    if (!shapeMap.TryGetValue(targetShapeId, out targetShape))
                    {
                        throw new NotFoundException(
                            $"Connection '{id}' references missing target shape '{targetShapeId}'."
                        );
                    }
                }
                else if (targetPoint is null)
                {
                    throw new DomainValidationException(
                        $"Connection '{id}' must specify either targetShapeId or targetPoint.",
                        "Invalid connection"
                    );
                }

                string sourceAnchor;
                string? targetAnchor;
                if (targetShape is not null)
                {
                    (sourceAnchor, targetAnchor) = DiagramCatalog.ResolveSmartAnchors(
                        sourceShape,
                        targetShape,
                        connInput.SourceAnchor ?? existing?.SourceAnchor,
                        connInput.TargetAnchor ?? existing?.TargetAnchor
                    );
                }
                else
                {
                    sourceAnchor =
                        !string.IsNullOrWhiteSpace(connInput.SourceAnchor)
                        && !string.Equals(
                            connInput.SourceAnchor.Trim(),
                            "auto",
                            StringComparison.OrdinalIgnoreCase
                        )
                            ? DiagramCatalog.ValidateExplicitAnchor(connInput.SourceAnchor)
                            : (existing?.SourceAnchor ?? "right");
                    targetAnchor = null;
                }

                var routing = !string.IsNullOrWhiteSpace(connInput.Routing)
                    ? DiagramCatalog.ResolveRouting(connInput.Routing)
                    : (existing?.Routing ?? "orthogonal");
                var pattern = !string.IsNullOrWhiteSpace(connInput.Pattern)
                    ? DiagramCatalog.ResolvePattern(connInput.Pattern)
                    : (existing?.Pattern ?? "solid");
                var endMarker = !string.IsNullOrWhiteSpace(connInput.EndMarker)
                    ? DiagramCatalog.ResolveMarker(connInput.EndMarker, "arrow")
                    : (existing?.EndMarker ?? "arrow");
                var startMarker = !string.IsNullOrWhiteSpace(connInput.StartMarker)
                    ? DiagramCatalog.ResolveMarker(connInput.StartMarker, "none")
                    : existing?.StartMarker;

                var strokeColor = existing?.StrokeColor ?? DiagramCatalog.DefaultShapeStroke;
                if (!string.IsNullOrWhiteSpace(connInput.StrokeColor))
                {
                    strokeColor = connInput.StrokeColor.Trim();
                }
                else if (!string.IsNullOrWhiteSpace(connInput.Color))
                {
                    strokeColor = DiagramCatalog.ResolveColorPreset(connInput.Color).StrokeCssVar;
                }

                var waypoints = connInput.Waypoints ?? existing?.Waypoints;
                if (connInput.Waypoints is { Count: > 0 })
                {
                    preserveWaypointsConnIds.Add(id);
                }

                var nextConn = new CanvasConnectionDto(
                    Id: id,
                    SourceShapeId: sourceShapeId,
                    SourceAnchor: sourceAnchor,
                    TargetShapeId: targetShapeId,
                    TargetAnchor: targetAnchor,
                    TargetPoint: targetPoint,
                    Routing: routing,
                    StrokeColor: strokeColor,
                    StrokeWidth: connInput.StrokeWidth ?? existing?.StrokeWidth ?? 2,
                    Pattern: pattern,
                    EndMarker: endMarker,
                    StartMarker: startMarker,
                    Text: connInput.Text ?? existing?.Text,
                    Waypoints: waypoints
                );

                if (idx >= 0)
                {
                    workingConnections[idx] = nextConn;
                }
                else
                {
                    workingConnections.Add(nextConn);
                }

                upsertedConnectionIds.Add(id);
            }
        }

        // 4. Apply Auto-Layout if requested
        if (request.Layout is DiagramLayoutMode layout && layout != DiagramLayoutMode.Manual)
        {
            var (laidOutShapes, laidOutConnections) = DiagramLayoutEngine.ApplyLayout(
                workingShapes,
                workingConnections,
                layout,
                request.LayoutFrameId,
                explicitFrameAssignments,
                autoSizedFrameIds,
                request.HorizontalSpacing,
                request.VerticalSpacing,
                recomputeAnchors: true,
                preserveWaypointsConnectionIds: preserveWaypointsConnIds,
                excludeFromImplicitFrameMembership: excludeFromImplicitFrameMembership
            );
            return (laidOutShapes, laidOutConnections);
        }

        return (workingShapes, workingConnections);
    }

    private static (string Fill, string Stroke, double StrokeWidth) ResolveColorsForCreate(
        string canonicalType,
        DiagramShapeInput input
    )
    {
        var strokeWidth = input.StrokeWidth ?? (canonicalType == "text-block" ? 0 : 2);
        string fill;
        string stroke;

        if (!string.IsNullOrWhiteSpace(input.Color))
        {
            var preset = DiagramCatalog.ResolveColorPreset(input.Color);
            fill = preset.FillCssVar;
            stroke = preset.StrokeCssVar;
        }
        else if (canonicalType == "text-block")
        {
            fill = "transparent";
            stroke = "transparent";
        }
        else if (canonicalType is "sticky-note" or "sticky-pad")
        {
            fill = "var(--canvas-color-amber-fill)";
            stroke = "var(--canvas-color-amber-stroke)";
        }
        else if (canonicalType == "frame")
        {
            fill = "transparent";
            stroke = DiagramCatalog.DefaultFrameStroke;
        }
        else
        {
            fill = DiagramCatalog.DefaultShapeFill;
            stroke = DiagramCatalog.DefaultShapeStroke;
        }

        if (!string.IsNullOrWhiteSpace(input.FillColor))
        {
            fill = input.FillColor.Trim();
        }
        if (!string.IsNullOrWhiteSpace(input.StrokeColor))
        {
            stroke = input.StrokeColor.Trim();
        }

        return (fill, stroke, strokeWidth);
    }

    private static (string Fill, string Stroke, double StrokeWidth) ResolveColorsForUpdate(
        CanvasShapeDto existing,
        string canonicalType,
        DiagramShapeInput input
    )
    {
        var fill = existing.FillColor;
        var stroke = existing.StrokeColor;
        var strokeWidth = input.StrokeWidth ?? existing.StrokeWidth;

        if (!string.IsNullOrWhiteSpace(input.Color))
        {
            var preset = DiagramCatalog.ResolveColorPreset(input.Color);
            fill = preset.FillCssVar;
            stroke = preset.StrokeCssVar;
            if (canonicalType == "text-block" && input.StrokeWidth is null && strokeWidth <= 0)
            {
                strokeWidth = 0;
            }
        }

        if (!string.IsNullOrWhiteSpace(input.FillColor))
        {
            fill = input.FillColor.Trim();
        }
        if (!string.IsNullOrWhiteSpace(input.StrokeColor))
        {
            stroke = input.StrokeColor.Trim();
        }

        return (fill, stroke, strokeWidth);
    }

    private static (double X, double Y) GetNextFramePosition(IReadOnlyList<CanvasShapeDto> shapes)
    {
        var existingFrames = shapes.Where(s => s.Type == "frame").ToList();
        if (existingFrames.Count == 0)
        {
            return (100, 100);
        }

        var maxRight = existingFrames.Max(f => f.X + f.Width);
        var minY = existingFrames.Min(f => f.Y);
        return (Math.Round(maxRight + 120), Math.Round(minY));
    }

    private static (double X, double Y) GetNextShapePosition(
        IReadOnlyList<CanvasShapeDto> shapes,
        CanvasShapeDto? targetFrame,
        double width,
        double height
    )
    {
        if (targetFrame is not null)
        {
            var inside = shapes
                .Where(s =>
                    s.Type != "frame"
                    && s.X + s.Width / 2.0 >= targetFrame.X
                    && s.X + s.Width / 2.0 <= targetFrame.X + targetFrame.Width
                    && s.Y + s.Height / 2.0 >= targetFrame.Y
                    && s.Y + s.Height / 2.0 <= targetFrame.Y + targetFrame.Height
                )
                .ToList();

            if (inside.Count == 0)
            {
                return (Math.Round(targetFrame.X + 48), Math.Round(targetFrame.Y + 64));
            }

            var last = inside[^1];
            var candidateX = last.X + last.Width + 60;
            if (candidateX + width <= targetFrame.X + targetFrame.Width - 24)
            {
                return (Math.Round(candidateX), Math.Round(last.Y));
            }

            var maxBottom = inside.Max(s => s.Y + s.Height);
            return (Math.Round(targetFrame.X + 48), Math.Round(maxBottom + 60));
        }

        var nonFrames = shapes.Where(s => s.Type != "frame").ToList();
        var maxFrameRight = shapes
            .Where(s => s.Type == "frame")
            .Select(f => f.X + f.Width)
            .DefaultIfEmpty(20)
            .Max();
        if (nonFrames.Count == 0)
        {
            return (Math.Round(Math.Max(100, maxFrameRight + 80)), 100);
        }

        var lastNonFrame = nonFrames[^1];
        return (
            Math.Round(Math.Max(lastNonFrame.X + lastNonFrame.Width + 80, maxFrameRight + 80)),
            Math.Round(lastNonFrame.Y)
        );
    }

    private static McpDiagramOverviewDto BuildDiagramOverview(
        CanvasDiagramDataDto diagram,
        string? frameId,
        string? searchText
    )
    {
        var shapes = diagram.Shapes;
        var connections = diagram.Connections;
        var fullShapeLookup = shapes.ToDictionary(s => s.Id, StringComparer.Ordinal);

        if (!string.IsNullOrWhiteSpace(frameId))
        {
            var fid = frameId.Trim();
            var frame = shapes.FirstOrDefault(s => s.Id == fid && s.Type == "frame");
            if (frame is null)
            {
                throw new NotFoundException($"Frame '{fid}' was not found.");
            }

            shapes = shapes
                .Where(s =>
                    s.Id == frame.Id
                    || (
                        s.X + s.Width / 2.0 >= frame.X
                        && s.X + s.Width / 2.0 <= frame.X + frame.Width
                        && s.Y + s.Height / 2.0 >= frame.Y
                        && s.Y + s.Height / 2.0 <= frame.Y + frame.Height
                    )
                )
                .ToList();

            var allowedIds = shapes.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
            connections = connections
                .Where(c =>
                    allowedIds.Contains(c.SourceShapeId)
                    || (c.TargetShapeId is not null && allowedIds.Contains(c.TargetShapeId))
                )
                .ToList();
        }

        if (!string.IsNullOrWhiteSpace(searchText))
        {
            var term = searchText.Trim();
            var matchingShapes = shapes
                .Where(s =>
                    s.Id.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || s.Type.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || (
                        s.Text is not null
                        && s.Text.Contains(term, StringComparison.OrdinalIgnoreCase)
                    )
                    || (
                        s.AuthorName is not null
                        && s.AuthorName.Contains(term, StringComparison.OrdinalIgnoreCase)
                    )
                )
                .ToList();
            var matchShapeIds = matchingShapes.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);

            connections = connections
                .Where(c =>
                    c.Id.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || (
                        c.Text is not null
                        && c.Text.Contains(term, StringComparison.OrdinalIgnoreCase)
                    )
                    || matchShapeIds.Contains(c.SourceShapeId)
                    || (c.TargetShapeId is not null && matchShapeIds.Contains(c.TargetShapeId))
                )
                .ToList();
            shapes = matchingShapes;
        }

        var report = DiagramGeometryAnalyzer.Analyze(shapes, connections, fullShapeLookup);

        return new McpDiagramOverviewDto(
            ShapeCount: shapes.Count,
            FrameCount: shapes.Count(s => s.Type == "frame"),
            ConnectionCount: connections.Count,
            Bounds: report.Bounds,
            Shapes: shapes,
            Connections: connections,
            ShapeBounds: report.ShapeBounds,
            ConnectionRoutes: report.ConnectionRoutes,
            Diagnostics: report.Diagnostics
        );
    }

    private static McpBoardDetailDto ToMcpBoardDetail(
        BoardDetailDto board,
        McpDiagramOverviewDto? diagram
    ) =>
        new(
            Id: board.Id,
            Name: board.Name,
            Description: board.Description,
            OwnerId: board.OwnerId,
            OwnerUsername: board.OwnerUsername,
            UserRole: board.UserRole,
            BackgroundType: board.BackgroundType,
            BackgroundColor: board.BackgroundColor,
            BackgroundOpacity: board.BackgroundOpacity,
            Mode: board.Mode,
            ThinkModeConfig: ParseThinkModeConfig(board.ThinkModeConfigJson),
            BoardPath: $"/board/{board.Id}",
            CreatedAt: board.CreatedAt,
            ModifiedAt: board.ModifiedAt,
            Members: board.Members,
            Diagram: diagram
        );

    private static ThinkModeConfigDto? ParseThinkModeConfig(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<ThinkModeConfigDto>(json, ThinkModeJsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static BoardRole? ResolveBoardRole(Board board, BoardMember? member, User user)
    {
        if (board.OwnerId == user.Id)
        {
            return BoardRole.Owner;
        }

        if (member is not null)
        {
            return member.Role;
        }

        return null;
    }

    private static bool IsViewerParticipationEnabled(string? thinkModeConfigJson)
    {
        var config = ParseThinkModeConfig(thinkModeConfigJson);
        return config?.ViewerParticipation == true;
    }

    private static string GenerateId(string prefix) => $"{prefix}_{Guid.NewGuid():N}"[..15];
}
