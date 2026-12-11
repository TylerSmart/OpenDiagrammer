using System.Globalization;
using System.Text;

namespace App.Core.Boards;

public static class DiagramGeometryAnalyzer
{
    private const int MaxDiagnosticsPerCategory = 50;
    private const double AnchorStubTolerancePx = 22.0;

    public static double GetEffectiveShapeHeight(CanvasShapeDto shape)
    {
        var height = shape.Height;
        if (shape.Type == "uml-class")
        {
            var (className, attrs, methods) = DiagramCatalog.ParseUmlClassText(shape.Text);
            height = Math.Max(
                height,
                DiagramCatalog.ComputeUmlClassRequiredHeight(
                    className,
                    attrs,
                    methods,
                    shape.FontSize ?? 13,
                    shape.Width
                )
            );
        }
        else if (shape.Type == "uml-interface")
        {
            var (ifaceName, methods) = DiagramCatalog.ParseUmlInterfaceText(shape.Text);
            height = Math.Max(
                height,
                DiagramCatalog.ComputeUmlInterfaceRequiredHeight(
                    ifaceName,
                    methods,
                    shape.FontSize ?? 13,
                    shape.Width
                )
            );
        }

        return height;
    }

    public static ElementBoundsDto GetShapeBounds(CanvasShapeDto shape)
    {
        var left = RoundCoord(shape.X);
        var top = RoundCoord(shape.Y);
        var width = RoundCoord(shape.Width);
        var height = RoundCoord(GetEffectiveShapeHeight(shape));
        var right = RoundCoord(left + width);
        var bottom = RoundCoord(top + height);
        return new ElementBoundsDto(
            Left: left,
            Top: top,
            Right: right,
            Bottom: bottom,
            Width: width,
            Height: height,
            CenterX: RoundCoord(left + width / 2.0),
            CenterY: RoundCoord(top + height / 2.0)
        );
    }

    public static CanvasPointDto GetShapeAnchorPoint(CanvasShapeDto shape, string anchor) =>
        anchor switch
        {
            "top" => new CanvasPointDto(shape.X + shape.Width / 2.0, shape.Y),
            "right" => new CanvasPointDto(shape.X + shape.Width, shape.Y + shape.Height / 2.0),
            "bottom" => new CanvasPointDto(shape.X + shape.Width / 2.0, shape.Y + shape.Height),
            "left" => new CanvasPointDto(shape.X, shape.Y + shape.Height / 2.0),
            _ => new CanvasPointDto(shape.X + shape.Width, shape.Y + shape.Height / 2.0),
        };

    public static (double dx, double dy)? GetAnchorNormal(string? anchor) =>
        anchor switch
        {
            "top" => (0, -1),
            "bottom" => (0, 1),
            "left" => (-1, 0),
            "right" => (1, 0),
            _ => null,
        };

    public static CanvasPointDto GetAnchorOffset(
        CanvasPointDto pt,
        string? anchor,
        double stub = 20
    ) =>
        anchor switch
        {
            "top" => new(pt.X, pt.Y - stub),
            "bottom" => new(pt.X, pt.Y + stub),
            "left" => new(pt.X - stub, pt.Y),
            "right" => new(pt.X + stub, pt.Y),
            _ => pt,
        };

    public static (
        string Path,
        CanvasPointDto Midpoint,
        List<CanvasPointDto> Points
    ) ComputeConnectionPath(
        CanvasPointDto start,
        CanvasPointDto end,
        string routing,
        string? sourceAnchor,
        string? targetAnchor,
        IReadOnlyList<CanvasPointDto>? waypoints,
        CanvasShapeDto? selfLoopShape
    )
    {
        if (
            selfLoopShape is not null
            && !string.IsNullOrWhiteSpace(sourceAnchor)
            && !string.IsNullOrWhiteSpace(targetAnchor)
            && sourceAnchor != targetAnchor
            && (waypoints is null || waypoints.Count == 0)
        )
        {
            const double stub = 28;
            var xLeft = selfLoopShape.X - stub;
            var xRight = selfLoopShape.X + selfLoopShape.Width + stub;
            var yTop = selfLoopShape.Y - stub;
            var yBottom = selfLoopShape.Y + selfLoopShape.Height + stub;

            List<CanvasPointDto> loopPts = (sourceAnchor, targetAnchor) switch
            {
                ("bottom", "left") =>
                [
                    start,
                    new(start.X, yBottom),
                    new(xLeft, yBottom),
                    new(xLeft, end.Y),
                    end,
                ],
                ("bottom", "right") =>
                [
                    start,
                    new(start.X, yBottom),
                    new(xRight, yBottom),
                    new(xRight, end.Y),
                    end,
                ],
                ("bottom", "top") =>
                [
                    start,
                    new(start.X, yBottom),
                    new(xRight, yBottom),
                    new(xRight, yTop),
                    new(end.X, yTop),
                    end,
                ],
                ("top", "left") =>
                [
                    start,
                    new(start.X, yTop),
                    new(xLeft, yTop),
                    new(xLeft, end.Y),
                    end,
                ],
                ("top", "right") =>
                [
                    start,
                    new(start.X, yTop),
                    new(xRight, yTop),
                    new(xRight, end.Y),
                    end,
                ],
                ("top", "bottom") =>
                [
                    start,
                    new(start.X, yTop),
                    new(xRight, yTop),
                    new(xRight, yBottom),
                    new(end.X, yBottom),
                    end,
                ],
                ("left", "top") =>
                [
                    start,
                    new(xLeft, start.Y),
                    new(xLeft, yTop),
                    new(end.X, yTop),
                    end,
                ],
                ("left", "bottom") =>
                [
                    start,
                    new(xLeft, start.Y),
                    new(xLeft, yBottom),
                    new(end.X, yBottom),
                    end,
                ],
                ("left", "right") =>
                [
                    start,
                    new(xLeft, start.Y),
                    new(xLeft, yBottom),
                    new(xRight, yBottom),
                    new(xRight, end.Y),
                    end,
                ],
                ("right", "top") =>
                [
                    start,
                    new(xRight, start.Y),
                    new(xRight, yTop),
                    new(end.X, yTop),
                    end,
                ],
                ("right", "bottom") =>
                [
                    start,
                    new(xRight, start.Y),
                    new(xRight, yBottom),
                    new(end.X, yBottom),
                    end,
                ],
                ("right", "left") =>
                [
                    start,
                    new(xRight, start.Y),
                    new(xRight, yBottom),
                    new(xLeft, yBottom),
                    new(xLeft, end.Y),
                    end,
                ],
                _ => [start, end],
            };

            return BuildPolylinePath(loopPts);
        }

        var pts = new List<CanvasPointDto> { start };
        if (waypoints is { Count: > 0 })
        {
            pts.AddRange(waypoints);
        }
        pts.Add(end);

        if (routing == "straight")
        {
            return BuildPolylinePath(pts);
        }

        if (routing == "curved")
        {
            var startNormal = GetAnchorNormal(sourceAnchor);
            var endNormal = GetAnchorNormal(targetAnchor);

            if (pts.Count == 2)
            {
                var dist = double.Hypot(end.X - start.X, end.Y - start.Y);
                var stubLen = Math.Max(28, dist * 0.35);

                var cx1 = startNormal.HasValue
                    ? start.X + startNormal.Value.dx * stubLen
                    : start.X + (end.X - start.X) * 0.35;
                var cy1 = startNormal.HasValue ? start.Y + startNormal.Value.dy * stubLen : start.Y;

                var cx2 = endNormal.HasValue
                    ? end.X + endNormal.Value.dx * stubLen
                    : end.X - (end.X - start.X) * 0.35;
                var cy2 = endNormal.HasValue ? end.Y + endNormal.Value.dy * stubLen : end.Y;

                var path = FormattableString.Invariant(
                    $"M {start.X} {start.Y} C {cx1:0.##} {cy1:0.##}, {cx2:0.##} {cy2:0.##}, {end.X} {end.Y}"
                );
                var mid = new CanvasPointDto(
                    Math.Round(0.125 * start.X + 0.375 * cx1 + 0.375 * cx2 + 0.125 * end.X),
                    Math.Round(0.125 * start.Y + 0.375 * cy1 + 0.375 * cy2 + 0.125 * end.Y)
                );
                return (path, mid, pts);
            }

            var splinePath = new StringBuilder(
                FormattableString.Invariant($"M {pts[0].X} {pts[0].Y}")
            );
            for (var i = 0; i < pts.Count - 1; i++)
            {
                var p1 = pts[i];
                var p2 = pts[i + 1];
                var segDist = double.Hypot(p2.X - p1.X, p2.Y - p1.Y);
                var tangentScale = Math.Max(28, segDist * 0.4);

                double cp1x,
                    cp1y;
                if (i == 0 && startNormal.HasValue)
                {
                    cp1x = p1.X + startNormal.Value.dx * tangentScale;
                    cp1y = p1.Y + startNormal.Value.dy * tangentScale;
                }
                else
                {
                    var p0 = i > 0 ? pts[i - 1] : p1;
                    cp1x = p1.X + (p2.X - p0.X) / 6.0;
                    cp1y = p1.Y + (p2.Y - p0.Y) / 6.0;
                }

                double cp2x,
                    cp2y;
                if (i == pts.Count - 2 && endNormal.HasValue)
                {
                    cp2x = p2.X + endNormal.Value.dx * tangentScale;
                    cp2y = p2.Y + endNormal.Value.dy * tangentScale;
                }
                else
                {
                    var p3 = i + 2 < pts.Count ? pts[i + 2] : p2;
                    cp2x = p2.X - (p3.X - p1.X) / 6.0;
                    cp2y = p2.Y - (p3.Y - p1.Y) / 6.0;
                }

                splinePath.Append(
                    FormattableString.Invariant(
                        $" C {cp1x:0.##} {cp1y:0.##}, {cp2x:0.##} {cp2y:0.##}, {p2.X} {p2.Y}"
                    )
                );
            }

            return (splinePath.ToString(), pts[pts.Count / 2], pts);
        }

        // Orthogonal routing
        const double stubDist = 20;
        var pStartStub = GetAnchorOffset(start, sourceAnchor, stubDist);
        var pEndStub = GetAnchorOffset(end, targetAnchor, stubDist);
        List<CanvasPointDto> orthoPts;

        if (waypoints is { Count: > 0 })
        {
            var allPts = new List<CanvasPointDto> { start, pStartStub };
            allPts.AddRange(waypoints);
            allPts.Add(pEndStub);
            allPts.Add(end);

            orthoPts = [start];
            for (var i = 1; i < allPts.Count; i++)
            {
                var pPrev = allPts[i - 1];
                var pCurr = allPts[i];
                if (Math.Abs(pPrev.X - pCurr.X) > 1 && Math.Abs(pPrev.Y - pCurr.Y) > 1)
                {
                    var midX = (pPrev.X + pCurr.X) / 2.0;
                    orthoPts.Add(new(midX, pPrev.Y));
                    orthoPts.Add(new(midX, pCurr.Y));
                }
                orthoPts.Add(pCurr);
            }
        }
        else if (
            !string.IsNullOrEmpty(sourceAnchor)
            && !string.IsNullOrEmpty(targetAnchor)
            && sourceAnchor == targetAnchor
        )
        {
            orthoPts = sourceAnchor switch
            {
                "bottom" =>
                [
                    start,
                    new(start.X, Math.Max(start.Y, end.Y) + stubDist),
                    new(end.X, Math.Max(start.Y, end.Y) + stubDist),
                    end,
                ],
                "top" =>
                [
                    start,
                    new(start.X, Math.Min(start.Y, end.Y) - stubDist),
                    new(end.X, Math.Min(start.Y, end.Y) - stubDist),
                    end,
                ],
                "left" =>
                [
                    start,
                    new(Math.Min(start.X, end.X) - stubDist, start.Y),
                    new(Math.Min(start.X, end.X) - stubDist, end.Y),
                    end,
                ],
                _ =>
                [
                    start,
                    new(Math.Max(start.X, end.X) + stubDist, start.Y),
                    new(Math.Max(start.X, end.X) + stubDist, end.Y),
                    end,
                ],
            };
        }
        else if (sourceAnchor is "top" or "bottom")
        {
            if (targetAnchor is "top" or "bottom")
            {
                var isOpposite =
                    (
                        sourceAnchor == "bottom"
                        && targetAnchor == "top"
                        && end.Y >= start.Y + 2 * stubDist
                    )
                    || (
                        sourceAnchor == "top"
                        && targetAnchor == "bottom"
                        && start.Y >= end.Y + 2 * stubDist
                    );
                if (isOpposite)
                {
                    var midY = (start.Y + end.Y) / 2.0;
                    orthoPts = [start, new(start.X, midY), new(end.X, midY), end];
                }
                else
                {
                    var commonX =
                        start.X <= end.X
                            ? Math.Min(start.X, end.X) - 2 * stubDist
                            : Math.Max(start.X, end.X) + 2 * stubDist;
                    orthoPts =
                    [
                        start,
                        pStartStub,
                        new(commonX, pStartStub.Y),
                        new(commonX, pEndStub.Y),
                        pEndStub,
                        end,
                    ];
                }
            }
            else
            {
                var isTargetInDir =
                    sourceAnchor == "bottom" ? end.Y >= pStartStub.Y : end.Y <= pStartStub.Y;
                var isSourceEntering = targetAnchor switch
                {
                    "left" => start.X <= pEndStub.X,
                    "right" => start.X >= pEndStub.X,
                    _ => true,
                };
                if (isTargetInDir && isSourceEntering)
                {
                    orthoPts = [start, new(start.X, end.Y), end];
                }
                else
                {
                    var midY = isTargetInDir ? (pStartStub.Y + end.Y) / 2.0 : pStartStub.Y;
                    orthoPts = [start, new(start.X, midY), new(pEndStub.X, midY), pEndStub, end];
                }
            }
        }
        else if (sourceAnchor is "left" or "right")
        {
            if (targetAnchor is "left" or "right")
            {
                var isOpposite =
                    (
                        sourceAnchor == "right"
                        && targetAnchor == "left"
                        && end.X >= start.X + 2 * stubDist
                    )
                    || (
                        sourceAnchor == "left"
                        && targetAnchor == "right"
                        && start.X >= end.X + 2 * stubDist
                    );
                if (isOpposite)
                {
                    var midX = (start.X + end.X) / 2.0;
                    orthoPts = [start, new(midX, start.Y), new(midX, end.Y), end];
                }
                else
                {
                    var commonY =
                        start.Y <= end.Y
                            ? Math.Min(start.Y, end.Y) - 2 * stubDist
                            : Math.Max(start.Y, end.Y) + 2 * stubDist;
                    orthoPts =
                    [
                        start,
                        pStartStub,
                        new(pStartStub.X, commonY),
                        new(pEndStub.X, commonY),
                        pEndStub,
                        end,
                    ];
                }
            }
            else
            {
                var isTargetInDir =
                    sourceAnchor == "right" ? end.X >= pStartStub.X : end.X <= pStartStub.X;
                var isSourceEntering = targetAnchor switch
                {
                    "top" => start.Y <= pEndStub.Y,
                    "bottom" => start.Y >= pEndStub.Y,
                    _ => true,
                };
                if (isTargetInDir && isSourceEntering)
                {
                    orthoPts = [start, new(end.X, start.Y), end];
                }
                else
                {
                    var midX = isTargetInDir ? (pStartStub.X + end.X) / 2.0 : pStartStub.X;
                    orthoPts = [start, new(midX, start.Y), new(midX, pEndStub.Y), pEndStub, end];
                }
            }
        }
        else
        {
            var midX = (start.X + end.X) / 2.0;
            orthoPts = [start, new(midX, start.Y), new(midX, end.Y), end];
        }

        // Collapse nearly collinear intermediate points
        var simplified = new List<CanvasPointDto>();
        foreach (var pt in orthoPts)
        {
            if (simplified.Count >= 2)
            {
                var p1 = simplified[^2];
                var p2 = simplified[^1];
                if (
                    (Math.Abs(p1.X - p2.X) <= 4 && Math.Abs(p2.X - pt.X) <= 4)
                    || (Math.Abs(p1.Y - p2.Y) <= 4 && Math.Abs(p2.Y - pt.Y) <= 4)
                )
                {
                    simplified[^1] = pt;
                    continue;
                }
            }
            simplified.Add(pt);
        }

        return BuildPolylinePath(simplified.Count >= 2 ? simplified : orthoPts);
    }

    public static (string Path, ConnectionRouteDto Route)? ComputeConnectionRoute(
        CanvasConnectionDto conn,
        IReadOnlyDictionary<string, CanvasShapeDto> shapeMap
    )
    {
        if (!shapeMap.TryGetValue(conn.SourceShapeId, out var sourceShape))
        {
            return null;
        }

        var start = GetShapeAnchorPoint(sourceShape, conn.SourceAnchor);
        CanvasPointDto end;
        if (
            !string.IsNullOrWhiteSpace(conn.TargetShapeId)
            && shapeMap.TryGetValue(conn.TargetShapeId, out var targetShape)
            && !string.IsNullOrWhiteSpace(conn.TargetAnchor)
        )
        {
            end = GetShapeAnchorPoint(targetShape, conn.TargetAnchor);
        }
        else if (conn.TargetPoint is not null)
        {
            end = conn.TargetPoint;
        }
        else
        {
            return null;
        }

        var isSelfLoop =
            conn.TargetShapeId == conn.SourceShapeId
            && !string.IsNullOrWhiteSpace(conn.TargetAnchor)
            && conn.SourceAnchor != conn.TargetAnchor;

        var (path, midpoint, rawPoints) = ComputeConnectionPath(
            start,
            end,
            conn.Routing,
            conn.SourceAnchor,
            conn.TargetAnchor,
            conn.Waypoints,
            isSelfLoop ? sourceShape : null
        );

        var roundedPoints = rawPoints.Select(RoundPoint).ToList();

        ElementBoundsDto? labelBounds = null;
        if (!string.IsNullOrWhiteSpace(conn.Text))
        {
            var labelW = RoundCoord(conn.Text.Length * 6.8 + 16);
            const double labelH = 24.0;
            var labelLeft = RoundCoord(midpoint.X - labelW / 2.0);
            var labelTop = RoundCoord(midpoint.Y - labelH / 2.0);
            labelBounds = CreateBounds(labelLeft, labelTop, labelLeft + labelW, labelTop + labelH);
        }

        var minX = double.PositiveInfinity;
        var minY = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var maxY = double.NegativeInfinity;

        foreach (var pt in roundedPoints)
        {
            minX = Math.Min(minX, pt.X);
            minY = Math.Min(minY, pt.Y);
            maxX = Math.Max(maxX, pt.X);
            maxY = Math.Max(maxY, pt.Y);
        }

        if (labelBounds is not null)
        {
            minX = Math.Min(minX, labelBounds.Left);
            minY = Math.Min(minY, labelBounds.Top);
            maxX = Math.Max(maxX, labelBounds.Right);
            maxY = Math.Max(maxY, labelBounds.Bottom);
        }

        var routeBounds = CreateBounds(minX, minY, maxX, maxY);

        var route = new ConnectionRouteDto(
            Id: conn.Id,
            SourceShapeId: conn.SourceShapeId,
            SourceAnchor: conn.SourceAnchor,
            TargetShapeId: conn.TargetShapeId,
            TargetAnchor: conn.TargetAnchor,
            Routing: conn.Routing,
            StartPoint: RoundPoint(start),
            EndPoint: RoundPoint(end),
            Midpoint: RoundPoint(midpoint),
            ExplicitWaypoints: conn.Waypoints,
            RoutePoints: roundedPoints,
            Bounds: routeBounds,
            LabelBounds: labelBounds
        );

        return (path, route);
    }

    public static DiagramGeometryReportDto Analyze(
        IReadOnlyList<CanvasShapeDto> shapes,
        IReadOnlyList<CanvasConnectionDto> connections,
        IReadOnlyDictionary<string, CanvasShapeDto>? fullShapeLookup = null
    )
    {
        var shapeMap = fullShapeLookup ?? shapes.ToDictionary(s => s.Id, StringComparer.Ordinal);
        var frames = shapeMap.Values.Where(s => s.Type == "frame").ToList();

        var shapeBounds = new List<ShapeGeometryDto>(shapes.Count);
        foreach (var shape in shapes)
        {
            var bounds = GetShapeBounds(shape);
            string? containingFrameId = null;
            if (shape.Type != "frame")
            {
                var bestArea = double.MaxValue;
                foreach (var frame in frames)
                {
                    if (
                        bounds.CenterX >= frame.X
                        && bounds.CenterX <= frame.X + frame.Width
                        && bounds.CenterY >= frame.Y
                        && bounds.CenterY <= frame.Y + frame.Height
                    )
                    {
                        var area = frame.Width * frame.Height;
                        if (area < bestArea)
                        {
                            bestArea = area;
                            containingFrameId = frame.Id;
                        }
                    }
                }
            }

            shapeBounds.Add(new ShapeGeometryDto(shape.Id, shape.Type, containingFrameId, bounds));
        }

        var connectionRoutes = new List<ConnectionRouteDto>(connections.Count);
        foreach (var conn in connections)
        {
            if (ComputeConnectionRoute(conn, shapeMap) is { } computed)
            {
                connectionRoutes.Add(computed.Route);
            }
        }

        DiagramBoundsDto? overallBounds = null;
        if (shapeBounds.Count > 0 || connectionRoutes.Count > 0)
        {
            var minX = double.PositiveInfinity;
            var minY = double.PositiveInfinity;
            var maxX = double.NegativeInfinity;
            var maxY = double.NegativeInfinity;

            foreach (var sb in shapeBounds)
            {
                minX = Math.Min(minX, sb.Bounds.Left);
                minY = Math.Min(minY, sb.Bounds.Top);
                maxX = Math.Max(maxX, sb.Bounds.Right);
                maxY = Math.Max(maxY, sb.Bounds.Bottom);
            }

            foreach (var route in connectionRoutes)
            {
                minX = Math.Min(minX, route.Bounds.Left);
                minY = Math.Min(minY, route.Bounds.Top);
                maxX = Math.Max(maxX, route.Bounds.Right);
                maxY = Math.Max(maxY, route.Bounds.Bottom);
            }

            if (double.IsFinite(minX) && double.IsFinite(minY))
            {
                minX = RoundCoord(minX);
                minY = RoundCoord(minY);
                maxX = RoundCoord(maxX);
                maxY = RoundCoord(maxY);
                overallBounds = new DiagramBoundsDto(
                    minX,
                    minY,
                    maxX,
                    maxY,
                    RoundCoord(maxX - minX),
                    RoundCoord(maxY - minY)
                );
            }
        }

        var overlappingShapes = DetectOverlappingShapes(shapeBounds);
        var sharedTrunks = DetectSharedConnectorTrunks(connectionRoutes);
        var crossings = DetectConnectorShapeCrossings(shapeBounds, connectionRoutes);

        var hasIssues =
            overlappingShapes.Count > 0 || sharedTrunks.Count > 0 || crossings.Count > 0;

        var diagnostics = new DiagramLayoutDiagnosticsDto(
            HasIssues: hasIssues,
            OverlappingShapes: overlappingShapes,
            SharedConnectorTrunks: sharedTrunks,
            ConnectorShapeCrossings: crossings
        );

        return new DiagramGeometryReportDto(
            Bounds: overallBounds,
            ShapeBounds: shapeBounds,
            ConnectionRoutes: connectionRoutes,
            Diagnostics: diagnostics
        );
    }

    private static List<ShapeOverlapIssueDto> DetectOverlappingShapes(
        IReadOnlyList<ShapeGeometryDto> shapeBounds
    )
    {
        var issues = new List<ShapeOverlapIssueDto>();
        for (var i = 0; i < shapeBounds.Count && issues.Count < MaxDiagnosticsPerCategory; i++)
        {
            var a = shapeBounds[i];
            for (
                var j = i + 1;
                j < shapeBounds.Count && issues.Count < MaxDiagnosticsPerCategory;
                j++
            )
            {
                var b = shapeBounds[j];
                var aIsFrame = a.Type == "frame";
                var bIsFrame = b.Type == "frame";
                if (aIsFrame != bIsFrame)
                {
                    continue;
                }

                if (
                    aIsFrame
                    && (BoundsContain(a.Bounds, b.Bounds) || BoundsContain(b.Bounds, a.Bounds))
                )
                {
                    continue;
                }

                var overlapW = RoundCoord(
                    Math.Min(a.Bounds.Right, b.Bounds.Right)
                        - Math.Max(a.Bounds.Left, b.Bounds.Left)
                );
                var overlapH = RoundCoord(
                    Math.Min(a.Bounds.Bottom, b.Bounds.Bottom)
                        - Math.Max(a.Bounds.Top, b.Bounds.Top)
                );

                if (overlapW > 1 && overlapH > 1)
                {
                    issues.Add(new ShapeOverlapIssueDto(a.Id, b.Id, overlapW, overlapH));
                }
            }
        }

        return issues;
    }

    private static List<SharedConnectorTrunkIssueDto> DetectSharedConnectorTrunks(
        IReadOnlyList<ConnectionRouteDto> routes
    )
    {
        var issues = new List<SharedConnectorTrunkIssueDto>();
        var polylineRoutes = routes
            .Where(r => r.Routing != "curved" && r.RoutePoints.Count >= 2)
            .ToList();

        for (var i = 0; i < polylineRoutes.Count && issues.Count < MaxDiagnosticsPerCategory; i++)
        {
            var rA = polylineRoutes[i];
            var segCountA = rA.RoutePoints.Count - 1;

            for (
                var j = i + 1;
                j < polylineRoutes.Count && issues.Count < MaxDiagnosticsPerCategory;
                j++
            )
            {
                var rB = polylineRoutes[j];
                var segCountB = rB.RoutePoints.Count - 1;

                for (var sa = 0; sa < segCountA && issues.Count < MaxDiagnosticsPerCategory; sa++)
                {
                    var pA1 = rA.RoutePoints[sa];
                    var pA2 = rA.RoutePoints[sa + 1];
                    var lenA = double.Hypot(pA2.X - pA1.X, pA2.Y - pA1.Y);
                    if (lenA <= 2)
                    {
                        continue;
                    }

                    var aHoriz = Math.Abs(pA1.Y - pA2.Y) <= 1;
                    var aVert = Math.Abs(pA1.X - pA2.X) <= 1;
                    if (!aHoriz && !aVert)
                    {
                        continue;
                    }

                    for (
                        var sb = 0;
                        sb < segCountB && issues.Count < MaxDiagnosticsPerCategory;
                        sb++
                    )
                    {
                        var pB1 = rB.RoutePoints[sb];
                        var pB2 = rB.RoutePoints[sb + 1];
                        var lenB = double.Hypot(pB2.X - pB1.X, pB2.Y - pB1.Y);
                        if (lenB <= 2)
                        {
                            continue;
                        }

                        if (aHoriz && Math.Abs(pB1.Y - pB2.Y) <= 1 && Math.Abs(pA1.Y - pB1.Y) <= 4)
                        {
                            var spanStart = Math.Max(
                                Math.Min(pA1.X, pA2.X),
                                Math.Min(pB1.X, pB2.X)
                            );
                            var spanEnd = Math.Min(Math.Max(pA1.X, pA2.X), Math.Max(pB1.X, pB2.X));
                            var overlapLen = spanEnd - spanStart;
                            if (overlapLen > 10)
                            {
                                var coordY = RoundCoord((pA1.Y + pB1.Y) / 2.0);
                                var o1 = new CanvasPointDto(spanStart, coordY);
                                var o2 = new CanvasPointDto(spanEnd, coordY);
                                if (
                                    !IsBenignSharedAnchorStem(
                                        rA,
                                        sa,
                                        segCountA,
                                        lenA,
                                        rB,
                                        sb,
                                        segCountB,
                                        lenB,
                                        o1,
                                        o2,
                                        overlapLen
                                    )
                                )
                                {
                                    issues.Add(
                                        new SharedConnectorTrunkIssueDto(
                                            rA.Id,
                                            rB.Id,
                                            "horizontal",
                                            coordY,
                                            RoundCoord(spanStart),
                                            RoundCoord(spanEnd),
                                            RoundCoord(overlapLen)
                                        )
                                    );
                                }
                            }
                        }
                        else if (
                            aVert
                            && Math.Abs(pB1.X - pB2.X) <= 1
                            && Math.Abs(pA1.X - pB1.X) <= 4
                        )
                        {
                            var spanStart = Math.Max(
                                Math.Min(pA1.Y, pA2.Y),
                                Math.Min(pB1.Y, pB2.Y)
                            );
                            var spanEnd = Math.Min(Math.Max(pA1.Y, pA2.Y), Math.Max(pB1.Y, pB2.Y));
                            var overlapLen = spanEnd - spanStart;
                            if (overlapLen > 10)
                            {
                                var coordX = RoundCoord((pA1.X + pB1.X) / 2.0);
                                var o1 = new CanvasPointDto(coordX, spanStart);
                                var o2 = new CanvasPointDto(coordX, spanEnd);
                                if (
                                    !IsBenignSharedAnchorStem(
                                        rA,
                                        sa,
                                        segCountA,
                                        lenA,
                                        rB,
                                        sb,
                                        segCountB,
                                        lenB,
                                        o1,
                                        o2,
                                        overlapLen
                                    )
                                )
                                {
                                    issues.Add(
                                        new SharedConnectorTrunkIssueDto(
                                            rA.Id,
                                            rB.Id,
                                            "vertical",
                                            coordX,
                                            RoundCoord(spanStart),
                                            RoundCoord(spanEnd),
                                            RoundCoord(overlapLen)
                                        )
                                    );
                                }
                            }
                        }
                    }
                }
            }
        }

        return issues;
    }

    private static bool IsBenignSharedAnchorStem(
        ConnectionRouteDto rA,
        int segIdxA,
        int segCountA,
        double lenA,
        ConnectionRouteDto rB,
        int segIdxB,
        int segCountB,
        double lenB,
        CanvasPointDto overlapStart,
        CanvasPointDto overlapEnd,
        double overlapLen
    )
    {
        static bool PointWithinAnchorStub(CanvasPointDto p, CanvasPointDto anchorPt) =>
            double.Hypot(p.X - anchorPt.X, p.Y - anchorPt.Y) <= AnchorStubTolerancePx;

        static bool SpanWithinAnchorStub(
            CanvasPointDto o1,
            CanvasPointDto o2,
            CanvasPointDto anchorPt
        ) => PointWithinAnchorStub(o1, anchorPt) && PointWithinAnchorStub(o2, anchorPt);

        var sharesSourceAnchor =
            rA.SourceShapeId == rB.SourceShapeId && rA.SourceAnchor == rB.SourceAnchor;
        var sharesTargetAnchor =
            !string.IsNullOrWhiteSpace(rA.TargetShapeId)
            && !string.IsNullOrWhiteSpace(rA.TargetAnchor)
            && rA.TargetShapeId == rB.TargetShapeId
            && rA.TargetAnchor == rB.TargetAnchor;

        if (sharesSourceAnchor && SpanWithinAnchorStub(overlapStart, overlapEnd, rA.StartPoint))
        {
            return true;
        }

        if (sharesTargetAnchor && SpanWithinAnchorStub(overlapStart, overlapEnd, rA.EndPoint))
        {
            return true;
        }

        if (
            !string.IsNullOrWhiteSpace(rB.TargetShapeId)
            && rA.SourceShapeId == rB.TargetShapeId
            && rA.SourceAnchor == rB.TargetAnchor
            && SpanWithinAnchorStub(overlapStart, overlapEnd, rA.StartPoint)
        )
        {
            return true;
        }

        if (
            !string.IsNullOrWhiteSpace(rA.TargetShapeId)
            && rA.TargetShapeId == rB.SourceShapeId
            && rA.TargetAnchor == rB.SourceAnchor
            && SpanWithinAnchorStub(overlapStart, overlapEnd, rA.EndPoint)
        )
        {
            return true;
        }

        var hasDifferentTargets =
            rA.TargetShapeId != rB.TargetShapeId || rA.TargetAnchor != rB.TargetAnchor;
        if (
            sharesSourceAnchor
            && hasDifferentTargets
            && segIdxA == 0
            && segIdxB == 0
            && !(segCountA == 1 && segCountB == 1)
            && (segCountA > 1 || lenA > overlapLen + 1)
            && (segCountB > 1 || lenB > overlapLen + 1)
        )
        {
            return true;
        }

        var hasDifferentSources =
            rA.SourceShapeId != rB.SourceShapeId || rA.SourceAnchor != rB.SourceAnchor;
        if (
            sharesTargetAnchor
            && hasDifferentSources
            && segIdxA == segCountA - 1
            && segIdxB == segCountB - 1
            && !(segCountA == 1 && segCountB == 1)
            && (segCountA > 1 || lenA > overlapLen + 1)
            && (segCountB > 1 || lenB > overlapLen + 1)
        )
        {
            return true;
        }

        return false;
    }

    private static List<ConnectorShapeCrossingIssueDto> DetectConnectorShapeCrossings(
        IReadOnlyList<ShapeGeometryDto> shapeBounds,
        IReadOnlyList<ConnectionRouteDto> routes
    )
    {
        var issues = new List<ConnectorShapeCrossingIssueDto>();
        foreach (var route in routes)
        {
            if (issues.Count >= MaxDiagnosticsPerCategory)
            {
                break;
            }

            if (route.RoutePoints.Count < 2)
            {
                continue;
            }

            foreach (var shape in shapeBounds)
            {
                if (issues.Count >= MaxDiagnosticsPerCategory)
                {
                    break;
                }

                if (
                    shape.Type == "frame"
                    || shape.Id == route.SourceShapeId
                    || shape.Id == route.TargetShapeId
                )
                {
                    continue;
                }

                var minX = shape.Bounds.Left + 2;
                var maxX = shape.Bounds.Right - 2;
                var minY = shape.Bounds.Top + 2;
                var maxY = shape.Bounds.Bottom - 2;
                if (minX >= maxX || minY >= maxY)
                {
                    continue;
                }

                for (var i = 0; i < route.RoutePoints.Count - 1; i++)
                {
                    if (
                        SegmentIntersectsAabb(
                            route.RoutePoints[i],
                            route.RoutePoints[i + 1],
                            minX,
                            minY,
                            maxX,
                            maxY
                        )
                    )
                    {
                        issues.Add(new ConnectorShapeCrossingIssueDto(route.Id, shape.Id));
                        break;
                    }
                }
            }
        }

        return issues;
    }

    private static bool SegmentIntersectsAabb(
        CanvasPointDto p1,
        CanvasPointDto p2,
        double minX,
        double minY,
        double maxX,
        double maxY
    )
    {
        var dx = p2.X - p1.X;
        var dy = p2.Y - p1.Y;
        var t0 = 0.0;
        var t1 = 1.0;

        bool Clip(double p, double q)
        {
            if (Math.Abs(p) < 1e-9)
            {
                return q >= 0;
            }

            var r = q / p;
            if (p < 0)
            {
                if (r > t1)
                {
                    return false;
                }
                if (r > t0)
                {
                    t0 = r;
                }
            }
            else
            {
                if (r < t0)
                {
                    return false;
                }
                if (r < t1)
                {
                    t1 = r;
                }
            }

            return true;
        }

        if (
            Clip(-dx, p1.X - minX)
            && Clip(dx, maxX - p1.X)
            && Clip(-dy, p1.Y - minY)
            && Clip(dy, maxY - p1.Y)
        )
        {
            return t0 <= t1;
        }

        return false;
    }

    private static bool BoundsContain(ElementBoundsDto outer, ElementBoundsDto inner) =>
        outer.Left <= inner.Left
        && outer.Right >= inner.Right
        && outer.Top <= inner.Top
        && outer.Bottom >= inner.Bottom;

    private static (
        string Path,
        CanvasPointDto Midpoint,
        List<CanvasPointDto> Points
    ) BuildPolylinePath(List<CanvasPointDto> pts)
    {
        var path = new StringBuilder(FormattableString.Invariant($"M {pts[0].X} {pts[0].Y}"));
        double totalLength = 0;
        var segLengths = new double[Math.Max(0, pts.Count - 1)];

        for (var i = 1; i < pts.Count; i++)
        {
            path.Append(FormattableString.Invariant($" L {pts[i].X} {pts[i].Y}"));
            var len = double.Hypot(pts[i].X - pts[i - 1].X, pts[i].Y - pts[i - 1].Y);
            segLengths[i - 1] = len;
            totalLength += len;
        }

        var mid = pts[0];
        if (totalLength > 0)
        {
            var half = totalLength / 2.0;
            double acc = 0;
            for (var i = 0; i < segLengths.Length; i++)
            {
                if (acc + segLengths[i] >= half && segLengths[i] > 0)
                {
                    var ratio = (half - acc) / segLengths[i];
                    mid = new CanvasPointDto(
                        Math.Round(pts[i].X + (pts[i + 1].X - pts[i].X) * ratio),
                        Math.Round(pts[i].Y + (pts[i + 1].Y - pts[i].Y) * ratio)
                    );
                    break;
                }
                acc += segLengths[i];
            }
        }

        return (path.ToString(), mid, pts);
    }

    private static ElementBoundsDto CreateBounds(
        double left,
        double top,
        double right,
        double bottom
    )
    {
        var rLeft = RoundCoord(left);
        var rTop = RoundCoord(top);
        var rRight = RoundCoord(right);
        var rBottom = RoundCoord(bottom);
        return new ElementBoundsDto(
            Left: rLeft,
            Top: rTop,
            Right: rRight,
            Bottom: rBottom,
            Width: RoundCoord(rRight - rLeft),
            Height: RoundCoord(rBottom - rTop),
            CenterX: RoundCoord((rLeft + rRight) / 2.0),
            CenterY: RoundCoord((rTop + rBottom) / 2.0)
        );
    }

    private static CanvasPointDto RoundPoint(CanvasPointDto pt) =>
        new(RoundCoord(pt.X), RoundCoord(pt.Y));

    private static double RoundCoord(double value) => Math.Round(value, 2);
}
