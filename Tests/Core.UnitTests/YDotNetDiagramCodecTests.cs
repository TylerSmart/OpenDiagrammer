using App.Core.Boards;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using YDotNet.Document;
using YDotNet.Document.Cells;
using YDotNet.Document.Options;

namespace App.Core.UnitTests;

[TestClass]
[DoNotParallelize]
public sealed class YDotNetDiagramCodecTests
{
    private readonly IYDotNetDiagramCodec _codec = new YDotNetDiagramCodec();

    [TestMethod]
    public void ApplyDiagramTransform_AndReadDiagram_RoundTripsShapesAndConnections()
    {
        var shape1 = new CanvasShapeDto(
            Id: "s1",
            Type: "flowchart-process",
            X: 100,
            Y: 120,
            Width: 160,
            Height: 70,
            FillColor: "var(--canvas-color-blue-fill)",
            StrokeColor: "var(--canvas-color-blue-stroke)",
            StrokeWidth: 2,
            Text: "Process Request",
            TextAlign: "center",
            VerticalAlign: "middle",
            FontSize: 14,
            IsBold: true,
            ZIndex: 1
        );
        var shape2 = new CanvasShapeDto(
            Id: "s2",
            Type: "sticky-note",
            X: 380,
            Y: 120,
            Width: 140,
            Height: 120,
            FillColor: "var(--canvas-color-amber-fill)",
            StrokeColor: "var(--canvas-color-amber-stroke)",
            StrokeWidth: 2,
            Text: "Check logs",
            AuthorName: "alice",
            ShowAuthor: true,
            ZIndex: 2
        );
        var conn1 = new CanvasConnectionDto(
            Id: "c1",
            SourceShapeId: "s1",
            SourceAnchor: "right",
            TargetShapeId: "s2",
            TargetAnchor: "left",
            Routing: "orthogonal",
            StrokeColor: "var(--canvas-color-blue-stroke)",
            StrokeWidth: 2,
            Pattern: "dashed",
            EndMarker: "arrow",
            Text: "triggers",
            Waypoints: [new CanvasPointDto(290, 155)]
        );

        var created = _codec.ApplyDiagramTransform(
            existingCrdtState: null,
            fallbackCanvasDataJson: null,
            (_, _) => ([shape1, shape2], [conn1])
        );

        Assert.IsNotEmpty(created.FullCrdtState);
        Assert.IsNotEmpty(created.DeltaCrdtUpdate);
        StringAssert.Contains(created.CanvasDataJson, "Process Request");

        var decoded = _codec.ReadDiagram(created.FullCrdtState);
        Assert.HasCount(2, decoded.Shapes);
        Assert.HasCount(1, decoded.Connections);
        Assert.AreEqual("Process Request", decoded.Shapes[0].Text);
        Assert.AreEqual("alice", decoded.Shapes[1].AuthorName);
        Assert.IsTrue(decoded.Shapes[1].ShowAuthor);
        Assert.AreEqual("triggers", decoded.Connections[0].Text);
        Assert.IsNotNull(decoded.Connections[0].Waypoints);
        Assert.HasCount(1, decoded.Connections[0].Waypoints!);
        Assert.AreEqual(290, decoded.Connections[0].Waypoints![0].X);
    }

    [TestMethod]
    public void ApplyDiagramTransform_DeletesGenerateTombstoneUpdatesInReplicaDoc()
    {
        var initial = _codec.ApplyDiagramTransform(
            null,
            null,
            (_, _) =>
                (
                    [
                        new CanvasShapeDto(
                            "a",
                            "rectangle",
                            10,
                            10,
                            120,
                            80,
                            "#fff",
                            "#000",
                            2,
                            "A",
                            ZIndex: 1
                        ),
                        new CanvasShapeDto(
                            "b",
                            "rectangle",
                            250,
                            10,
                            120,
                            80,
                            "#fff",
                            "#000",
                            2,
                            "B",
                            ZIndex: 2
                        ),
                    ],
                    [new CanvasConnectionDto("c1", "a", "right", "b", "left")]
                )
        );

        // Replica receives initial state
        using var replica = new Doc();
        using (var tx = replica.WriteTransaction())
        {
            tx!.ApplyV1(initial.FullCrdtState);
        }

        // Delete shape "b" and connection "c1"
        var deleted = _codec.ApplyDiagramTransform(
            initial.FullCrdtState,
            initial.CanvasDataJson,
            (shapes, _) => (shapes.Where(s => s.Id == "a").ToList(), [])
        );

        Assert.IsNotEmpty(deleted.DeltaCrdtUpdate);

        // Apply only the delta update to the replica and verify tombstones removed "b" and "c1"
        using (var tx = replica.WriteTransaction())
        {
            tx!.ApplyV1(deleted.DeltaCrdtUpdate);
            var fullMerged = tx.StateDiffV1([0])!;
            var replicaView = _codec.ReadDiagram(fullMerged);
            Assert.HasCount(1, replicaView.Shapes);
            Assert.AreEqual("a", replicaView.Shapes[0].Id);
            Assert.HasCount(0, replicaView.Connections);
        }
    }

    [TestMethod]
    public void ReadDiagram_HandlesLongNumericFieldsFromJsYjs()
    {
        using var doc = new Doc();
        var shapesMap = doc.Map("shapes");
        byte[] encoded;
        using (var tx = doc.WriteTransaction())
        {
            using var id = Input.String("js-1");
            using var type = Input.String("rectangle");
            using var x = Input.Long(150);
            using var y = Input.Long(220);
            using var w = Input.Long(120);
            using var h = Input.Long(80);
            using var fill = Input.String("#ffffff");
            using var stroke = Input.String("#333333");
            using var sw = Input.Long(2);
            using var z = Input.Long(3);
            using var obj = Input.Object(
                new Dictionary<string, Input>
                {
                    ["id"] = id,
                    ["type"] = type,
                    ["x"] = x,
                    ["y"] = y,
                    ["width"] = w,
                    ["height"] = h,
                    ["fillColor"] = fill,
                    ["strokeColor"] = stroke,
                    ["strokeWidth"] = sw,
                    ["zIndex"] = z,
                }
            );
            shapesMap.Insert(tx!, "js-1", obj);
            encoded = tx!.StateDiffV1([0])!;
        }

        var diagram = _codec.ReadDiagram(encoded);
        Assert.HasCount(1, diagram.Shapes);
        Assert.AreEqual(150, diagram.Shapes[0].X);
        Assert.AreEqual(220, diagram.Shapes[0].Y);
        Assert.AreEqual(3, diagram.Shapes[0].ZIndex);
    }

    [TestMethod]
    public void ApplyDiagramTransform_EncodesNumericFieldsAsDoubleForJsYjsCompatibility()
    {
        var shape = new CanvasShapeDto(
            Id: "shape-double",
            Type: "rectangle",
            X: 100,
            Y: 200,
            Width: 160,
            Height: 80,
            FillColor: "#ffffff",
            StrokeColor: "#333333",
            StrokeWidth: 2,
            Text: "Node",
            ZIndex: 3
        );

        var result = _codec.ApplyDiagramTransform(null, null, (_, _) => ([shape], []));

        using var doc = new Doc(new DocOptions { Id = 2002 });
        var shapesMap = doc.Map("shapes");
        using var tx = doc.WriteTransaction()!;
        tx.ApplyV1(result.FullCrdtState);

        var entry = shapesMap.Get(tx, "shape-double");
        Assert.IsNotNull(entry);
        Assert.AreEqual(OutputTag.Map, entry.Tag);

        var zIndexOutput = entry.Map.Get(tx, "zIndex");
        Assert.IsNotNull(zIndexOutput);
        Assert.AreEqual(OutputTag.Double, zIndexOutput.Tag);
        Assert.AreEqual(3.0, zIndexOutput.Double);
    }

    [TestMethod]
    public void ApplyDiagramTransform_PatchesNestedMapFieldsWithoutClobberingSiblingFields()
    {
        var baseShape = new CanvasShapeDto(
            Id: "s-merge",
            Type: "rectangle",
            X: 100,
            Y: 100,
            Width: 160,
            Height: 80,
            FillColor: "#ffffff",
            StrokeColor: "#333333",
            StrokeWidth: 2,
            Text: "Initial",
            VerticalAlign: "middle",
            ZIndex: 1
        );

        var initial = _codec.ApplyDiagramTransform(null, null, (_, _) => ([baseShape], []));

        // Peer A updates only text in a nested Y.Map
        var peerADelta = _codec.ApplyDiagramTransform(
            initial.FullCrdtState,
            initial.CanvasDataJson,
            (shapes, conns) =>
                (shapes.Select(s => s with { Text = "Peer A Label" }).ToList(), conns)
        );

        // Peer B concurrently updates only x/y/verticalAlign from the same base state
        var peerBDelta = _codec.ApplyDiagramTransform(
            initial.FullCrdtState,
            initial.CanvasDataJson,
            (shapes, conns) =>
                (
                    shapes.Select(s => s with { X = 320, Y = 240, VerticalAlign = "top" }).ToList(),
                    conns
                )
        );

        var merger = new YDotNetCrdtMergeService();
        var merged = merger.MergeUpdate(peerADelta.FullCrdtState, peerBDelta.DeltaCrdtUpdate);
        var decoded = _codec.ReadDiagram(merged);

        Assert.HasCount(1, decoded.Shapes);
        Assert.AreEqual("Peer A Label", decoded.Shapes[0].Text);
        Assert.AreEqual(320, decoded.Shapes[0].X);
        Assert.AreEqual(240, decoded.Shapes[0].Y);
        Assert.AreEqual("top", decoded.Shapes[0].VerticalAlign);
    }

    [TestMethod]
    public void ApplyDiagramTransform_RoundTripsGranularStylesErTableImageAndMarkers()
    {
        var erShape = new CanvasShapeDto(
            Id: "er-1",
            Type: "er-table",
            X: 100,
            Y: 120,
            Width: 220,
            Height: 150,
            FillColor: "transparent",
            StrokeColor: "#2563eb",
            StrokeWidth: 3,
            Text: "Orders\n---\nPK id: uuid\nFK user_id: uuid",
            ZIndex: 1,
            StrokePattern: "dashed",
            TextColor: "#1d4ed8"
        );
        var imgShape = new CanvasShapeDto(
            Id: "img-1",
            Type: "image",
            X: 400,
            Y: 120,
            Width: 160,
            Height: 120,
            FillColor: "transparent",
            StrokeColor: "transparent",
            StrokeWidth: 0,
            ZIndex: 2,
            StrokePattern: "dotted",
            ImageUrl: "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg=="
        );
        var conn = new CanvasConnectionDto(
            Id: "c-erd",
            SourceShapeId: "er-1",
            SourceAnchor: "right",
            TargetShapeId: "img-1",
            TargetAnchor: "left",
            Routing: "orthogonal",
            StartMarker: "hollow-diamond",
            EndMarker: "crow-many"
        );

        var encoded = _codec.ApplyDiagramTransform(
            null,
            null,
            (_, _) => ([erShape, imgShape], [conn])
        );
        var decoded = _codec.ReadDiagram(encoded.FullCrdtState);

        Assert.HasCount(2, decoded.Shapes);
        var decodedEr = decoded.Shapes.Single(s => s.Id == "er-1");
        Assert.AreEqual("dashed", decodedEr.StrokePattern);
        Assert.AreEqual("#1d4ed8", decodedEr.TextColor);
        Assert.AreEqual("transparent", decodedEr.FillColor);

        var decodedImg = decoded.Shapes.Single(s => s.Id == "img-1");
        Assert.AreEqual("dotted", decodedImg.StrokePattern);
        Assert.AreEqual(imgShape.ImageUrl, decodedImg.ImageUrl);

        Assert.HasCount(1, decoded.Connections);
        Assert.AreEqual("hollow-diamond", decoded.Connections[0].StartMarker);
        Assert.AreEqual("crow-many", decoded.Connections[0].EndMarker);
    }

    [TestMethod]
    public void ApplyDiagramTransform_RoundTripsAndClearsC4DrillDownLinks()
    {
        var linkedBoardId = Guid.NewGuid().ToString("D");
        var shape = new CanvasShapeDto(
            Id: "svc-1",
            Type: "rounded-rectangle",
            X: 100,
            Y: 100,
            Width: 160,
            Height: 80,
            FillColor: "var(--canvas-color-blue-fill)",
            StrokeColor: "var(--canvas-color-blue-stroke)",
            StrokeWidth: 2,
            Text: "Orders Service",
            ZIndex: 1,
            LinkBoardId: linkedBoardId,
            LinkFrameId: "frame-api",
            ExternalUrl: "https://docs.example.com/orders"
        );

        var created = _codec.ApplyDiagramTransform(null, null, (_, _) => ([shape], []));
        var decoded = _codec.ReadDiagram(created.FullCrdtState);

        Assert.HasCount(1, decoded.Shapes);
        Assert.AreEqual(linkedBoardId, decoded.Shapes[0].LinkBoardId);
        Assert.AreEqual("frame-api", decoded.Shapes[0].LinkFrameId);
        Assert.AreEqual("https://docs.example.com/orders", decoded.Shapes[0].ExternalUrl);

        var cleared = _codec.ApplyDiagramTransform(
            created.FullCrdtState,
            created.CanvasDataJson,
            (shapes, conns) =>
                (
                    shapes
                        .Select(s =>
                            s with
                            {
                                LinkBoardId = null,
                                LinkFrameId = null,
                                ExternalUrl = null,
                            }
                        )
                        .ToList(),
                    conns
                )
        );
        var decodedCleared = _codec.ReadDiagram(cleared.FullCrdtState);
        Assert.IsNull(decodedCleared.Shapes[0].LinkBoardId);
        Assert.IsNull(decodedCleared.Shapes[0].LinkFrameId);
        Assert.IsNull(decodedCleared.Shapes[0].ExternalUrl);
    }

    [TestMethod]
    public void ApplyDiagramTransform_ReplaceExistingDeletesRoundTripAcrossFreshReplicas()
    {
        for (var iteration = 0; iteration < 10; iteration++)
        {
            var old1 = new CanvasShapeDto(
                $"old-1-{iteration}",
                "er-table",
                100,
                100,
                200,
                120,
                "#fff",
                "#000",
                2,
                "users\n---\nPK id: uuid",
                ZIndex: 1
            );
            var old2 = new CanvasShapeDto(
                $"old-2-{iteration}",
                "er-table",
                400,
                100,
                200,
                120,
                "#fff",
                "#000",
                2,
                "orders\n---\nPK id: uuid",
                ZIndex: 2
            );
            var oldConn = new CanvasConnectionDto(
                $"fk-{iteration}",
                old1.Id,
                "right",
                old2.Id,
                "left"
            );
            var replacement = new CanvasShapeDto(
                $"new-{iteration}",
                "rounded-rectangle",
                100,
                100,
                160,
                80,
                "#fff",
                "#000",
                2,
                "api",
                ZIndex: 1
            );

            var s1 = _codec.ApplyDiagramTransform(null, null, (_, _) => ([old1, old2], [oldConn]));
            var s2 = _codec.ApplyDiagramTransform(
                s1.FullCrdtState,
                s1.CanvasDataJson,
                (_, _) => ([replacement], [])
            );

            using (var replicaFull = new Doc())
            using (var tx = replicaFull.WriteTransaction())
            {
                tx!.ApplyV1(s1.FullCrdtState);
                tx.ApplyV1(s2.FullCrdtState);
                var merged = tx.StateDiffV1([0])!;
                var view = _codec.ReadDiagram(merged);
                Assert.HasCount(1, view.Shapes, $"Full merge failed on iteration {iteration}");
                Assert.AreEqual(replacement.Id, view.Shapes[0].Id);
                Assert.HasCount(0, view.Connections);
            }

            using (var replicaDelta = new Doc())
            using (var tx = replicaDelta.WriteTransaction())
            {
                tx!.ApplyV1(s1.FullCrdtState);
                tx.ApplyV1(s2.DeltaCrdtUpdate);
                var merged = tx.StateDiffV1([0])!;
                var view = _codec.ReadDiagram(merged);
                Assert.HasCount(1, view.Shapes, $"Delta merge failed on iteration {iteration}");
                Assert.AreEqual(replacement.Id, view.Shapes[0].Id);
                Assert.HasCount(0, view.Connections);
            }
        }
    }

    [TestMethod]
    public void ApplyDiagramTransform_RoundTripsAndClearsStickyVotesMap()
    {
        var sticky = new CanvasShapeDto(
            Id: "sticky-vote-1",
            Type: "sticky-note",
            X: 100,
            Y: 100,
            Width: 120,
            Height: 120,
            FillColor: "#fffbeb",
            StrokeColor: "#d97706",
            StrokeWidth: 2,
            Text: "Caching Idea",
            ZIndex: 1,
            Votes: new Dictionary<string, int> { ["alice"] = 2, ["bob"] = 1 }
        );

        var created = _codec.ApplyDiagramTransform(null, null, (_, _) => ([sticky], []));
        var decoded = _codec.ReadDiagram(created.FullCrdtState);

        Assert.IsNotNull(decoded.Shapes[0].Votes);
        Assert.AreEqual(2, decoded.Shapes[0].Votes!["alice"]);
        Assert.AreEqual(1, decoded.Shapes[0].Votes!["bob"]);

        var cleared = _codec.ApplyDiagramTransform(
            created.FullCrdtState,
            created.CanvasDataJson,
            (shapes, conns) => (shapes.Select(s => s with { Votes = null }).ToList(), conns)
        );
        var decodedCleared = _codec.ReadDiagram(cleared.FullCrdtState);
        Assert.IsNull(decodedCleared.Shapes[0].Votes);
    }
}
