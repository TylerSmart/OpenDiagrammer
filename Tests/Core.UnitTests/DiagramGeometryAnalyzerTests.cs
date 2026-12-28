using App.Core.Boards;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class DiagramGeometryAnalyzerTests
{
    [TestMethod]
    public void Analyze_ComputesUmlEffectiveShapeBoundsAndFrameMembership()
    {
        var frame = new CanvasShapeDto(
            "frame-1",
            "frame",
            40,
            40,
            700,
            500,
            "transparent",
            DiagramCatalog.DefaultFrameStroke,
            2,
            "Core Frame",
            ZIndex: 0
        );
        var api = new CanvasShapeDto(
            "api",
            "rounded-rectangle",
            100,
            120,
            160,
            80,
            "var(--canvas-color-blue-fill)",
            "var(--canvas-color-blue-stroke)",
            2,
            "API",
            ZIndex: 1
        );
        // Intentionally store smaller height (80) than needed for 6+ UML rows
        var uml = new CanvasShapeDto(
            "order-cls",
            "uml-class",
            360,
            120,
            180,
            80,
            "var(--canvas-color-purple-fill)",
            "var(--canvas-color-purple-stroke)",
            2,
            "OrderService\n---\n+ id: Guid\n+ customerId: Guid\n+ status: string\n---\n+ create(): void\n+ cancel(): void\n+ refund(): void",
            FontSize: 13,
            ZIndex: 2
        );

        var report = DiagramGeometryAnalyzer.Analyze([frame, api, uml], []);

        Assert.IsNotNull(report.Bounds);
        Assert.HasCount(3, report.ShapeBounds);

        var apiGeo = report.ShapeBounds.Single(s => s.Id == "api");
        Assert.AreEqual("frame-1", apiGeo.FrameId);
        Assert.AreEqual(100, apiGeo.Bounds.Left);
        Assert.AreEqual(260, apiGeo.Bounds.Right);
        Assert.AreEqual(180, apiGeo.Bounds.CenterX);

        var umlGeo = report.ShapeBounds.Single(s => s.Id == "order-cls");
        Assert.AreEqual("frame-1", umlGeo.FrameId);
        Assert.IsGreaterThan(80, umlGeo.Bounds.Height);
        Assert.IsFalse(report.Diagnostics.HasIssues);
    }

    [TestMethod]
    public void Analyze_ComputesConnectionRoutesForOrthogonalStraightCurvedAndSelfLoop()
    {
        var s1 = new CanvasShapeDto("s1", "rectangle", 100, 100, 120, 80, "#fff", "#000", 2, "A");
        var s2 = new CanvasShapeDto("s2", "rectangle", 400, 240, 120, 80, "#fff", "#000", 2, "B");

        var ortho = new CanvasConnectionDto(
            "c-ortho",
            "s1",
            "bottom",
            "s2",
            "top",
            Routing: "orthogonal",
            Text: "Sync"
        );
        var straight = new CanvasConnectionDto(
            "c-straight",
            "s1",
            "right",
            "s2",
            "left",
            Routing: "straight"
        );
        var curved = new CanvasConnectionDto(
            "c-curved",
            "s1",
            "right",
            "s2",
            "top",
            Routing: "curved"
        );
        var selfLoop = new CanvasConnectionDto(
            "c-loop",
            "s1",
            "right",
            "s1",
            "bottom",
            Routing: "orthogonal"
        );

        var report = DiagramGeometryAnalyzer.Analyze([s1, s2], [ortho, straight, curved, selfLoop]);

        Assert.HasCount(4, report.ConnectionRoutes);

        var orthoRoute = report.ConnectionRoutes.Single(r => r.Id == "c-ortho");
        Assert.HasCount(4, orthoRoute.RoutePoints);
        Assert.IsNotNull(orthoRoute.LabelBounds);
        Assert.AreEqual(orthoRoute.Midpoint.X, orthoRoute.LabelBounds.CenterX);

        var straightRoute = report.ConnectionRoutes.Single(r => r.Id == "c-straight");
        Assert.HasCount(2, straightRoute.RoutePoints);

        var curvedRoute = report.ConnectionRoutes.Single(r => r.Id == "c-curved");
        Assert.HasCount(2, curvedRoute.RoutePoints);

        var loopRoute = report.ConnectionRoutes.Single(r => r.Id == "c-loop");
        Assert.IsGreaterThanOrEqualTo(5, loopRoute.RoutePoints.Count);
        Assert.IsGreaterThan(s1.X + s1.Width, loopRoute.Bounds.Right);
        Assert.IsGreaterThan(s1.Y + s1.Height, loopRoute.Bounds.Bottom);
    }

    [TestMethod]
    public void Analyze_DetectsOverlappingShapesAndConnectorShapeCrossings()
    {
        var frame = new CanvasShapeDto(
            "frame-1",
            "frame",
            0,
            0,
            900,
            500,
            "transparent",
            "#888",
            2,
            ZIndex: 0
        );
        var a = new CanvasShapeDto(
            "a",
            "rectangle",
            100,
            100,
            140,
            80,
            "#fff",
            "#000",
            2,
            ZIndex: 1
        );
        var b = new CanvasShapeDto(
            "b",
            "rectangle",
            200,
            120,
            140,
            80,
            "#fff",
            "#000",
            2,
            ZIndex: 2
        );
        var obstacle = new CanvasShapeDto(
            "obstacle",
            "rectangle",
            400,
            260,
            120,
            80,
            "#fff",
            "#000",
            2,
            ZIndex: 3
        );
        var c = new CanvasShapeDto(
            "c",
            "rectangle",
            700,
            260,
            120,
            80,
            "#fff",
            "#000",
            2,
            ZIndex: 4
        );
        var src = new CanvasShapeDto(
            "src",
            "rectangle",
            100,
            260,
            120,
            80,
            "#fff",
            "#000",
            2,
            ZIndex: 5
        );

        var crossingConn = new CanvasConnectionDto(
            "c-cross",
            "src",
            "right",
            "c",
            "left",
            Routing: "straight"
        );

        var report = DiagramGeometryAnalyzer.Analyze(
            [frame, a, b, obstacle, src, c],
            [crossingConn]
        );

        Assert.IsTrue(report.Diagnostics.HasIssues);
        Assert.HasCount(1, report.Diagnostics.OverlappingShapes);
        Assert.AreEqual("a", report.Diagnostics.OverlappingShapes[0].ShapeIdA);
        Assert.AreEqual("b", report.Diagnostics.OverlappingShapes[0].ShapeIdB);
        Assert.AreEqual(40, report.Diagnostics.OverlappingShapes[0].OverlapWidth);
        Assert.AreEqual(60, report.Diagnostics.OverlappingShapes[0].OverlapHeight);

        Assert.HasCount(1, report.Diagnostics.ConnectorShapeCrossings);
        Assert.AreEqual("c-cross", report.Diagnostics.ConnectorShapeCrossings[0].ConnectionId);
        Assert.AreEqual("obstacle", report.Diagnostics.ConnectorShapeCrossings[0].ShapeId);
    }

    [TestMethod]
    public void Analyze_FlagsSharedConnectorTrunksWhileAllowingSharedAnchorStubs()
    {
        var p1 = new CanvasShapeDto("p1", "rectangle", 100, 100, 120, 60, "#fff", "#000", 2);
        var p2 = new CanvasShapeDto("p2", "rectangle", 400, 100, 120, 60, "#fff", "#000", 2);
        var t1 = new CanvasShapeDto("t1", "rectangle", 400, 240, 120, 60, "#fff", "#000", 2);
        var t2 = new CanvasShapeDto("t2", "rectangle", 100, 240, 120, 60, "#fff", "#000", 2);

        // Unseparated crossing bottom->top connectors share horizontal trunk at Y = 200
        var c1 = new CanvasConnectionDto("c1", "p1", "bottom", "t1", "top", Routing: "orthogonal");
        var c2 = new CanvasConnectionDto("c2", "p2", "bottom", "t2", "top", Routing: "orthogonal");

        var sharedReport = DiagramGeometryAnalyzer.Analyze([p1, p2, t1, t2], [c1, c2]);
        Assert.IsTrue(sharedReport.Diagnostics.HasIssues);
        Assert.IsNotEmpty(sharedReport.Diagnostics.SharedConnectorTrunks);
        Assert.AreEqual(
            "horizontal",
            sharedReport.Diagnostics.SharedConnectorTrunks[0].Orientation
        );

        // Two edges fanning out from the same anchor with separated horizontal lanes should NOT flag anchor stub overlap
        var root = new CanvasShapeDto("root", "rectangle", 250, 100, 120, 60, "#fff", "#000", 2);
        var leftChild = new CanvasShapeDto("lc", "rectangle", 100, 240, 120, 60, "#fff", "#000", 2);
        var rightChild = new CanvasShapeDto(
            "rc",
            "rectangle",
            420,
            240,
            120,
            60,
            "#fff",
            "#000",
            2
        );

        var eLeft = new CanvasConnectionDto(
            "eLeft",
            "root",
            "bottom",
            "lc",
            "top",
            Routing: "orthogonal",
            Waypoints: [new CanvasPointDto(310, 180), new CanvasPointDto(160, 180)]
        );
        var eRight = new CanvasConnectionDto(
            "eRight",
            "root",
            "bottom",
            "rc",
            "top",
            Routing: "orthogonal",
            Waypoints: [new CanvasPointDto(310, 188), new CanvasPointDto(480, 188)]
        );

        var cleanFanoutReport = DiagramGeometryAnalyzer.Analyze(
            [root, leftChild, rightChild],
            [eLeft, eRight]
        );
        Assert.IsEmpty(cleanFanoutReport.Diagnostics.SharedConnectorTrunks);
    }

    [TestMethod]
    public void Analyze_DistributesMultiplePortsAlongSamePerimeterSideWithoutOverlap()
    {
        var hub = new CanvasShapeDto("hub", "rectangle", 100, 100, 140, 120, "#fff", "#000", 2);
        var topTarget = new CanvasShapeDto("t1", "rectangle", 400, 20, 120, 60, "#fff", "#000", 2);
        var midTarget = new CanvasShapeDto("t2", "rectangle", 400, 130, 120, 60, "#fff", "#000", 2);
        var botTarget = new CanvasShapeDto("t3", "rectangle", 400, 240, 120, 60, "#fff", "#000", 2);

        var c1 = new CanvasConnectionDto("c1", "hub", "right", "t1", "left", Routing: "orthogonal");
        var c2 = new CanvasConnectionDto("c2", "hub", "right", "t2", "left", Routing: "orthogonal");
        var c3 = new CanvasConnectionDto("c3", "hub", "right", "t3", "left", Routing: "orthogonal");

        var report = DiagramGeometryAnalyzer.Analyze(
            [hub, topTarget, midTarget, botTarget],
            [c1, c2, c3]
        );

        var y1 = report.ConnectionRoutes.Single(r => r.Id == "c1").StartPoint.Y;
        var y2 = report.ConnectionRoutes.Single(r => r.Id == "c2").StartPoint.Y;
        var y3 = report.ConnectionRoutes.Single(r => r.Id == "c3").StartPoint.Y;

        Assert.IsLessThan(y2, y1);
        Assert.IsLessThan(y3, y2);
        Assert.IsEmpty(report.Diagnostics.SharedConnectorTrunks);
    }

    [TestMethod]
    public void Analyze_SmartOrthogonalRouterAvoidsBlockingObstacleWithZeroCrossings()
    {
        var src = new CanvasShapeDto("src", "rectangle", 100, 200, 120, 80, "#fff", "#000", 2);
        var blocker = new CanvasShapeDto(
            "blocker",
            "rectangle",
            340,
            190,
            120,
            100,
            "#fff",
            "#000",
            2
        );
        var dst = new CanvasShapeDto("dst", "rectangle", 580, 200, 120, 80, "#fff", "#000", 2);

        var conn = new CanvasConnectionDto(
            "c-smart",
            "src",
            "right",
            "dst",
            "left",
            Routing: "orthogonal"
        );
        var report = DiagramGeometryAnalyzer.Analyze([src, blocker, dst], [conn]);

        var route = report.ConnectionRoutes.Single(r => r.Id == "c-smart");
        Assert.IsGreaterThan(4, route.RoutePoints.Count);
        Assert.IsEmpty(report.Diagnostics.ConnectorShapeCrossings);
    }

    [TestMethod]
    public void Analyze_CurvedSelfLoopAndCurvedDiagnosticsMatchBezierCurve()
    {
        var node = new CanvasShapeDto("n1", "rectangle", 200, 200, 140, 80, "#fff", "#000", 2);
        var selfCurved = new CanvasConnectionDto(
            "loop-c",
            "n1",
            "right",
            "n1",
            "bottom",
            Routing: "curved"
        );

        var s1 = new CanvasShapeDto("s1", "rectangle", 100, 400, 120, 80, "#fff", "#000", 2);
        var s2 = new CanvasShapeDto("s2", "rectangle", 100, 700, 120, 80, "#fff", "#000", 2);
        // Curve exits 'right' of s1 (220, 440) and enters 'right' of s2 (220, 740), bowing rightward to ~298.75 at y=590
        var middleChordBox = new CanvasShapeDto(
            "chord-box",
            "rectangle",
            180,
            550,
            80,
            80,
            "#fff",
            "#000",
            2
        );
        var rightArcBox = new CanvasShapeDto(
            "arc-box",
            "rectangle",
            275,
            550,
            80,
            80,
            "#fff",
            "#000",
            2
        );
        var bowedCurve = new CanvasConnectionDto(
            "c-bow",
            "s1",
            "right",
            "s2",
            "right",
            Routing: "curved"
        );

        var shapeMap = new[] { node, s1, s2, middleChordBox, rightArcBox }.ToDictionary(s => s.Id);
        var loopComputed = DiagramGeometryAnalyzer.ComputeConnectionRoute(selfCurved, shapeMap);
        Assert.IsNotNull(loopComputed);
        StringAssert.Contains(loopComputed.Value.Path, " C ");
        Assert.IsGreaterThan(node.X + node.Width, loopComputed.Value.Route.Bounds.Right);

        // Curve bows rightward around x ~ 298.75: hits rightArcBox cleanly and misses middleChordBox
        var report = DiagramGeometryAnalyzer.Analyze(
            [s1, s2, middleChordBox, rightArcBox],
            [bowedCurve]
        );
        var crossings = report.Diagnostics.ConnectorShapeCrossings;
        Assert.IsFalse(crossings.Any(c => c.ShapeId == "chord-box"));
        Assert.IsTrue(crossings.Any(c => c.ShapeId == "arc-box"));
    }
}
