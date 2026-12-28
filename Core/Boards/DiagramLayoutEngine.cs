using App.Core.Exceptions;

namespace App.Core.Boards;

public static class DiagramLayoutEngine
{
    private const double FramePaddingX = 48;
    private const double FramePaddingTop = 64;
    private const double FramePaddingBottom = 48;
    private const double FrameGap = 120;
    private const double OriginX = 100;
    private const double OriginY = 100;

    public static (
        IReadOnlyList<CanvasShapeDto> Shapes,
        IReadOnlyList<CanvasConnectionDto> Connections
    ) ApplyLayout(
        IReadOnlyList<CanvasShapeDto> shapes,
        IReadOnlyList<CanvasConnectionDto> connections,
        DiagramLayoutMode layoutMode,
        string? frameId = null,
        IReadOnlyDictionary<string, string>? explicitFrameAssignments = null,
        IReadOnlySet<string>? autoSizedFrameIds = null,
        double horizontalSpacing = 80,
        double verticalSpacing = 80,
        bool recomputeAnchors = true,
        IReadOnlySet<string>? preserveWaypointsConnectionIds = null,
        IReadOnlySet<string>? excludeFromImplicitFrameMembership = null
    )
    {
        if (shapes.Count == 0)
        {
            if (!string.IsNullOrWhiteSpace(frameId))
            {
                throw new NotFoundException($"Frame '{frameId}' was not found.");
            }
            return (shapes, connections);
        }

        var hSpacing = Math.Clamp(horizontalSpacing, 20, 600);
        var vSpacing = Math.Clamp(verticalSpacing, 20, 600);

        var workingShapes = shapes.Select(s => NormalizeZIndex(s)).ToList();
        var frames = workingShapes.Where(s => s.Type == "frame").ToList();
        var frameIdSet = frames.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        var membership = ResolveFrameMembership(
            workingShapes,
            frames,
            explicitFrameAssignments,
            excludeFromImplicitFrameMembership
        );

        var movedShapeIds = new HashSet<string>(StringComparer.Ordinal);

        if (!string.IsNullOrWhiteSpace(frameId))
        {
            var targetFrameIndex = workingShapes.FindIndex(s =>
                s.Id == frameId && s.Type == "frame"
            );
            if (targetFrameIndex < 0)
            {
                throw new NotFoundException($"Frame '{frameId}' was not found.");
            }

            var targetFrame = workingShapes[targetFrameIndex];
            var children = workingShapes
                .Where(s =>
                    s.Type != "frame" && membership.TryGetValue(s.Id, out var fid) && fid == frameId
                )
                .ToList();

            if (children.Count > 0 && layoutMode != DiagramLayoutMode.Manual)
            {
                var laidOutChildren = LayoutSubset(
                    children,
                    connections,
                    layoutMode,
                    hSpacing,
                    vSpacing
                );
                var (minX, minY, maxX, maxY) = ComputeBounds(laidOutChildren);
                var contentW = maxX - minX;
                var contentH = maxY - minY;

                var offsetX = targetFrame.X + FramePaddingX - minX;
                var offsetY = targetFrame.Y + FramePaddingTop - minY;

                var positionedById = laidOutChildren.ToDictionary(
                    c => c.Id,
                    c => c with { X = Math.Round(c.X + offsetX), Y = Math.Round(c.Y + offsetY) },
                    StringComparer.Ordinal
                );

                for (var i = 0; i < workingShapes.Count; i++)
                {
                    if (positionedById.TryGetValue(workingShapes[i].Id, out var updated))
                    {
                        workingShapes[i] = updated;
                        movedShapeIds.Add(updated.Id);
                    }
                }

                var shouldShrink = autoSizedFrameIds?.Contains(targetFrame.Id) == true;
                var newWidth = shouldShrink
                    ? Math.Max(320, Math.Round(contentW + FramePaddingX * 2))
                    : Math.Max(targetFrame.Width, Math.Round(contentW + FramePaddingX * 2));
                var newHeight = shouldShrink
                    ? Math.Max(220, Math.Round(contentH + FramePaddingTop + FramePaddingBottom))
                    : Math.Max(
                        targetFrame.Height,
                        Math.Round(contentH + FramePaddingTop + FramePaddingBottom)
                    );

                workingShapes[targetFrameIndex] = targetFrame with
                {
                    Width = newWidth,
                    Height = newHeight,
                };
            }
            else
            {
                foreach (var child in children)
                {
                    movedShapeIds.Add(child.Id);
                }
            }
        }
        else if (layoutMode != DiagramLayoutMode.Manual)
        {
            var nonFrames = workingShapes.Where(s => s.Type != "frame").ToList();
            var childrenByFrame = new Dictionary<string, List<CanvasShapeDto>>(
                StringComparer.Ordinal
            );
            foreach (var f in frames)
            {
                childrenByFrame[f.Id] = [];
            }

            var unassigned = new List<CanvasShapeDto>();
            foreach (var s in nonFrames)
            {
                if (
                    membership.TryGetValue(s.Id, out var fid)
                    && frameIdSet.Contains(fid)
                    && childrenByFrame.TryGetValue(fid, out var list)
                )
                {
                    list.Add(s);
                }
                else
                {
                    unassigned.Add(s);
                }
            }

            // 1. Lay out children inside each frame (normalized to local origin 0,0)
            var frameLocalChildren = new Dictionary<string, List<CanvasShapeDto>>(
                StringComparer.Ordinal
            );
            var sizedFrames = new List<CanvasShapeDto>(frames.Count);

            foreach (var f in frames)
            {
                var children = childrenByFrame[f.Id];
                if (children.Count == 0)
                {
                    frameLocalChildren[f.Id] = [];
                    sizedFrames.Add(f);
                    continue;
                }

                var laidOut = LayoutSubset(children, connections, layoutMode, hSpacing, vSpacing);
                var (minX, minY, maxX, maxY) = ComputeBounds(laidOut);
                var contentW = maxX - minX;
                var contentH = maxY - minY;

                var localOffsetX = FramePaddingX - minX;
                var localOffsetY = FramePaddingTop - minY;

                frameLocalChildren[f.Id] = laidOut
                    .Select(c =>
                        c with
                        {
                            X = Math.Round(c.X + localOffsetX),
                            Y = Math.Round(c.Y + localOffsetY),
                        }
                    )
                    .ToList();

                var shouldShrink = autoSizedFrameIds?.Contains(f.Id) == true;
                var targetW = shouldShrink
                    ? Math.Max(320, Math.Round(contentW + FramePaddingX * 2))
                    : Math.Max(f.Width, Math.Round(contentW + FramePaddingX * 2));
                var targetH = shouldShrink
                    ? Math.Max(220, Math.Round(contentH + FramePaddingTop + FramePaddingBottom))
                    : Math.Max(
                        f.Height,
                        Math.Round(contentH + FramePaddingTop + FramePaddingBottom)
                    );

                sizedFrames.Add(f with { Width = targetW, Height = targetH });
            }

            // 2. Arrange frames using inter-frame connections as edges
            var frameConnections = BuildInterFrameConnections(sizedFrames, connections, membership);
            var positionedFrames =
                sizedFrames.Count > 0
                    ? LayoutSubset(sizedFrames, frameConnections, layoutMode, FrameGap, FrameGap)
                    : [];

            var finalShapesById = new Dictionary<string, CanvasShapeDto>(StringComparer.Ordinal);
            double cursorX = OriginX;
            double cursorY = OriginY;

            if (positionedFrames.Count > 0)
            {
                var (fMinX, fMinY, _, _) = ComputeBounds(positionedFrames);
                var shiftX = OriginX - fMinX;
                var shiftY = OriginY - fMinY;

                foreach (var pf in positionedFrames)
                {
                    var placedFrame = pf with
                    {
                        X = Math.Round(pf.X + shiftX),
                        Y = Math.Round(pf.Y + shiftY),
                        ZIndex = 0,
                    };
                    finalShapesById[placedFrame.Id] = placedFrame;
                    movedShapeIds.Add(placedFrame.Id);

                    if (frameLocalChildren.TryGetValue(placedFrame.Id, out var localChildren))
                    {
                        foreach (var lc in localChildren)
                        {
                            var placedChild = lc with
                            {
                                X = Math.Round(placedFrame.X + lc.X),
                                Y = Math.Round(placedFrame.Y + lc.Y),
                            };
                            finalShapesById[placedChild.Id] = placedChild;
                            movedShapeIds.Add(placedChild.Id);
                        }
                    }
                }

                var (placedMinX, placedMinY, placedMaxX, placedMaxY) = ComputeBounds(
                    positionedFrames.Select(pf => finalShapesById[pf.Id]).ToList()
                );

                if (layoutMode == DiagramLayoutMode.LeftToRight)
                {
                    cursorX = placedMaxX + FrameGap;
                    cursorY = placedMinY;
                }
                else
                {
                    cursorX = placedMinX;
                    cursorY = placedMaxY + FrameGap;
                }
            }

            // 3. Arrange unassigned shapes
            if (unassigned.Count > 0)
            {
                var laidOutFree = LayoutSubset(
                    unassigned,
                    connections,
                    layoutMode,
                    hSpacing,
                    vSpacing
                );
                var (uMinX, uMinY, _, _) = ComputeBounds(laidOutFree);
                var shiftX = cursorX - uMinX;
                var shiftY = cursorY - uMinY;

                foreach (var fs in laidOutFree)
                {
                    var placed = fs with
                    {
                        X = Math.Round(fs.X + shiftX),
                        Y = Math.Round(fs.Y + shiftY),
                    };
                    finalShapesById[placed.Id] = placed;
                    movedShapeIds.Add(placed.Id);
                }
            }

            for (var i = 0; i < workingShapes.Count; i++)
            {
                if (finalShapesById.TryGetValue(workingShapes[i].Id, out var updated))
                {
                    workingShapes[i] = updated;
                }
            }
        }
        else
        {
            // Manual layout: still mark all shapes as eligible if caller requested anchor recomputation
            foreach (var s in workingShapes)
            {
                movedShapeIds.Add(s.Id);
            }
        }

        // Assign stable z-index ordering (frames = 0, others >= 1)
        var nextZ = 1;
        for (var i = 0; i < workingShapes.Count; i++)
        {
            if (workingShapes[i].Type == "frame")
            {
                workingShapes[i] = workingShapes[i] with { ZIndex = 0 };
            }
            else
            {
                var z = workingShapes[i].ZIndex > 0 ? workingShapes[i].ZIndex : nextZ;
                workingShapes[i] = workingShapes[i] with { ZIndex = z };
                nextZ = Math.Max(nextZ, z + 1);
            }
        }

        var updatedConnections = RecomputeConnectionAnchors(
            workingShapes,
            connections,
            layoutMode,
            recomputeAnchors ? movedShapeIds : null,
            preserveWaypointsConnectionIds
        );

        if (recomputeAnchors && updatedConnections.Count > 1)
        {
            updatedConnections = SeparateOverlappingOrthogonalTrunks(
                workingShapes,
                updatedConnections,
                preserveWaypointsConnectionIds
            );
        }

        return (workingShapes, updatedConnections);
    }

    private static IReadOnlyList<CanvasConnectionDto> SeparateOverlappingOrthogonalTrunks(
        IReadOnlyList<CanvasShapeDto> shapes,
        IReadOnlyList<CanvasConnectionDto> connections,
        IReadOnlySet<string>? preserveWaypointsConnectionIds
    )
    {
        var shapeMap = shapes.ToDictionary(s => s.Id, StringComparer.Ordinal);
        var updated = connections.ToArray();

        const double stub = 20.0;
        const double tolerance = 4.0;

        var oppositeVerticalCandidates =
            new List<(
                int Index,
                CanvasPointDto Start,
                CanvasPointDto End,
                double MidY,
                double MinX,
                double MaxX,
                double ChMinY,
                double ChMaxY
            )>();
        var oppositeHorizontalCandidates =
            new List<(
                int Index,
                CanvasPointDto Start,
                CanvasPointDto End,
                double MidX,
                double MinY,
                double MaxY,
                double ChMinX,
                double ChMaxX
            )>();
        var directHorizontalCandidates =
            new List<(
                int Index,
                CanvasPointDto Start,
                CanvasPointDto End,
                double Y,
                double MinX,
                double MaxX
            )>();
        var directVerticalCandidates =
            new List<(
                int Index,
                CanvasPointDto Start,
                CanvasPointDto End,
                double X,
                double MinY,
                double MaxY
            )>();
        var sameAnchorCandidates =
            new List<(
                int Index,
                string Anchor,
                CanvasPointDto Start,
                CanvasPointDto End,
                double LaneCoord,
                double SpanMin,
                double SpanMax
            )>();

        var distributedPorts = DiagramGeometryAnalyzer.ComputeDistributedAnchorPoints(
            updated,
            shapeMap
        );

        for (var i = 0; i < updated.Length; i++)
        {
            var conn = updated[i];
            if (
                conn.Routing != "orthogonal"
                || string.IsNullOrWhiteSpace(conn.TargetShapeId)
                || string.IsNullOrWhiteSpace(conn.TargetAnchor)
                || conn.SourceShapeId == conn.TargetShapeId
                || (conn.Waypoints is { Count: > 0 })
                || preserveWaypointsConnectionIds?.Contains(conn.Id) == true
                || !shapeMap.TryGetValue(conn.SourceShapeId, out var src)
                || !shapeMap.TryGetValue(conn.TargetShapeId, out var dst)
            )
            {
                continue;
            }

            var hasDistributed = distributedPorts.TryGetValue(conn.Id, out var distEntry);
            var start = hasDistributed
                ? distEntry.Start
                : DiagramGeometryAnalyzer.GetShapeAnchorPoint(src, conn.SourceAnchor);
            var end =
                hasDistributed && distEntry.End is not null
                    ? distEntry.End
                    : DiagramGeometryAnalyzer.GetShapeAnchorPoint(dst, conn.TargetAnchor);

            if (conn.SourceAnchor == conn.TargetAnchor)
            {
                var laneCoord = conn.SourceAnchor switch
                {
                    "bottom" => Math.Max(start.Y, end.Y) + stub,
                    "top" => Math.Min(start.Y, end.Y) - stub,
                    "left" => Math.Min(start.X, end.X) - stub,
                    _ => Math.Max(start.X, end.X) + stub,
                };
                var isHoriz = conn.SourceAnchor is "bottom" or "top";
                var spanMin = isHoriz ? Math.Min(start.X, end.X) : Math.Min(start.Y, end.Y);
                var spanMax = isHoriz ? Math.Max(start.X, end.X) : Math.Max(start.Y, end.Y);
                if (spanMax - spanMin > 4)
                {
                    sameAnchorCandidates.Add(
                        (i, conn.SourceAnchor, start, end, laneCoord, spanMin, spanMax)
                    );
                }
                continue;
            }

            if (
                (conn.SourceAnchor == "bottom" && conn.TargetAnchor == "top")
                || (conn.SourceAnchor == "top" && conn.TargetAnchor == "bottom")
            )
            {
                var minY = Math.Min(start.Y, end.Y);
                var maxY = Math.Max(start.Y, end.Y);
                var isOppositeForward =
                    (conn.SourceAnchor == "bottom" && end.Y >= start.Y + 2 * stub)
                    || (conn.SourceAnchor == "top" && start.Y >= end.Y + 2 * stub);

                if (Math.Abs(start.X - end.X) <= tolerance && maxY - minY >= 44)
                {
                    directVerticalCandidates.Add(
                        (i, start, end, (start.X + end.X) / 2.0, minY, maxY)
                    );
                }
                else if (isOppositeForward && Math.Abs(start.X - end.X) > tolerance)
                {
                    var midY = (start.Y + end.Y) / 2.0;
                    oppositeVerticalCandidates.Add(
                        (
                            i,
                            start,
                            end,
                            midY,
                            Math.Min(start.X, end.X),
                            Math.Max(start.X, end.X),
                            minY + stub,
                            maxY - stub
                        )
                    );
                }
            }
            else if (
                (conn.SourceAnchor == "right" && conn.TargetAnchor == "left")
                || (conn.SourceAnchor == "left" && conn.TargetAnchor == "right")
            )
            {
                var minX = Math.Min(start.X, end.X);
                var maxX = Math.Max(start.X, end.X);
                var isOppositeForward =
                    (conn.SourceAnchor == "right" && end.X >= start.X + 2 * stub)
                    || (conn.SourceAnchor == "left" && start.X >= end.X + 2 * stub);

                if (Math.Abs(start.Y - end.Y) <= tolerance && maxX - minX >= 44)
                {
                    directHorizontalCandidates.Add(
                        (i, start, end, (start.Y + end.Y) / 2.0, minX, maxX)
                    );
                }
                else if (isOppositeForward && Math.Abs(start.Y - end.Y) > tolerance)
                {
                    var midX = (start.X + end.X) / 2.0;
                    oppositeHorizontalCandidates.Add(
                        (
                            i,
                            start,
                            end,
                            midX,
                            Math.Min(start.Y, end.Y),
                            Math.Max(start.Y, end.Y),
                            minX + stub,
                            maxX - stub
                        )
                    );
                }
            }
        }

        // 1. Opposite vertical channels (horizontal middle trunks)
        foreach (
            var group in GroupOverlappingCandidates(
                oppositeVerticalCandidates,
                (a, b) =>
                    Math.Abs(a.MidY - b.MidY) <= tolerance
                    && Math.Min(a.MaxX, b.MaxX) - Math.Max(a.MinX, b.MinX) > tolerance
            )
        )
        {
            if (group.Count < 2)
            {
                continue;
            }

            var minAllowedY = group.Max(g => g.ChMinY);
            var maxAllowedY = group.Min(g => g.ChMaxY);
            if (maxAllowedY - minAllowedY < 6)
            {
                continue;
            }

            var ordered = group
                .OrderBy(g => Math.Min(g.Start.X, g.End.X))
                .ThenBy(g => g.MaxX - g.MinX)
                .ThenBy(g => updated[g.Index].Id, StringComparer.Ordinal)
                .ToList();

            var center = (minAllowedY + maxAllowedY) / 2.0;
            var step = Math.Min(16.0, (maxAllowedY - minAllowedY) / (ordered.Count - 1));
            var startLane = center - step * (ordered.Count - 1) / 2.0;

            for (var k = 0; k < ordered.Count; k++)
            {
                var item = ordered[k];
                var laneY = Math.Round(startLane + k * step);
                updated[item.Index] = updated[item.Index] with
                {
                    Waypoints =
                    [
                        new CanvasPointDto(Math.Round(item.Start.X, 2), laneY),
                        new CanvasPointDto(Math.Round(item.End.X, 2), laneY),
                    ],
                };
            }
        }

        // 2. Opposite horizontal channels (vertical middle trunks)
        foreach (
            var group in GroupOverlappingCandidates(
                oppositeHorizontalCandidates,
                (a, b) =>
                    Math.Abs(a.MidX - b.MidX) <= tolerance
                    && Math.Min(a.MaxY, b.MaxY) - Math.Max(a.MinY, b.MinY) > tolerance
            )
        )
        {
            if (group.Count < 2)
            {
                continue;
            }

            var minAllowedX = group.Max(g => g.ChMinX);
            var maxAllowedX = group.Min(g => g.ChMaxX);
            if (maxAllowedX - minAllowedX < 6)
            {
                continue;
            }

            var ordered = group
                .OrderBy(g => Math.Min(g.Start.Y, g.End.Y))
                .ThenBy(g => g.MaxY - g.MinY)
                .ThenBy(g => updated[g.Index].Id, StringComparer.Ordinal)
                .ToList();

            var center = (minAllowedX + maxAllowedX) / 2.0;
            var step = Math.Min(16.0, (maxAllowedX - minAllowedX) / (ordered.Count - 1));
            var startLane = center - step * (ordered.Count - 1) / 2.0;

            for (var k = 0; k < ordered.Count; k++)
            {
                var item = ordered[k];
                var laneX = Math.Round(startLane + k * step);
                updated[item.Index] = updated[item.Index] with
                {
                    Waypoints =
                    [
                        new CanvasPointDto(laneX, Math.Round(item.Start.Y, 2)),
                        new CanvasPointDto(laneX, Math.Round(item.End.Y, 2)),
                    ],
                };
            }
        }

        // 3a. Direct horizontal parallel lines (e.g. bidirectional a <-> b side by side)
        foreach (
            var group in GroupOverlappingCandidates(
                directHorizontalCandidates,
                (a, b) =>
                    Math.Abs(a.Y - b.Y) <= tolerance
                    && Math.Min(a.MaxX, b.MaxX) - Math.Max(a.MinX, b.MinX) > tolerance
            )
        )
        {
            if (group.Count < 2)
            {
                continue;
            }

            var ordered = group.OrderBy(g => updated[g.Index].Id, StringComparer.Ordinal).ToList();
            const double parallelStep = 28.0;

            for (var k = 0; k < ordered.Count; k++)
            {
                var item = ordered[k];
                var conn = updated[item.Index];
                var deltaY = (k - (ordered.Count - 1) / 2.0) * parallelStep;
                if (Math.Abs(deltaY) < 1)
                {
                    continue;
                }

                var laneY = Math.Round(item.Start.Y + deltaY);
                var pStartStub = DiagramGeometryAnalyzer.GetAnchorOffset(
                    item.Start,
                    conn.SourceAnchor,
                    stub
                );
                var pEndStub = DiagramGeometryAnalyzer.GetAnchorOffset(
                    item.End,
                    conn.TargetAnchor,
                    stub
                );
                updated[item.Index] = conn with
                {
                    Waypoints =
                    [
                        new CanvasPointDto(Math.Round(pStartStub.X), laneY),
                        new CanvasPointDto(Math.Round(pEndStub.X), laneY),
                    ],
                };
            }
        }

        // 3b. Direct vertical parallel lines (e.g. bidirectional a <-> b stacked vertically)
        foreach (
            var group in GroupOverlappingCandidates(
                directVerticalCandidates,
                (a, b) =>
                    Math.Abs(a.X - b.X) <= tolerance
                    && Math.Min(a.MaxY, b.MaxY) - Math.Max(a.MinY, b.MinY) > tolerance
            )
        )
        {
            if (group.Count < 2)
            {
                continue;
            }

            var ordered = group.OrderBy(g => updated[g.Index].Id, StringComparer.Ordinal).ToList();
            const double parallelStep = 28.0;

            for (var k = 0; k < ordered.Count; k++)
            {
                var item = ordered[k];
                var conn = updated[item.Index];
                var deltaX = (k - (ordered.Count - 1) / 2.0) * parallelStep;
                if (Math.Abs(deltaX) < 1)
                {
                    continue;
                }

                var laneX = Math.Round(item.Start.X + deltaX);
                var pStartStub = DiagramGeometryAnalyzer.GetAnchorOffset(
                    item.Start,
                    conn.SourceAnchor,
                    stub
                );
                var pEndStub = DiagramGeometryAnalyzer.GetAnchorOffset(
                    item.End,
                    conn.TargetAnchor,
                    stub
                );
                updated[item.Index] = conn with
                {
                    Waypoints =
                    [
                        new CanvasPointDto(laneX, Math.Round(pStartStub.Y)),
                        new CanvasPointDto(laneX, Math.Round(pEndStub.Y)),
                    ],
                };
            }
        }

        // 4. Same-anchor outer trunks (bottom->bottom, top->top, left->left, right->right)
        foreach (
            var group in GroupOverlappingCandidates(
                sameAnchorCandidates,
                (a, b) =>
                    a.Anchor == b.Anchor
                    && Math.Abs(a.LaneCoord - b.LaneCoord) <= tolerance
                    && Math.Min(a.SpanMax, b.SpanMax) - Math.Max(a.SpanMin, b.SpanMin) > tolerance
            )
        )
        {
            if (group.Count < 2)
            {
                continue;
            }

            var ordered = group
                .OrderBy(g => g.SpanMax - g.SpanMin)
                .ThenBy(g => updated[g.Index].Id, StringComparer.Ordinal)
                .ToList();

            for (var k = 1; k < ordered.Count; k++)
            {
                var item = ordered[k];
                var outward = k * 16.0;
                if (item.Anchor is "bottom" or "top")
                {
                    var laneY = Math.Round(
                        item.Anchor == "bottom"
                            ? item.LaneCoord + outward
                            : item.LaneCoord - outward
                    );
                    updated[item.Index] = updated[item.Index] with
                    {
                        Waypoints =
                        [
                            new CanvasPointDto(Math.Round(item.Start.X, 2), laneY),
                            new CanvasPointDto(Math.Round(item.End.X, 2), laneY),
                        ],
                    };
                }
                else
                {
                    var laneX = Math.Round(
                        item.Anchor == "right" ? item.LaneCoord + outward : item.LaneCoord - outward
                    );
                    updated[item.Index] = updated[item.Index] with
                    {
                        Waypoints =
                        [
                            new CanvasPointDto(laneX, Math.Round(item.Start.Y, 2)),
                            new CanvasPointDto(laneX, Math.Round(item.End.Y, 2)),
                        ],
                    };
                }
            }
        }

        return updated;
    }

    private static List<List<T>> GroupOverlappingCandidates<T>(
        IReadOnlyList<T> items,
        Func<T, T, bool> overlaps
    )
    {
        var groups = new List<List<T>>();
        var visited = new bool[items.Count];

        for (var i = 0; i < items.Count; i++)
        {
            if (visited[i])
            {
                continue;
            }

            visited[i] = true;
            var component = new List<T> { items[i] };
            var queue = new Queue<int>();
            queue.Enqueue(i);

            while (queue.Count > 0)
            {
                var curr = queue.Dequeue();
                for (var j = 0; j < items.Count; j++)
                {
                    if (!visited[j] && overlaps(items[curr], items[j]))
                    {
                        visited[j] = true;
                        component.Add(items[j]);
                        queue.Enqueue(j);
                    }
                }
            }

            groups.Add(component);
        }

        return groups;
    }

    private static CanvasShapeDto NormalizeZIndex(CanvasShapeDto shape) =>
        shape.Type == "frame"
            ? shape with
            {
                ZIndex = 0,
            }
            : (shape.ZIndex <= 0 ? shape with { ZIndex = 1 } : shape);

    private static Dictionary<string, string> ResolveFrameMembership(
        IReadOnlyList<CanvasShapeDto> shapes,
        IReadOnlyList<CanvasShapeDto> frames,
        IReadOnlyDictionary<string, string>? explicitAssignments,
        IReadOnlySet<string>? excludeFromImplicitFrameMembership = null
    )
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var frameIds = frames.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);

        foreach (var s in shapes)
        {
            if (s.Type == "frame")
            {
                continue;
            }

            if (
                explicitAssignments is not null
                && explicitAssignments.TryGetValue(s.Id, out var explicitFrameId)
                && frameIds.Contains(explicitFrameId)
            )
            {
                result[s.Id] = explicitFrameId;
                continue;
            }

            if (excludeFromImplicitFrameMembership?.Contains(s.Id) == true)
            {
                continue;
            }

            var cx = s.X + s.Width / 2.0;
            var cy = s.Y + s.Height / 2.0;

            CanvasShapeDto? bestFrame = null;
            var bestArea = double.MaxValue;
            foreach (var f in frames)
            {
                if (cx >= f.X && cx <= f.X + f.Width && cy >= f.Y && cy <= f.Y + f.Height)
                {
                    var area = f.Width * f.Height;
                    if (area < bestArea)
                    {
                        bestArea = area;
                        bestFrame = f;
                    }
                }
            }

            if (bestFrame is not null)
            {
                result[s.Id] = bestFrame.Id;
            }
        }

        return result;
    }

    private static List<CanvasConnectionDto> BuildInterFrameConnections(
        IReadOnlyList<CanvasShapeDto> frames,
        IReadOnlyList<CanvasConnectionDto> connections,
        IReadOnlyDictionary<string, string> membership
    )
    {
        var frameIds = frames.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        var seen = new HashSet<(string, string)>();
        var list = new List<CanvasConnectionDto>();

        foreach (var conn in connections)
        {
            if (string.IsNullOrWhiteSpace(conn.TargetShapeId))
            {
                continue;
            }

            var srcFrame = frameIds.Contains(conn.SourceShapeId)
                ? conn.SourceShapeId
                : (membership.TryGetValue(conn.SourceShapeId, out var sf) ? sf : null);
            var dstFrame = frameIds.Contains(conn.TargetShapeId)
                ? conn.TargetShapeId
                : (membership.TryGetValue(conn.TargetShapeId, out var df) ? df : null);

            if (
                srcFrame is not null
                && dstFrame is not null
                && srcFrame != dstFrame
                && seen.Add((srcFrame, dstFrame))
            )
            {
                list.Add(
                    new CanvasConnectionDto(
                        Id: $"frame_edge_{srcFrame}_{dstFrame}",
                        SourceShapeId: srcFrame,
                        SourceAnchor: "right",
                        TargetShapeId: dstFrame,
                        TargetAnchor: "left"
                    )
                );
            }
        }

        return list;
    }

    private static List<CanvasShapeDto> LayoutSubset(
        IReadOnlyList<CanvasShapeDto> nodes,
        IReadOnlyList<CanvasConnectionDto> connections,
        DiagramLayoutMode layoutMode,
        double hSpacing,
        double vSpacing
    )
    {
        if (nodes.Count == 0)
        {
            return [];
        }

        if (nodes.Count == 1)
        {
            return [nodes[0] with { X = 0, Y = 0 }];
        }

        if (layoutMode == DiagramLayoutMode.Grid)
        {
            return LayoutGrid(nodes, hSpacing, vSpacing);
        }

        var nodeMap = nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
        var orderIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < nodes.Count; i++)
        {
            orderIndex[nodes[i].Id] = i;
        }

        var adj = nodes.ToDictionary(n => n.Id, _ => new List<string>(), StringComparer.Ordinal);
        var degree = nodes.ToDictionary(n => n.Id, _ => 0, StringComparer.Ordinal);

        foreach (var conn in connections)
        {
            if (
                string.IsNullOrWhiteSpace(conn.TargetShapeId)
                || conn.SourceShapeId == conn.TargetShapeId
                || !nodeMap.ContainsKey(conn.SourceShapeId)
                || !nodeMap.ContainsKey(conn.TargetShapeId)
            )
            {
                continue;
            }

            if (!adj[conn.SourceShapeId].Contains(conn.TargetShapeId, StringComparer.Ordinal))
            {
                adj[conn.SourceShapeId].Add(conn.TargetShapeId);
                degree[conn.SourceShapeId]++;
                degree[conn.TargetShapeId]++;
            }
        }

        var connectedNodes = nodes.Where(n => degree[n.Id] > 0).ToList();
        var isolatedNodes = nodes.Where(n => degree[n.Id] == 0).ToList();

        if (connectedNodes.Count == 0)
        {
            return LayoutGrid(nodes, hSpacing, vSpacing);
        }

        // Break cycles deterministically via DFS back-edge reversal
        var connectedSet = connectedNodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        var dagSucc = connectedNodes.ToDictionary(
            n => n.Id,
            _ => new List<string>(),
            StringComparer.Ordinal
        );
        var dagPred = connectedNodes.ToDictionary(
            n => n.Id,
            _ => new List<string>(),
            StringComparer.Ordinal
        );
        var color = connectedNodes.ToDictionary(n => n.Id, _ => 0, StringComparer.Ordinal);

        void Dfs(string u)
        {
            color[u] = 1;
            foreach (var v in adj[u])
            {
                if (!connectedSet.Contains(v))
                {
                    continue;
                }

                if (color[v] == 1)
                {
                    // Back-edge: reverse u -> v into v -> u for acyclic ranking
                    if (!dagSucc[v].Contains(u, StringComparer.Ordinal))
                    {
                        dagSucc[v].Add(u);
                        dagPred[u].Add(v);
                    }
                }
                else
                {
                    if (!dagSucc[u].Contains(v, StringComparer.Ordinal))
                    {
                        dagSucc[u].Add(v);
                        dagPred[v].Add(u);
                    }
                    if (color[v] == 0)
                    {
                        Dfs(v);
                    }
                }
            }
            color[u] = 2;
        }

        foreach (var node in connectedNodes)
        {
            if (color[node.Id] == 0)
            {
                Dfs(node.Id);
            }
        }

        // Longest-path layer assignment (Kahn topological traversal)
        var indegree = connectedNodes.ToDictionary(
            n => n.Id,
            n => dagPred[n.Id].Count,
            StringComparer.Ordinal
        );
        var layerOf = connectedNodes.ToDictionary(n => n.Id, _ => 0, StringComparer.Ordinal);
        var queue = new Queue<string>(
            connectedNodes.Where(n => indegree[n.Id] == 0).Select(n => n.Id)
        );

        while (queue.Count > 0)
        {
            var u = queue.Dequeue();
            foreach (var v in dagSucc[u])
            {
                layerOf[v] = Math.Max(layerOf[v], layerOf[u] + 1);
                indegree[v]--;
                if (indegree[v] == 0)
                {
                    queue.Enqueue(v);
                }
            }
        }

        var maxLayer = layerOf.Values.DefaultIfEmpty(0).Max();
        var layers = new List<List<CanvasShapeDto>>(maxLayer + 1);
        for (var l = 0; l <= maxLayer; l++)
        {
            layers.Add([]);
        }

        foreach (var node in connectedNodes)
        {
            layers[layerOf[node.Id]].Add(node);
        }

        // 2-pass barycenter ordering to reduce edge crossings
        for (var pass = 0; pass < 2; pass++)
        {
            for (var l = 1; l < layers.Count; l++)
            {
                var prevPos = BuildPositionLookup(layers[l - 1]);
                layers[l] = layers[l]
                    .OrderBy(n => ComputeBarycenter(dagPred[n.Id], prevPos, orderIndex[n.Id]))
                    .ThenBy(n => orderIndex[n.Id])
                    .ToList();
            }

            for (var l = layers.Count - 2; l >= 0; l--)
            {
                var nextPos = BuildPositionLookup(layers[l + 1]);
                layers[l] = layers[l]
                    .OrderBy(n => ComputeBarycenter(dagSucc[n.Id], nextPos, orderIndex[n.Id]))
                    .ThenBy(n => orderIndex[n.Id])
                    .ToList();
            }
        }

        var laidOut = new List<CanvasShapeDto>(nodes.Count);

        if (layoutMode == DiagramLayoutMode.LeftToRight)
        {
            var colWidths = layers
                .Select(l => l.Select(s => s.Width).DefaultIfEmpty(0).Max())
                .ToArray();
            var colHeights = layers
                .Select(l =>
                    l.Count == 0 ? 0 : l.Sum(s => s.Height) + Math.Max(0, l.Count - 1) * vSpacing
                )
                .ToArray();
            var maxColHeight = colHeights.DefaultIfEmpty(0).Max();

            double x = 0;
            for (var l = 0; l < layers.Count; l++)
            {
                var col = layers[l];
                var colW = colWidths[l];
                var y = (maxColHeight - colHeights[l]) / 2.0;

                foreach (var item in col)
                {
                    var itemX = x + (colW - item.Width) / 2.0;
                    laidOut.Add(item with { X = Math.Round(itemX), Y = Math.Round(y) });
                    y += item.Height + vSpacing;
                }

                x += colW + hSpacing;
            }

            if (isolatedNodes.Count > 0)
            {
                var isoGrid = LayoutGrid(isolatedNodes, hSpacing, vSpacing);
                var (_, _, maxPlacedX, maxPlacedY) = ComputeBounds(laidOut);
                var placeBelow = maxPlacedX >= maxColHeight;
                foreach (var iso in isoGrid)
                {
                    laidOut.Add(
                        placeBelow
                            ? iso with
                            {
                                X = Math.Round(iso.X),
                                Y = Math.Round(iso.Y + maxPlacedY + vSpacing),
                            }
                            : iso with
                            {
                                X = Math.Round(iso.X + x),
                                Y = Math.Round(iso.Y),
                            }
                    );
                }
            }
        }
        else
        {
            // TopToBottom
            var rowHeights = layers
                .Select(l => l.Select(s => s.Height).DefaultIfEmpty(0).Max())
                .ToArray();
            var rowWidths = layers
                .Select(l =>
                    l.Count == 0 ? 0 : l.Sum(s => s.Width) + Math.Max(0, l.Count - 1) * hSpacing
                )
                .ToArray();
            var maxRowWidth = rowWidths.DefaultIfEmpty(0).Max();

            double y = 0;
            for (var l = 0; l < layers.Count; l++)
            {
                var row = layers[l];
                var rowH = rowHeights[l];
                var x = (maxRowWidth - rowWidths[l]) / 2.0;

                foreach (var item in row)
                {
                    var itemY = y + (rowH - item.Height) / 2.0;
                    laidOut.Add(item with { X = Math.Round(x), Y = Math.Round(itemY) });
                    x += item.Width + hSpacing;
                }

                y += rowH + vSpacing;
            }

            if (isolatedNodes.Count > 0)
            {
                var isoGrid = LayoutGrid(isolatedNodes, hSpacing, vSpacing);
                var (isoMinX, _, isoMaxX, _) = ComputeBounds(isoGrid);
                var isoWidth = isoMaxX - isoMinX;
                var isoOffsetX = Math.Max(0, (maxRowWidth - isoWidth) / 2.0);
                foreach (var iso in isoGrid)
                {
                    laidOut.Add(
                        iso with
                        {
                            X = Math.Round(iso.X + isoOffsetX),
                            Y = Math.Round(iso.Y + y),
                        }
                    );
                }
            }
        }

        return laidOut;
    }

    private static List<CanvasShapeDto> LayoutGrid(
        IReadOnlyList<CanvasShapeDto> nodes,
        double hSpacing,
        double vSpacing
    )
    {
        if (nodes.Count == 0)
        {
            return [];
        }

        var cols = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(nodes.Count)));
        var rows = (int)Math.Ceiling(nodes.Count / (double)cols);

        var colWidths = new double[cols];
        var rowHeights = new double[rows];

        for (var i = 0; i < nodes.Count; i++)
        {
            var r = i / cols;
            var c = i % cols;
            colWidths[c] = Math.Max(colWidths[c], nodes[i].Width);
            rowHeights[r] = Math.Max(rowHeights[r], nodes[i].Height);
        }

        var colOffsets = new double[cols];
        for (var c = 1; c < cols; c++)
        {
            colOffsets[c] = colOffsets[c - 1] + colWidths[c - 1] + hSpacing;
        }

        var rowOffsets = new double[rows];
        for (var r = 1; r < rows; r++)
        {
            rowOffsets[r] = rowOffsets[r - 1] + rowHeights[r - 1] + vSpacing;
        }

        var result = new List<CanvasShapeDto>(nodes.Count);
        for (var i = 0; i < nodes.Count; i++)
        {
            var r = i / cols;
            var c = i % cols;
            var node = nodes[i];
            var x = colOffsets[c] + (colWidths[c] - node.Width) / 2.0;
            var y = rowOffsets[r] + (rowHeights[r] - node.Height) / 2.0;
            result.Add(node with { X = Math.Round(x), Y = Math.Round(y) });
        }

        return result;
    }

    private static Dictionary<string, int> BuildPositionLookup(IReadOnlyList<CanvasShapeDto> layer)
    {
        var map = new Dictionary<string, int>(layer.Count, StringComparer.Ordinal);
        for (var i = 0; i < layer.Count; i++)
        {
            map[layer[i].Id] = i;
        }
        return map;
    }

    private static double ComputeBarycenter(
        IReadOnlyList<string> neighbors,
        IReadOnlyDictionary<string, int> neighborPos,
        int fallbackOrder
    )
    {
        if (neighbors.Count == 0)
        {
            return fallbackOrder;
        }

        double sum = 0;
        var count = 0;
        foreach (var n in neighbors)
        {
            if (neighborPos.TryGetValue(n, out var pos))
            {
                sum += pos;
                count++;
            }
        }

        return count > 0 ? sum / count : fallbackOrder;
    }

    private static IReadOnlyList<CanvasConnectionDto> RecomputeConnectionAnchors(
        IReadOnlyList<CanvasShapeDto> shapes,
        IReadOnlyList<CanvasConnectionDto> connections,
        DiagramLayoutMode layoutMode,
        IReadOnlySet<string>? movedShapeIds,
        IReadOnlySet<string>? preserveWaypointsConnectionIds
    )
    {
        if (movedShapeIds is null || movedShapeIds.Count == 0 || connections.Count == 0)
        {
            return connections;
        }

        var shapeMap = shapes.ToDictionary(s => s.Id, StringComparer.Ordinal);
        var result = new List<CanvasConnectionDto>(connections.Count);

        foreach (var conn in connections)
        {
            if (
                string.IsNullOrWhiteSpace(conn.TargetShapeId)
                || !shapeMap.TryGetValue(conn.SourceShapeId, out var source)
                || !shapeMap.TryGetValue(conn.TargetShapeId, out var target)
                || (!movedShapeIds.Contains(source.Id) && !movedShapeIds.Contains(target.Id))
            )
            {
                result.Add(conn);
                continue;
            }

            var (sourceAnchor, targetAnchor) = ResolveLayoutAwareAnchors(
                source,
                target,
                layoutMode
            );
            var keepWaypoints = preserveWaypointsConnectionIds?.Contains(conn.Id) == true;
            result.Add(
                conn with
                {
                    SourceAnchor = sourceAnchor,
                    TargetAnchor = targetAnchor,
                    Waypoints = keepWaypoints ? conn.Waypoints : null,
                }
            );
        }

        return result;
    }

    private static (string SourceAnchor, string TargetAnchor) ResolveLayoutAwareAnchors(
        CanvasShapeDto source,
        CanvasShapeDto target,
        DiagramLayoutMode layoutMode
    )
    {
        if (source.Id != target.Id)
        {
            if (layoutMode == DiagramLayoutMode.TopToBottom)
            {
                if (target.Y >= source.Y + source.Height + 16)
                {
                    return ("bottom", "top");
                }

                if (source.Y >= target.Y + target.Height + 16)
                {
                    return ("top", "bottom");
                }
            }
            else if (layoutMode == DiagramLayoutMode.LeftToRight)
            {
                if (target.X >= source.X + source.Width + 16)
                {
                    return ("right", "left");
                }

                if (source.X >= target.X + target.Width + 16)
                {
                    return ("left", "right");
                }
            }
        }

        return DiagramCatalog.ResolveSmartAnchors(source, target, null, null);
    }

    public static (double MinX, double MinY, double MaxX, double MaxY) ComputeBounds(
        IReadOnlyList<CanvasShapeDto> shapes
    )
    {
        if (shapes.Count == 0)
        {
            return (0, 0, 0, 0);
        }

        var minX = double.PositiveInfinity;
        var minY = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var maxY = double.NegativeInfinity;

        foreach (var s in shapes)
        {
            minX = Math.Min(minX, s.X);
            minY = Math.Min(minY, s.Y);
            maxX = Math.Max(maxX, s.X + s.Width);
            maxY = Math.Max(maxY, s.Y + s.Height);
        }

        return (minX, minY, maxX, maxY);
    }
}
