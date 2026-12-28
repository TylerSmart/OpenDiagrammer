using App.Core.Boards;
using App.Core.Exceptions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Core.UnitTests;

[TestClass]
public sealed class ThinkModeSynthesizerTests
{
    [TestMethod]
    public void Synthesize_AutoClustersBySharedKeywordsAndSortsByVotesDescending()
    {
        var shapes = new List<CanvasShapeDto>
        {
            new(
                "s1",
                "sticky-note",
                0,
                0,
                120,
                120,
                "var(--canvas-color-amber-fill)",
                "var(--canvas-color-amber-stroke)",
                2,
                "Redis caching latency",
                Votes: new Dictionary<string, int> { ["alice"] = 1 }
            ),
            new(
                "s2",
                "sticky-note",
                150,
                0,
                120,
                120,
                "var(--canvas-color-amber-fill)",
                "var(--canvas-color-amber-stroke)",
                2,
                "API caching improvements",
                Votes: new Dictionary<string, int> { ["alice"] = 2, ["bob"] = 2 }
            ),
            new(
                "s3",
                "sticky-note",
                300,
                0,
                120,
                120,
                "var(--canvas-color-pink-fill)",
                "var(--canvas-color-pink-stroke)",
                2,
                "Mobile dark mode polish",
                Votes: new Dictionary<string, int> { ["bob"] = 1 }
            ),
        };

        var result = ThinkModeSynthesizer.Synthesize(
            shapes,
            [],
            new SynthesizeThinkModeRequest(ApplyClusterColors: true)
        );

        Assert.HasCount(2, result.Clusters);
        var cachingCluster = result.Clusters.First(c =>
            c.Title.Contains("Caching", StringComparison.OrdinalIgnoreCase)
        );
        Assert.HasCount(2, cachingCluster.StickyNoteIds);
        Assert.AreEqual("s2", cachingCluster.StickyNoteIds[0]); // 4 votes first
        Assert.AreEqual("s1", cachingCluster.StickyNoteIds[1]); // 1 vote second
        Assert.AreEqual(5, cachingCluster.TotalVotes);
        Assert.AreEqual("s2", result.TopVotedIdeas[0].ShapeId);
        Assert.AreEqual(4, result.TopVotedIdeas[0].VoteCount);

        // Re-run is idempotent on synthesis frames
        var rerun = ThinkModeSynthesizer.Synthesize(result.Shapes, result.Connections);
        Assert.AreEqual(
            result.Shapes.Count(s => s.Type == "frame"),
            rerun.Shapes.Count(s => s.Type == "frame")
        );
    }

    [TestMethod]
    public void Synthesize_WithExplicitClusters_GroupsLeftoverIntoOtherIdeas()
    {
        var shapes = new List<CanvasShapeDto>
        {
            new("a", "sticky-note", 0, 0, 120, 120, "#fff", "#000", 2, "Note A"),
            new("b", "sticky-note", 0, 0, 120, 120, "#fff", "#000", 2, "Note B"),
        };

        var result = ThinkModeSynthesizer.Synthesize(
            shapes,
            [],
            new SynthesizeThinkModeRequest(
                Clusters: [new ThinkModeClusterInput("Priority 1", ["a"], "green")]
            )
        );

        Assert.HasCount(2, result.Clusters);
        Assert.AreEqual("Priority 1", result.Clusters[0].Title);
        Assert.AreEqual("Other Ideas", result.Clusters[1].Title);
    }

    [TestMethod]
    public void Synthesize_NoStickyNotes_ThrowsDomainValidationException()
    {
        Assert.Throws<DomainValidationException>(() => ThinkModeSynthesizer.Synthesize([], []));
    }
}
