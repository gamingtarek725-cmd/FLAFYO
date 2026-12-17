using System.Drawing;
using System.Text.RegularExpressions;

namespace Flafyo.Core;

public sealed class BlockOptions
{
    public double MaxGapFactor { get; init; } = 1.0;       // max vertical gap between lines of one block (× line height)
    public double MinHeightRatio { get; init; } = 0.72;    // lines of one block have similar text height
    public double MaxHeightRatio { get; init; } = 1.38;
    public double HeadingFactor { get; init; } = 1.25;     // a block whose text is this much taller than the typical text is a heading
    public int MinLineHeight { get; init; } = 7;
}

/// <summary>
/// Groups OCR lines into blocks: a wrapped sentence becomes ONE block, separate list items / columns / titles stay separate,
/// and titles are marked as headings so they can be shown with their own font and color.
/// </summary>
public static class BlockBuilder
{
    public static List<ScreenBlock> Build(IReadOnlyList<OcrTextLine> lines, BlockOptions? options = null)
    {
        var o = options ?? new BlockOptions();

        // 1) keep real English-looking text only
        var kept = new List<(string Text, Rectangle Box)>();
        foreach (var l in lines)
        {
            var t = TextNormalizer.Normalize(l.Text);
            if ((!TextQuality.LooksLikeText(t) && !SpeakerTextParser.IsSpeakerCue(t)) || HasArabic(t) || IsOverlayBrandText(t) || l.Box.Height < o.MinLineHeight) continue;
            kept.Add((t, l.Box));
        }
        if (kept.Count == 0) return new List<ScreenBlock>();
        kept.Sort((a, b) => a.Box.Top != b.Box.Top ? a.Box.Top.CompareTo(b.Box.Top) : a.Box.Left.CompareTo(b.Box.Left));

        // 2) group lines that belong to the same wrapped sentence
        var groups = new List<List<(string Text, Rectangle Box)>>();
        foreach (var line in kept)
        {
            List<(string Text, Rectangle Box)>? best = null;
            double bestGap = double.MaxValue;
            foreach (var g in groups)
            {
                var last = g[^1];
                double h = last.Box.Height;
                double ratio = line.Box.Height / h;
                if (ratio < o.MinHeightRatio || ratio > o.MaxHeightRatio) continue;
                double gap = line.Box.Top - last.Box.Bottom;
                if (gap < -0.35 * h || gap > o.MaxGapFactor * h) continue;              // must be directly under it
                bool leftAligned = Math.Abs(line.Box.Left - last.Box.Left) <= 2.5 * h;
                int overlap = Math.Min(line.Box.Right, last.Box.Right) - Math.Max(line.Box.Left, last.Box.Left);
                bool overlapping = overlap >= 0.5 * Math.Min(line.Box.Width, last.Box.Width);
                if (!leftAligned && !overlapping) continue;
                if (!SpeakerTextParser.IsSpeakerCue(last.Text) && !ContinuesSentence(last.Text, line.Text)) continue; // speaker cue may precede an uppercase dialogue line
                if (gap < bestGap) { bestGap = gap; best = g; }
            }
            if (best != null) best.Add(line); else groups.Add(new() { line });
        }

        // 3) build blocks and classify headings
        var heights = kept.Select(l => l.Box.Height).OrderBy(x => x).ToList();
        double median = heights[heights.Count / 2];
        var blocks = new List<ScreenBlock>();
        foreach (var g in groups)
        {
            var text = TextNormalizer.Normalize(string.Join("\n", g.Select(l => l.Text)));
            if (text.Length == 0) continue;
            var box = g[0].Box;
            foreach (var l in g) box = Rectangle.Union(box, l.Box);
            box.Inflate(3, 2);
            double avgH = g.Average(l => (double)l.Box.Height);
            int words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

            bool hasSpeaker = SpeakerTextParser.HasSpeakerPrefix(text);
            bool heading = !hasSpeaker && (avgH >= median * o.HeadingFactor
                || (g.Count == 1 && words <= 5 && IsAllCaps(text) && avgH >= median * 0.95)
                || (g.Count == 1 && words <= 4 && text.EndsWith(':')));
            blocks.Add(new ScreenBlock(text, box, heading ? BlockKind.Heading : BlockKind.Body, avgH));
        }
        return blocks;
    }

    /// <summary>
    /// Whole-screen OCR may return a subtitle as several same-row fragments. Join those fragments
    /// before text-quality filtering so short words are not discarded and the sentence is translated once.
    /// The default Build() path remains unchanged for region mode.
    /// </summary>
    public static List<ScreenBlock> BuildForWholeScreen(IReadOnlyList<OcrTextLine> lines, BlockOptions? options = null)
    {
        var mergedRows = MergeHorizontalFragments(lines);
        return Build(MergeStandaloneSpeakerLabels(mergedRows), options);
    }

    private static IReadOnlyList<OcrTextLine> MergeStandaloneSpeakerLabels(IReadOnlyList<OcrTextLine> lines)
    {
        var ordered = lines
            .OrderBy(line => line.Box.Top + line.Box.Height / 2.0)
            .ThenBy(line => line.Box.Left)
            .ToList();
        var consumed = new bool[ordered.Count];
        var result = new List<OcrTextLine>(ordered.Count);

        for (int i = 0; i < ordered.Count; i++)
        {
            if (consumed[i]) continue;

            var label = ordered[i];
            var name = TextNormalizer.Normalize(label.Text);
            if (!SpeakerTextParser.IsStandaloneSpeakerLabel(name))
            {
                result.Add(label);
                continue;
            }

            bool paired = false;
            for (int j = i + 1; j < ordered.Count; j++)
            {
                var dialogue = ordered[j];
                double h = Math.Max(label.Box.Height, dialogue.Box.Height);
                double verticalGap = dialogue.Box.Top - label.Box.Bottom;
                if (verticalGap > h * 1.35) break;
                if (verticalGap < -h * 0.45) continue;

                double heightRatio = dialogue.Box.Height / (double)Math.Max(1, label.Box.Height);
                if (heightRatio < 0.65 || heightRatio > 1.55) continue;

                bool leftAligned = Math.Abs(dialogue.Box.Left - label.Box.Left) <= h * 2.5;
                int overlap = Math.Min(dialogue.Box.Right, label.Box.Right)
                    - Math.Max(dialogue.Box.Left, label.Box.Left);
                bool overlapping = overlap > 0;
                if (!leftAligned && !overlapping) continue;

                var dialogueText = TextNormalizer.Normalize(dialogue.Text);
                if (!TextQuality.LooksLikeText(dialogueText)
                    || SpeakerTextParser.HasSpeakerPrefix(dialogueText))
                    continue;

                var bounds = Rectangle.Union(label.Box, dialogue.Box);
                result.Add(new OcrTextLine(name + ": " + dialogueText, bounds));
                consumed[j] = true;
                paired = true;
                break;
            }

            if (!paired) result.Add(label);
        }

        return result
            .OrderBy(line => line.Box.Top)
            .ThenBy(line => line.Box.Left)
            .ToList();
    }

    private static IReadOnlyList<OcrTextLine> MergeHorizontalFragments(IReadOnlyList<OcrTextLine> lines)
    {
        var ordered = lines
            .Where(line => !string.IsNullOrWhiteSpace(line.Text) && line.Box.Width > 0 && line.Box.Height > 0)
            .OrderBy(line => line.Box.Top + line.Box.Height / 2.0)
            .ThenBy(line => line.Box.Left)
            .ToList();

        var rows = new List<List<OcrTextLine>>();
        foreach (var line in ordered)
        {
            List<OcrTextLine>? bestRow = null;
            double bestCenterDelta = double.MaxValue;

            foreach (var row in rows)
            {
                var last = row[^1];
                double height = Math.Max(last.Box.Height, line.Box.Height);
                double heightRatio = line.Box.Height / (double)Math.Max(1, last.Box.Height);
                double centerDelta = Math.Abs(
                    (line.Box.Top + line.Box.Height / 2.0) -
                    (last.Box.Top + last.Box.Height / 2.0));
                double horizontalGap = line.Box.Left - last.Box.Right;

                if (heightRatio < 0.60 || heightRatio > 1.65) continue;
                if (centerDelta > height * 0.55) continue;
                // Join fragments on the same subtitle row, including OCR chunks separated by
                // unusually wide word spacing. Keep distant or separately capitalized HUD labels apart.
                if (horizontalGap < -height * 0.55 || horizontalGap > height * 6.5) continue;
                if (horizontalGap > height * 4.5 && !StartsLowercase(line.Text)) continue;
                if (EndsCompleteSentence(last.Text)) continue;

                if (centerDelta < bestCenterDelta)
                {
                    bestCenterDelta = centerDelta;
                    bestRow = row;
                }
            }

            if (bestRow == null) rows.Add(new List<OcrTextLine> { line });
            else bestRow.Add(line);
        }

        var merged = new List<OcrTextLine>(rows.Count);
        foreach (var row in rows)
        {
            string text = TextNormalizer.Normalize(string.Join(" ", row.Select(part => part.Text)));
            var box = row[0].Box;
            foreach (var part in row.Skip(1)) box = Rectangle.Union(box, part.Box);
            merged.Add(new OcrTextLine(text, box));
        }
        return merged;
    }

    private static bool StartsLowercase(string text)
    {
        var firstLetter = text.FirstOrDefault(char.IsLetter);
        return firstLetter != default && char.IsLower(firstLetter);
    }

    private static bool EndsCompleteSentence(string text)
    {
        var trimmed = text.TrimEnd(" \"'”’)]".ToCharArray());
        return trimmed.EndsWith('.') || trimmed.EndsWith('!') ||
               trimmed.EndsWith('?') || trimmed.EndsWith('…');
    }

    /// <summary>The next line continues the previous one only if the previous line is unfinished and the next starts in lower case.</summary>
    private static bool ContinuesSentence(string prev, string next)
    {
        if (SentenceRules.EndsSentence(prev)) return false;
        return next.Length > 0 && char.IsLetter(next[0]) && char.IsLower(next[0]);
    }

    // The overlay is now intentionally visible to OBS/display capture. Ignore its own English brand label
    // so whole-screen OCR does not translate FLAFYO's UI back onto itself.
    private static readonly Regex OverlayMetricPattern = new(
        @"(?:LIVE\s+)?I?\s*OCR\s+\d{1,4}\s*MS",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static bool IsOverlayBrandText(string s) =>
        s.Contains("FLAFYO", StringComparison.OrdinalIgnoreCase) || OverlayMetricPattern.IsMatch(s);

    private static bool HasArabic(string s) => s.Count(c => c >= '\u0600' && c <= '\u06FF') > s.Length * 0.3;

    private static bool IsAllCaps(string s)
    {
        int letters = s.Count(char.IsLetter);
        return letters >= 4 && !s.Any(char.IsLower);
    }
}
