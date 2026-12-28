using App.Core.Boards;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class DiagramLayoutEngineTests
{
    [TestMethod]
    public void ApplyLayout_TopToBottomAndLeftToRight_OrdersLayersWithoutOverlap()
    {
        var shapes = new List<CanvasShapeDto>
        {
            new(
                "start",
                "flowchart-terminal",
                0,
                0,
                130,
                60,
                "#fff",
                "#000",
                2,
                "Start",
                ZIndex: 1
            ),
            new(
                "step1",
                "flowchart-process",
                0,
                0,
                140,
                70,
                "#fff",
                "#000",
                2,
                "Validate",
                ZIndex: 2
            ),
            new(
                "step2",
                "flowchart-process",
                0,
                0,
                140,
                70,
                "#fff",
                "#000",
                2,
                "Persist",
                ZIndex: 3
            ),
            new("end", "flowchart-terminal", 0, 0, 130, 60, "#fff", "#000", 2, "Done", ZIndex: 4),
        };
        var conns = new List<CanvasConnectionDto>
        {
            new("c1", "start", "bottom", "step1", "top"),
            new("c2", "start", "bottom", "step2", "top"),
            new("c3", "step1", "bottom", "end", "top"),
            new("c4", "step2", "bottom", "end", "top"),
        };

        var (tbShapes, tbConns) = DiagramLayoutEngine.ApplyLayout(
            shapes,
            conns,
            DiagramLayoutMode.TopToBottom
        );

        var tbMap = tbShapes.ToDictionary(s => s.Id);
        Assert.IsLessThan(tbMap["step1"].Y, tbMap["start"].Y);
        Assert.AreEqual(tbMap["step1"].Y, tbMap["step2"].Y);
        Assert.IsGreaterThan(tbMap["step1"].Y, tbMap["end"].Y);
        Assert.AreNotEqual(tbMap["step1"].X, tbMap["step2"].X);
        Assert.IsFalse(ShapesOverlap(tbMap["step1"], tbMap["step2"]));
        Assert.AreEqual("bottom", tbConns[0].SourceAnchor);
        Assert.AreEqual("top", tbConns[0].TargetAnchor);

        var (lrShapes, lrConns) = DiagramLayoutEngine.ApplyLayout(
            shapes,
            conns,
            DiagramLayoutMode.LeftToRight
        );
        var lrMap = lrShapes.ToDictionary(s => s.Id);
        Assert.IsLessThan(lrMap["step1"].X, lrMap["start"].X);
        Assert.AreEqual(lrMap["step1"].X, lrMap["step2"].X);
        Assert.IsGreaterThan(lrMap["step1"].X, lrMap["end"].X);
        Assert.AreEqual("right", lrConns[0].SourceAnchor);
        Assert.AreEqual("left", lrConns[0].TargetAnchor);
    }

    [TestMethod]
    public void ApplyLayout_WithCyclesAndFrames_WrapsContainedShapesAndHandlesCycles()
    {
        var shapes = new List<CanvasShapeDto>
        {
            new("f1", "frame", 0, 0, 800, 600, "transparent", "#888", 2, "Backend", ZIndex: 0),
            new("a", "rounded-rectangle", 0, 0, 140, 80, "#fff", "#000", 2, "API", ZIndex: 1),
            new("b", "rounded-rectangle", 0, 0, 140, 80, "#fff", "#000", 2, "Worker", ZIndex: 2),
        };
        var conns = new List<CanvasConnectionDto>
        {
            new("c1", "a", "right", "b", "left"),
            new("c2", "b", "left", "a", "right"),
        };
        var assignments = new Dictionary<string, string> { ["a"] = "f1", ["b"] = "f1" };
        var autoFrames = new HashSet<string> { "f1" };

        var (laidOut, _) = DiagramLayoutEngine.ApplyLayout(
            shapes,
            conns,
            DiagramLayoutMode.LeftToRight,
            explicitFrameAssignments: assignments,
            autoSizedFrameIds: autoFrames
        );

        var map = laidOut.ToDictionary(s => s.Id);
        var frame = map["f1"];
        Assert.AreEqual(0, frame.ZIndex);
        Assert.IsGreaterThanOrEqualTo(frame.X, map["a"].X);
        Assert.IsGreaterThanOrEqualTo(frame.Y, map["a"].Y);
        Assert.IsLessThanOrEqualTo(frame.X + frame.Width, map["b"].X + map["b"].Width);
        Assert.IsLessThanOrEqualTo(frame.Y + frame.Height, map["b"].Y + map["b"].Height);
    }

    [TestMethod]
    public void ApplyLayout_Grid_ArrangesNodesWithoutOverlap()
    {
        var shapes = Enumerable
            .Range(1, 5)
            .Select(i => new CanvasShapeDto(
                $"n{i}",
                "sticky-note",
                0,
                0,
                120,
                120,
                "#fff",
                "#000",
                2,
                $"Note {i}",
                ZIndex: i
            ))
            .ToList();

        var (gridShapes, _) = DiagramLayoutEngine.ApplyLayout(shapes, [], DiagramLayoutMode.Grid);

        for (var i = 0; i < gridShapes.Count; i++)
        {
            for (var j = i + 1; j < gridShapes.Count; j++)
            {
                Assert.IsFalse(ShapesOverlap(gridShapes[i], gridShapes[j]));
            }
        }
    }

    [TestMethod]
    public void ApplyLayout_SeparatesCrossingAndOverlappingOrthogonalTrunks()
    {
        var shapes = new List<CanvasShapeDto>
        {
            new("a", "rectangle", 0, 0, 120, 60, "#fff", "#000", 2, "A", ZIndex: 1),
            new("b", "rectangle", 0, 0, 120, 60, "#fff", "#000", 2, "B", ZIndex: 2),
            new("t1", "rectangle", 0, 0, 120, 60, "#fff", "#000", 2, "T1", ZIndex: 3),
            new("t2", "rectangle", 0, 0, 120, 60, "#fff", "#000", 2, "T2", ZIndex: 4),
            new("t3", "rectangle", 0, 0, 120, 60, "#fff", "#000", 2, "T3", ZIndex: 5),
        };
        var conns = new List<CanvasConnectionDto>
        {
            new("c-at1", "a", "bottom", "t1", "top", Routing: "orthogonal"),
            new("c-at2", "a", "bottom", "t2", "top", Routing: "orthogonal"),
            new("c-at3", "a", "bottom", "t3", "top", Routing: "orthogonal"),
            new("c-bt1", "b", "bottom", "t1", "top", Routing: "orthogonal"),
            new("c-bt2", "b", "bottom", "t2", "top", Routing: "orthogonal"),
            new("c-bt3", "b", "bottom", "t3", "top", Routing: "orthogonal"),
        };

        var (laidShapes, laidConns) = DiagramLayoutEngine.ApplyLayout(
            shapes,
            conns,
            DiagramLayoutMode.TopToBottom,
            horizontalSpacing: 80,
            verticalSpacing: 140
        );

        var report = DiagramGeometryAnalyzer.Analyze(laidShapes, laidConns);
        Assert.IsEmpty(report.Diagnostics.OverlappingShapes);
        Assert.IsEmpty(
            report.Diagnostics.SharedConnectorTrunks,
            global::System.Text.Json.JsonSerializer.Serialize(report)
        );
        Assert.IsEmpty(report.Diagnostics.ConnectorShapeCrossings);

        var rAt3 = report.ConnectionRoutes.Single(r => r.Id == "c-at3");
        var rBt1 = report.ConnectionRoutes.Single(r => r.Id == "c-bt1");
        Assert.IsGreaterThanOrEqualTo(4, rAt3.RoutePoints.Count);
        Assert.IsGreaterThanOrEqualTo(4, rBt1.RoutePoints.Count);
        Assert.AreNotEqual(rAt3.RoutePoints[1].Y, rBt1.RoutePoints[1].Y);
    }

    [TestMethod]
    public void ApplyLayout_SeparatesOneToThreeFanOutTrunks()
    {
        var shapes = new List<CanvasShapeDto>
        {
            new("root", "rectangle", 0, 0, 140, 70, "#fff", "#000", 2, "Root", ZIndex: 1),
            new("peer", "rectangle", 0, 0, 140, 70, "#fff", "#000", 2, "Peer", ZIndex: 2),
            new("c1", "rectangle", 0, 0, 140, 70, "#fff", "#000", 2, "C1", ZIndex: 3),
            new("c2", "rectangle", 0, 0, 140, 70, "#fff", "#000", 2, "C2", ZIndex: 4),
            new("c3", "rectangle", 0, 0, 140, 70, "#fff", "#000", 2, "C3", ZIndex: 5),
            new("c4", "rectangle", 0, 0, 140, 70, "#fff", "#000", 2, "C4", ZIndex: 6),
        };
        var conns = new List<CanvasConnectionDto>
        {
            new("e1", "root", "bottom", "c1", "top", Routing: "orthogonal"),
            new("e2", "root", "bottom", "c2", "top", Routing: "orthogonal"),
            new("e3", "root", "bottom", "c3", "top", Routing: "orthogonal"),
            new("e4", "peer", "bottom", "c4", "top", Routing: "orthogonal"),
        };

        var (laidShapes, laidConns) = DiagramLayoutEngine.ApplyLayout(
            shapes,
            conns,
            DiagramLayoutMode.TopToBottom
        );

        var report = DiagramGeometryAnalyzer.Analyze(laidShapes, laidConns);
        Assert.IsEmpty(report.Diagnostics.SharedConnectorTrunks);
    }

    [TestMethod]
    public void ApplyLayout_SeparatesBidirectionalParallelEdgesAndPreservesCustomWaypoints()
    {
        var customWaypoints = new List<CanvasPointDto> { new(220, 40), new(320, 40) };
        var shapes = new List<CanvasShapeDto>
        {
            new("a", "rectangle", 0, 0, 140, 70, "#fff", "#000", 2, "A", ZIndex: 1),
            new("b", "rectangle", 0, 0, 140, 70, "#fff", "#000", 2, "B", ZIndex: 2),
        };
        var conns = new List<CanvasConnectionDto>
        {
            new("c1", "a", "right", "b", "left", Routing: "orthogonal"),
            new("c2", "b", "left", "a", "right", Routing: "orthogonal"),
            new(
                "c-custom",
                "a",
                "right",
                "b",
                "left",
                Routing: "orthogonal",
                Waypoints: customWaypoints
            ),
        };

        var (laidShapes, laidConns) = DiagramLayoutEngine.ApplyLayout(
            shapes,
            conns,
            DiagramLayoutMode.LeftToRight,
            preserveWaypointsConnectionIds: new HashSet<string>(
                ["c-custom"],
                StringComparer.Ordinal
            )
        );

        var map = laidConns.ToDictionary(c => c.Id);
        Assert.AreEqual(customWaypoints[0], map["c-custom"].Waypoints![0]);

        var report = DiagramGeometryAnalyzer.Analyze(laidShapes, laidConns);
        Assert.IsEmpty(report.Diagnostics.SharedConnectorTrunks);

        var r1 = report.ConnectionRoutes.Single(r => r.Id == "c1");
        var r2 = report.ConnectionRoutes.Single(r => r.Id == "c2");
        Assert.AreNotEqual(r1.StartPoint.Y, r2.StartPoint.Y);
        Assert.AreNotEqual(r1.EndPoint.Y, r2.EndPoint.Y);
        Assert.IsGreaterThanOrEqualTo(10.0, Math.Abs(r1.StartPoint.Y - r2.StartPoint.Y));
    }

    private static bool ShapesOverlap(CanvasShapeDto a, CanvasShapeDto b) =>
        a.X < b.X + b.Width && a.X + a.Width > b.X && a.Y < b.Y + b.Height && a.Y + a.Height > b.Y;
}
