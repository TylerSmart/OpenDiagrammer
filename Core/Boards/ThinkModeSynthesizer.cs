using System.Globalization;
using System.Text.RegularExpressions;
using App.Core.Exceptions;

namespace App.Core.Boards;

public static partial class ThinkModeSynthesizer
{
    public const string SynthFramePrefix = "synth_frame_";

    private static readonly string[] ClusterPalette =
    [
        "blue",
        "teal",
        "purple",
        "amber",
        "green",
        "pink",
    ];

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the",
        "and",
        "for",
        "with",
        "that",
        "this",
        "from",
        "into",
        "have",
        "has",
        "had",
        "will",
        "should",
        "could",
        "would",
        "note",
        "notes",
        "idea",
        "ideas",
        "more",
        "less",
        "make",
        "need",
        "needs",
        "user",
        "users",
        "our",
        "your",
        "about",
        "can",
        "not",
        "but",
        "are",
        "was",
        "were",
        "been",
        "being",
        "all",
        "any",
        "some",
        "each",
        "than",
        "then",
        "when",
        "where",
        "what",
        "which",
        "how",
        "why",
        "also",
        "just",
        "very",
        "really",
    };

    public static (
        IReadOnlyList<CanvasShapeDto> Shapes,
        IReadOnlyList<CanvasConnectionDto> Connections,
        IReadOnlyList<ThinkModeClusterSummaryDto> Clusters,
        IReadOnlyList<ThinkModeVotedIdeaDto> TopVotedIdeas
    ) Synthesize(
        IReadOnlyList<CanvasShapeDto> existingShapes,
        IReadOnlyList<CanvasConnectionDto> existingConnections,
        SynthesizeThinkModeRequest? request = null
    )
    {
        var stickies = existingShapes.Where(s => s.Type == "sticky-note").ToList();
        if (stickies.Count == 0)
        {
            throw new DomainValidationException(
                "No sticky notes found on this board to synthesize.",
                "No sticky notes"
            );
        }

        var stickyMap = stickies.ToDictionary(s => s.Id, StringComparer.Ordinal);
        List<ClusterBucket> buckets;

        if (request?.Clusters is { Count: > 0 })
        {
            buckets = BuildExplicitClusters(request.Clusters, stickies, stickyMap);
        }
        else
        {
            buckets = BuildAutoClusters(stickies);
        }

        // Sort stickies inside each cluster by votes descending, then Id
        foreach (var bucket in buckets)
        {
            bucket.Stickies.Sort(
                (a, b) =>
                {
                    var cmp = GetTotalVotes(b).CompareTo(GetTotalVotes(a));
                    return cmp != 0 ? cmp : string.Compare(a.Id, b.Id, StringComparison.Ordinal);
                }
            );
        }

        // Remove previous synthesis frames so re-running is clean and idempotent
        var preservedShapes = existingShapes
            .Where(s =>
                s.Type != "sticky-note"
                && !(
                    s.Type == "frame" && s.Id.StartsWith(SynthFramePrefix, StringComparison.Ordinal)
                )
            )
            .ToList();

        double baseY = 100;
        if (preservedShapes.Count > 0)
        {
            var maxY = preservedShapes.Max(s => s.Y + s.Height);
            baseY = Math.Round(maxY + 120);
        }

        const double padX = 36;
        const double padTop = 56;
        const double padBottom = 36;
        const double cellGap = 24;
        const double frameGapX = 64;
        const double frameGapY = 80;
        const int maxColsPerRow = 3;

        var layoutItems = buckets
            .Select(
                (bucket, idx) =>
                {
                    var cols = bucket.Stickies.Count == 1 ? 1 : 2;
                    var rows = (int)Math.Ceiling(bucket.Stickies.Count / (double)cols);
                    var noteW = Math.Max(120, bucket.Stickies.Max(s => s.Width));
                    var noteH = Math.Max(120, bucket.Stickies.Max(s => s.Height));
                    var frameW = padX * 2 + cols * noteW + (cols - 1) * cellGap;
                    var frameH = padTop + padBottom + rows * noteH + (rows - 1) * cellGap;
                    var colorId =
                        !string.IsNullOrWhiteSpace(bucket.RequestedColor)
                        && DiagramCatalog.TryResolveColorPreset(
                            bucket.RequestedColor,
                            out var preset
                        )
                        && preset is not null
                            ? preset.Id
                            : ClusterPalette[idx % ClusterPalette.Length];

                    return (
                        Bucket: bucket,
                        Index: idx,
                        Cols: cols,
                        NoteW: noteW,
                        NoteH: noteH,
                        FrameW: frameW,
                        FrameH: frameH,
                        ColorId: colorId
                    );
                }
            )
            .ToList();

        var newFrames = new List<CanvasShapeDto>();
        var repositionedStickies = new List<CanvasShapeDto>();
        var clusterSummaries = new List<ThinkModeClusterSummaryDto>();
        var stickyToClusterTitle = new Dictionary<string, string>(StringComparer.Ordinal);

        double curX = 100;
        double curY = baseY;
        double rowMaxH = 0;
        int colInRow = 0;

        foreach (var item in layoutItems)
        {
            if (colInRow >= maxColsPerRow)
            {
                curX = 100;
                curY += rowMaxH + frameGapY;
                rowMaxH = 0;
                colInRow = 0;
            }

            var frameId = $"{SynthFramePrefix}{item.Index + 1}";
            var colorPreset = DiagramCatalog.ResolveColorPreset(item.ColorId);

            newFrames.Add(
                new CanvasShapeDto(
                    Id: frameId,
                    Type: "frame",
                    X: Math.Round(curX),
                    Y: Math.Round(curY),
                    Width: Math.Round(item.FrameW),
                    Height: Math.Round(item.FrameH),
                    FillColor: "transparent",
                    StrokeColor: colorPreset.StrokeCssVar,
                    StrokeWidth: 2,
                    Text: item.Bucket.Title,
                    ZIndex: 0
                )
            );

            var totalVotes = 0;
            var stickyIds = new List<string>();

            for (var i = 0; i < item.Bucket.Stickies.Count; i++)
            {
                var sticky = item.Bucket.Stickies[i];
                var r = i / item.Cols;
                var c = i % item.Cols;
                var sx = Math.Round(curX + padX + c * (item.NoteW + cellGap));
                var sy = Math.Round(curY + padTop + r * (item.NoteH + cellGap));

                var updated = sticky with
                {
                    X = sx,
                    Y = sy,
                    FillColor =
                        request?.ApplyClusterColors == true
                            ? colorPreset.FillCssVar
                            : sticky.FillColor,
                    StrokeColor =
                        request?.ApplyClusterColors == true
                            ? colorPreset.StrokeCssVar
                            : sticky.StrokeColor,
                };
                repositionedStickies.Add(updated);
                stickyIds.Add(updated.Id);
                stickyToClusterTitle[updated.Id] = item.Bucket.Title;
                totalVotes += GetTotalVotes(updated);
            }

            clusterSummaries.Add(
                new ThinkModeClusterSummaryDto(frameId, item.Bucket.Title, stickyIds, totalVotes)
            );

            curX += item.FrameW + frameGapX;
            rowMaxH = Math.Max(rowMaxH, item.FrameH);
            colInRow++;
        }

        var topVoted = repositionedStickies
            .Select(s => new ThinkModeVotedIdeaDto(
                ShapeId: s.Id,
                Text: DiagramCatalog.NormalizeHtmlToText(s.Text).Trim(),
                VoteCount: GetTotalVotes(s),
                ClusterTitle: stickyToClusterTitle.GetValueOrDefault(s.Id)
            ))
            .OrderByDescending(v => v.VoteCount)
            .ThenBy(v => v.ShapeId, StringComparer.Ordinal)
            .Take(10)
            .ToList();

        var finalShapes = new List<CanvasShapeDto>(
            preservedShapes.Count + newFrames.Count + repositionedStickies.Count
        );
        finalShapes.AddRange(newFrames);
        finalShapes.AddRange(preservedShapes);
        finalShapes.AddRange(repositionedStickies);

        return (finalShapes, existingConnections, clusterSummaries, topVoted);
    }

    private static List<ClusterBucket> BuildExplicitClusters(
        IReadOnlyList<ThinkModeClusterInput> requested,
        List<CanvasShapeDto> stickies,
        Dictionary<string, CanvasShapeDto> stickyMap
    )
    {
        var buckets = new List<ClusterBucket>();
        var assigned = new HashSet<string>(StringComparer.Ordinal);

        foreach (var cluster in requested)
        {
            var title = string.IsNullOrWhiteSpace(cluster.Title)
                ? $"Theme {buckets.Count + 1}"
                : cluster.Title.Trim();
            var list = new List<CanvasShapeDto>();
            foreach (var rawId in cluster.ShapeIds ?? [])
            {
                var id = rawId?.Trim();
                if (string.IsNullOrEmpty(id))
                {
                    continue;
                }
                if (!stickyMap.TryGetValue(id, out var sticky))
                {
                    throw new DomainValidationException(
                        $"Sticky note '{id}' in cluster '{title}' was not found.",
                        "Invalid cluster shape ID"
                    );
                }
                if (assigned.Add(id))
                {
                    list.Add(sticky);
                }
            }
            if (list.Count > 0)
            {
                buckets.Add(new ClusterBucket(title, list, cluster.Color));
            }
        }

        var leftover = stickies.Where(s => !assigned.Contains(s.Id)).ToList();
        if (leftover.Count > 0)
        {
            buckets.Add(new ClusterBucket("Other Ideas", leftover, null));
        }

        return buckets;
    }

    private static List<ClusterBucket> BuildAutoClusters(List<CanvasShapeDto> stickies)
    {
        var keywordsByIdx = stickies.Select(s => ExtractKeywords(s.Text)).ToList();
        var parent = Enumerable.Range(0, stickies.Count).ToArray();

        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }
            return x;
        }

        void Union(int a, int b)
        {
            var ra = Find(a);
            var rb = Find(b);
            if (ra != rb)
            {
                parent[rb] = ra;
            }
        }

        // Union stickies that share any meaningful keyword
        var keywordOwner = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < stickies.Count; i++)
        {
            foreach (var kw in keywordsByIdx[i])
            {
                if (keywordOwner.TryGetValue(kw, out var firstIdx))
                {
                    Union(firstIdx, i);
                }
                else
                {
                    keywordOwner[kw] = i;
                }
            }
        }

        var rawGroups = new Dictionary<int, List<int>>();
        for (var i = 0; i < stickies.Count; i++)
        {
            var root = Find(i);
            if (!rawGroups.TryGetValue(root, out var members))
            {
                members = [];
                rawGroups[root] = members;
            }
            members.Add(i);
        }

        var buckets = new List<ClusterBucket>();
        var singletons = new List<CanvasShapeDto>();

        foreach (var memberIndices in rawGroups.Values)
        {
            if (memberIndices.Count == 1)
            {
                singletons.Add(stickies[memberIndices[0]]);
                continue;
            }

            var freq = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var idx in memberIndices)
            {
                foreach (var kw in keywordsByIdx[idx])
                {
                    freq[kw] = freq.GetValueOrDefault(kw) + 1;
                }
            }

            var topWords = freq.OrderByDescending(kvp => kvp.Value)
                .ThenBy(kvp => kvp.Key, StringComparer.OrdinalIgnoreCase)
                .Take(2)
                .Select(kvp => ToTitleWord(kvp.Key))
                .ToList();

            var title = topWords.Count > 0 ? string.Join(" & ", topWords) : "Theme Group";
            buckets.Add(
                new ClusterBucket(title, memberIndices.Select(i => stickies[i]).ToList(), null)
            );
        }

        if (singletons.Count > 0)
        {
            // Group singletons by matching fill color if >= 2 share a color
            var byColor = singletons.GroupBy(s => s.FillColor ?? string.Empty).ToList();
            var general = new List<CanvasShapeDto>();
            foreach (var grp in byColor)
            {
                if (grp.Count() >= 2 && buckets.Count > 0)
                {
                    var label = InferColorClusterLabel(grp.Key);
                    buckets.Add(new ClusterBucket(label, grp.ToList(), null));
                }
                else
                {
                    general.AddRange(grp);
                }
            }
            if (general.Count > 0)
            {
                buckets.Add(new ClusterBucket("General Ideas", general, null));
            }
        }

        return buckets;
    }

    private static HashSet<string> ExtractKeywords(string? rawText)
    {
        var plain = DiagramCatalog.NormalizeHtmlToText(rawText).ToLowerInvariant();
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in WordRegex().Matches(plain))
        {
            var token = match.Value;
            if (
                token.Length > 4
                && token.EndsWith('s')
                && !token.EndsWith("ss", StringComparison.Ordinal)
            )
            {
                token = token[..^1];
            }
            if (token.Length >= 3 && !StopWords.Contains(token))
            {
                result.Add(token);
            }
        }
        return result;
    }

    private static string ToTitleWord(string word) =>
        CultureInfo.InvariantCulture.TextInfo.ToTitleCase(word.ToLowerInvariant());

    private static string InferColorClusterLabel(string fillColor)
    {
        if (fillColor.Contains("blue", StringComparison.OrdinalIgnoreCase))
            return "Blue Notes";
        if (fillColor.Contains("green", StringComparison.OrdinalIgnoreCase))
            return "Green Notes";
        if (fillColor.Contains("pink", StringComparison.OrdinalIgnoreCase))
            return "Pink Notes";
        if (fillColor.Contains("purple", StringComparison.OrdinalIgnoreCase))
            return "Purple Notes";
        if (fillColor.Contains("teal", StringComparison.OrdinalIgnoreCase))
            return "Teal Notes";
        return "General Ideas";
    }

    private static int GetTotalVotes(CanvasShapeDto shape) =>
        shape.Votes?.Values.Where(v => v > 0).Sum() ?? 0;

    private sealed record ClusterBucket(
        string Title,
        List<CanvasShapeDto> Stickies,
        string? RequestedColor
    );

    [GeneratedRegex(@"[a-z0-9]+")]
    private static partial Regex WordRegex();
}
