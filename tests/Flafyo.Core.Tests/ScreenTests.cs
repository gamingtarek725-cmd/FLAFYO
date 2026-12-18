using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using Flafyo.Core;
using Xunit;

namespace Flafyo.Core.Tests;

public class BlockBuilderTests
{
    private static OcrTextLine L(string t, int x, int y, int w, int h) => new(t, new Rectangle(x, y, w, h));

    [Fact]
    public void The_visible_flafyo_overlay_brand_is_not_treated_as_game_text()
    {
        var blocks = BlockBuilder.Build(new[]
        {
            L("FLAFYO ISLAND", 700, 10, 180, 20),
            L("Find the key", 100, 180, 200, 20),
        });

        Assert.Single(blocks);
        Assert.Equal("Find the key", blocks[0].Text);
    }

    [Fact]
    public void The_live_ocr_latency_indicator_is_not_treated_as_game_text()
    {
        var blocks = BlockBuilder.Build(new[]
        {
            L("1 LIVE I OCR 63 ms", 700, 10, 180, 20),
            L("Find the key", 100, 180, 200, 20),
        });

        Assert.Single(blocks);
        Assert.Equal("Find the key", blocks[0].Text);
    }

    [Fact]
    public void A_wrapped_sentence_becomes_one_block()
    {
        var blocks = BlockBuilder.Build(new[]
        {
            L("I don't know what to do about", 100, 500, 600, 20),
            L("the situation.", 100, 524, 300, 20),
        });
        Assert.Single(blocks);
        Assert.Equal("I don't know what to do about the situation.", blocks[0].Text);
        Assert.Equal(BlockKind.Body, blocks[0].Kind);
    }

    [Fact]
    public void Heading_and_list_items_are_separate_blocks()
    {
        var blocks = BlockBuilder.Build(new[]
        {
            L("Active Quests", 100, 100, 260, 32),
            L("Find the key", 100, 150, 200, 20),
            L("Open the door", 100, 176, 220, 20),
            L("Talk to the guard", 100, 202, 250, 20),
        });
        Assert.Equal(4, blocks.Count);
        Assert.Equal(BlockKind.Heading, blocks[0].Kind);
        Assert.All(blocks.Skip(1), b => Assert.Equal(BlockKind.Body, b.Kind));
    }

    [Fact]
    public void Same_size_all_caps_title_is_a_heading()
    {
        var blocks = BlockBuilder.Build(new[]
        {
            L("OBJECTIVES", 100, 100, 200, 20),
            L("Find the key", 100, 126, 200, 20),
        });
        Assert.Equal(BlockKind.Heading, blocks[0].Kind);
        Assert.Equal(BlockKind.Body, blocks[1].Kind);
    }

    [Fact]
    public void Two_columns_on_the_same_row_stay_separate()
    {
        var blocks = BlockBuilder.Build(new[]
        {
            L("Health potion", 100, 300, 200, 20),
            L("Mana potion", 700, 300, 200, 20),
        });
        Assert.Equal(2, blocks.Count);
    }

    [Fact]
    public void Whole_screen_mode_joins_same_row_word_fragments_before_quality_filtering()
    {
        var fragments = new[]
        {
            L("We", 100, 100, 24, 20),
            L("need", 135, 100, 40, 20),
            L("to", 183, 100, 18, 20),
            L("get", 207, 100, 30, 20),
            L("out", 243, 100, 28, 20),
            L("safely.", 277, 100, 52, 20),
        };

        // Region/default grouping is deliberately unchanged and still filters isolated short fragments.
        Assert.Equal("safely.", Assert.Single(BlockBuilder.Build(fragments)).Text);

        var fullscreen = BlockBuilder.BuildForWholeScreen(fragments);
        var sentence = Assert.Single(fullscreen);
        Assert.Equal("We need to get out safely.", sentence.Text);
    }

    [Fact]
    public void Whole_screen_mode_rejoins_wide_word_gaps_inside_a_subtitle_row()
    {
        var blocks = BlockBuilder.BuildForWholeScreen(new[]
        {
            L("We need", 100, 100, 95, 20),
            L("to get out safely.", 295, 100, 170, 20),
        });

        Assert.Single(blocks);
        Assert.Equal("We need to get out safely.", blocks[0].Text);
    }

    [Fact]
    public void Whole_screen_mode_keeps_a_character_name_placed_above_dialogue()
    {
        var blocks = BlockBuilder.BuildForWholeScreen(new[]
        {
            L("Tommy", 100, 100, 64, 18),
            L("We need to find the exit.", 100, 121, 260, 20),
        });

        var block = Assert.Single(blocks);
        Assert.Equal("Tommy: We need to find the exit.", block.Text);
        Assert.Equal(BlockKind.Body, block.Kind);
        Assert.Equal("Tommy", SpeakerTextParser.Parse(block, "لازم نلاقي المخرج.")?.Name);
    }

    [Fact]
    public void Whole_screen_mode_does_not_treat_a_gameplay_instruction_as_a_speaker_name()
    {
        var blocks = BlockBuilder.BuildForWholeScreen(new[]
        {
            L("Find", 100, 100, 42, 18),
            L("The key is inside the room.", 100, 121, 250, 20),
        });

        var block = Assert.Single(blocks);
        Assert.Equal("The key is inside the room.", block.Text);
    }

    [Fact]
    public void Region_mode_does_not_treat_a_gameplay_instruction_as_a_speaker_name()
    {
        var result = RegionOcrTextBuilder.Build(new[]
        {
            "Find",
            "The key is inside the room."
        });

        Assert.Equal("The key is inside the room.", result);
    }

    [Fact]
    public void Region_mode_keeps_a_two_word_character_name_above_dialogue()
    {
        var result = RegionOcrTextBuilder.Build(new[]
        {
            "Tommy Vercetti",
            "We need to find the exit."
        });

        Assert.Equal("Tommy Vercetti: We need to find the exit.", result);
    }

    [Fact]
    public void Region_mode_keeps_an_all_caps_character_name_above_dialogue()
    {
        var result = RegionOcrTextBuilder.Build(new[]
        {
            "ALI",
            "Get out of here."
        });

        Assert.Equal("ALI: Get out of here.", result);
    }

    [Fact]
    public void Whole_screen_mode_does_not_join_distant_hud_columns()
    {
        var blocks = BlockBuilder.BuildForWholeScreen(new[]
        {
            L("Health potion", 100, 300, 150, 20),
            L("Mana potion", 700, 300, 140, 20),
        });

        Assert.Equal(2, blocks.Count);
    }

    [Fact]
    public void Short_tokens_acronyms_and_numeric_hud_text_are_filtered()
    {
        var blocks = BlockBuilder.Build(new[]
        {
            L("Yai", 100, 100, 40, 20),
            L("RTX VSR", 100, 130, 100, 20),
            L("PS5 PRO [4K 60Fps]", 100, 160, 220, 20),
            L("FIRST LIGHT 007", 100, 190, 180, 20),
            L("Ali: All we have asked in exchange for your protection", 100, 230, 420, 20),
        });

        Assert.Single(blocks);
        Assert.StartsWith("Ali:", blocks[0].Text);
    }

    [Fact]
    public void Arabic_and_noise_are_ignored()
    {
        var blocks = BlockBuilder.Build(new[]
        {
            L("مرحبا بك في اللعبة", 100, 100, 300, 20),
            L("-- ## 12", 100, 140, 100, 20),
            L("Find the key", 100, 180, 200, 20),
        });
        Assert.Single(blocks);
        Assert.Equal("Find the key", blocks[0].Text);
    }
}

internal sealed class FakeGrabber : IScreenGrabber
{
    public byte Fill = 50;
    public string? LastError => null;
    private long _id;
    public bool TryGrab(Rectangle area, out Frame frame)
    {
        frame = new Frame(++_id, 1, 64, 32, Enumerable.Repeat(Fill, 64 * 32).ToArray(), Stopwatch.GetTimestamp());
        return true;
    }
    public void Dispose() { }
}

internal sealed class FakeLayoutOcr : IOcrLayoutEngine
{
    public volatile List<OcrTextLine> Lines = new();
    public int Calls;
    public int DelayMs;
    public async Task<IReadOnlyList<OcrTextLine>> RecognizeLayoutAsync(Frame frame, CancellationToken ct)
    {
        Interlocked.Increment(ref Calls);
        if (DelayMs > 0) await Task.Delay(DelayMs, ct);
        return Lines.ToList();
    }
}

internal sealed class RecordingScreenOverlay : IScreenOverlay
{
    public readonly ConcurrentQueue<IReadOnlyList<TranslatedBlock>> Shown = new();
    public int Clears;
    public void Show(IReadOnlyList<TranslatedBlock> blocks, Rectangle area) => Shown.Enqueue(blocks);
    public void Clear() => Interlocked.Increment(ref Clears);
    public IReadOnlyList<TranslatedBlock>? Last => Shown.LastOrDefault();
}

public class ScreenPipelineTests
{
    private static OcrTextLine L(string t, int x, int y, int w, int h) => new(t, new Rectangle(x, y, w, h));

    private static async Task<bool> WaitUntil(Func<bool> cond, int timeoutMs = 6000)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs) { if (cond()) return true; await Task.Delay(10); }
        return cond();
    }

    private static (ScreenPipeline p, FakeGrabber g, FakeLayoutOcr ocr, FakeTranslator tr, RecordingScreenOverlay ov) Make(bool continuous = true, TimeSpan? clearDelay = null)
    {
        var g = new FakeGrabber(); var ocr = new FakeLayoutOcr(); var tr = new FakeTranslator(); var ov = new RecordingScreenOverlay();
        ocr.Lines = new List<OcrTextLine>
        {
            L("Active Quests", 100, 100, 260, 32), L("Find the key", 100, 150, 200, 20), L("Open the door", 100, 176, 220, 20),
        };
        var p = new ScreenPipeline(g, ocr, new TranslationResolver(tr, new TranslationCache()), ov, () => new Rectangle(0, 0, 1920, 1080),
            new ScreenPipelineOptions
            {
                Interval = TimeSpan.FromMilliseconds(20), Settle = TimeSpan.FromMilliseconds(80), MaxWait = TimeSpan.FromSeconds(1),
                ClearDelay = clearDelay ?? TimeSpan.FromMilliseconds(250), Continuous = continuous,
            });
        p.Start();
        return (p, g, ocr, tr, ov);
    }

    [Fact]
    public async Task Idle_animation_does_not_cancel_an_ocr_scan_in_progress()
    {
        var g = new FakeGrabber();
        var ocr = new FakeLayoutOcr { DelayMs = 300 };
        ocr.Lines = new List<OcrTextLine>
        {
            L("Find the key", 100, 150, 200, 20),
        };
        var overlay = new RecordingScreenOverlay();
        var pipeline = new ScreenPipeline(g, ocr,
            new TranslationResolver(new FakeTranslator(), new TranslationCache()), overlay,
            () => new Rectangle(0, 0, 1920, 1080),
            new ScreenPipelineOptions
            {
                Interval = TimeSpan.FromMilliseconds(15),
                Settle = TimeSpan.FromMilliseconds(30),
                MaxWait = TimeSpan.FromMilliseconds(80),
                ClearDelay = TimeSpan.FromSeconds(2),
            });
        pipeline.Start();

        // Simulate a breathing/idle animation: pixels keep changing while the displayed text stays the same.
        for (int i = 0; i < 12; i++)
        {
            g.Fill = (byte)(30 + i * 12);
            await Task.Delay(35);
        }

        Assert.True(await WaitUntil(() => overlay.Last?.Count == 1, 5000));
        Assert.Equal("AR:Find the key", overlay.Last![0].Arabic);
        await pipeline.DisposeAsync();
    }

    private sealed class RecordingScreenTranslator : ITranslator
    {
        public readonly ConcurrentQueue<string> Inputs = new();

        public Task<string> TranslateAsync(string text, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Inputs.Enqueue(text);
            return Task.FromResult("AR:" + text);
        }
    }

    [Fact]
    public async Task Full_screen_mode_translates_only_the_latest_stabilized_ocr_text()
    {
        var grabber = new FakeGrabber();
        var ocr = new FakeLayoutOcr
        {
            Lines = new List<OcrTextLine> { L("Tommy: Okay we're at", 100, 150, 240, 20) }
        };
        var translator = new RecordingScreenTranslator();
        var overlay = new RecordingScreenOverlay();
        var pipeline = new ScreenPipeline(grabber, ocr,
            new TranslationResolver(translator, new TranslationCache()), overlay,
            () => new Rectangle(0, 0, 1920, 1080),
            new ScreenPipelineOptions
            {
                Interval = TimeSpan.FromMilliseconds(15),
                Settle = TimeSpan.FromMilliseconds(15),
                MaxWait = TimeSpan.FromMilliseconds(80),
                RefreshInterval = TimeSpan.FromMilliseconds(100),
                TextSettleDelay = TimeSpan.FromMilliseconds(300),
                ClearDelay = TimeSpan.FromSeconds(3)
            });
        pipeline.Start();

        try
        {
            Assert.True(await WaitUntil(() => ocr.Calls >= 1));
            await Task.Delay(60); // the first OCR result is a transient, incomplete dialogue fragment
            const string finalText = "Tommy: Okay we're at the river";
            ocr.Lines = new List<OcrTextLine> { L(finalText, 100, 150, 300, 20) };
            grabber.Fill = 190; // trigger a fresh frame and OCR pass

            Assert.True(await WaitUntil(() => overlay.Last?.Count == 1 &&
                overlay.Last[0].Block.Text == finalText, 5000));
            Assert.Equal(new[] { "[1]: Okay we're at the river" }, translator.Inputs.ToArray());
            Assert.Equal("AR:" + finalText, overlay.Last![0].Arabic);
        }
        finally
        {
            await pipeline.DisposeAsync();
        }
    }

    [Fact]
    public async Task Fullscreen_mode_translates_a_sentence_split_into_word_fragments_as_one_block()
    {
        var grabber = new FakeGrabber();
        var ocr = new FakeLayoutOcr
        {
            Lines = new List<OcrTextLine>
            {
                L("We", 100, 150, 24, 20),
                L("need", 135, 150, 40, 20),
                L("to", 183, 150, 18, 20),
                L("get", 207, 150, 30, 20),
                L("out", 243, 150, 28, 20),
                L("safely.", 277, 150, 52, 20),
            }
        };
        var translator = new RecordingScreenTranslator();
        var overlay = new RecordingScreenOverlay();
        var pipeline = new ScreenPipeline(grabber, ocr,
            new TranslationResolver(translator, new TranslationCache()), overlay,
            () => new Rectangle(0, 0, 1920, 1080),
            new ScreenPipelineOptions
            {
                Interval = TimeSpan.FromMilliseconds(15),
                Settle = TimeSpan.FromMilliseconds(15),
                MaxWait = TimeSpan.FromMilliseconds(60),
                RefreshInterval = TimeSpan.FromMilliseconds(100),
                TextSettleDelay = TimeSpan.FromMilliseconds(30),
                ClearDelay = TimeSpan.FromSeconds(3)
            });
        pipeline.Start();

        try
        {
            Assert.True(await WaitUntil(() => overlay.Last?.Count == 1 && translator.Inputs.Count == 1));
            Assert.Equal(new[] { "We need to get out safely." }, translator.Inputs.ToArray());
            Assert.Equal("AR:We need to get out safely.", overlay.Last![0].Arabic);
        }
        finally
        {
            await pipeline.DisposeAsync();
        }
    }

    [Fact]
    public async Task Fullscreen_translates_only_after_the_same_text_is_seen_in_a_second_ocr_scan()
    {
        var grabber = new FakeGrabber();
        var ocr = new FakeLayoutOcr
        {
            Lines = new List<OcrTextLine> { L("We need", 100, 150, 90, 20) }
        };
        var translator = new RecordingScreenTranslator();
        var overlay = new RecordingScreenOverlay();
        var pipeline = new ScreenPipeline(grabber, ocr,
            new TranslationResolver(translator, new TranslationCache()), overlay,
            () => new Rectangle(0, 0, 1920, 1080),
            new ScreenPipelineOptions
            {
                Interval = TimeSpan.FromMilliseconds(15),
                Settle = TimeSpan.FromMilliseconds(15),
                MaxWait = TimeSpan.FromMilliseconds(80),
                RefreshInterval = TimeSpan.FromMilliseconds(180),
                TextSettleDelay = TimeSpan.FromMilliseconds(20),
                ClearDelay = TimeSpan.FromSeconds(3)
            });
        var firstScan = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        pipeline.Scanned += (_, _, _) => firstScan.TrySetResult(true);
        pipeline.Start();

        try
        {
            await firstScan.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await Task.Delay(40); // allow the first partial result to be recorded as a candidate
            const string finalText = "We need to leave now.";
            ocr.Lines = new List<OcrTextLine> { L(finalText, 100, 150, 250, 20) };
            grabber.Fill = 190;

            Assert.True(await WaitUntil(() => translator.Inputs.Count == 1, 5000));
            Assert.Equal(new[] { finalText }, translator.Inputs.ToArray());
            Assert.Equal("AR:" + finalText, overlay.Last!.Single().Arabic);
        }
        finally
        {
            await pipeline.DisposeAsync();
        }
    }

    [Fact]
    public async Task Fullscreen_pipeline_reports_raw_ocr_lines_and_grouped_blocks_for_diagnostics()
    {
        var grabber = new FakeGrabber();
        var ocr = new FakeLayoutOcr
        {
            Lines = new List<OcrTextLine>
            {
                L("We", 100, 150, 24, 20),
                L("need", 135, 150, 40, 20),
                L("to", 183, 150, 18, 20),
                L("get", 207, 150, 30, 20),
                L("out", 243, 150, 28, 20),
                L("safely.", 277, 150, 52, 20),
            }
        };
        var overlay = new RecordingScreenOverlay();
        var pipeline = new ScreenPipeline(grabber, ocr,
            new TranslationResolver(new FakeTranslator(), new TranslationCache()), overlay,
            () => new Rectangle(0, 0, 1920, 1080),
            new ScreenPipelineOptions
            {
                Interval = TimeSpan.FromMilliseconds(15),
                Settle = TimeSpan.FromMilliseconds(15),
                MaxWait = TimeSpan.FromMilliseconds(60),
                RefreshInterval = TimeSpan.FromMilliseconds(120),
                TextSettleDelay = TimeSpan.FromMilliseconds(20),
                ClearDelay = TimeSpan.FromSeconds(3)
            });
        var diagnosticReady = new TaskCompletionSource<(int Lines, string Block)>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        pipeline.OcrDiagnosed += (lines, blocks) =>
        {
            var sentence = blocks.FirstOrDefault(block => block.Text == "We need to get out safely.");
            if (sentence != null)
                diagnosticReady.TrySetResult((lines.Count, sentence.Text));
        };
        pipeline.Start();

        try
        {
            var diagnostic = await diagnosticReady.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(6, diagnostic.Lines);
            Assert.Equal("We need to get out safely.", diagnostic.Block);
        }
        finally
        {
            await pipeline.DisposeAsync();
        }
    }

    [Fact]
    public async Task Brief_ocr_miss_does_not_immediately_clear_the_last_translation()
    {
        var (pipeline, grabber, ocr, _, overlay) = Make(clearDelay: TimeSpan.FromSeconds(2));
        Assert.True(await WaitUntil(() => overlay.Last?.Count == 3));

        ocr.Lines = new List<OcrTextLine>();
        grabber.Fill = 180;
        await Task.Delay(100);
        ocr.Lines = new List<OcrTextLine>
        {
            L("Active Quests", 100, 100, 260, 32),
            L("Find the key", 100, 150, 200, 20),
            L("Open the door", 100, 176, 220, 20),
        };
        grabber.Fill = 220;

        await Task.Delay(350);
        Assert.Equal(0, overlay.Clears);
        Assert.Equal(3, overlay.Last?.Count);
        await pipeline.DisposeAsync();
    }

    [Fact]
    public async Task A_single_ocr_miss_does_not_make_a_fullscreen_translation_flicker()
    {
        var grabber = new FakeGrabber();
        var ocr = new FakeLayoutOcr
        {
            Lines = new List<OcrTextLine> { L("Ali: All we have asked is protection", 100, 150, 360, 20) }
        };
        var overlay = new RecordingScreenOverlay();
        var pipeline = new ScreenPipeline(grabber, ocr,
            new TranslationResolver(new FakeTranslator(), new TranslationCache()), overlay,
            () => new Rectangle(0, 0, 1920, 1080),
            new ScreenPipelineOptions
            {
                Interval = TimeSpan.FromMilliseconds(15),
                Settle = TimeSpan.FromMilliseconds(15),
                MaxWait = TimeSpan.FromMilliseconds(60),
                RefreshInterval = TimeSpan.FromMilliseconds(100),
                ClearDelay = TimeSpan.FromSeconds(3)
            });
        pipeline.Start();

        try
        {
            Assert.True(await WaitUntil(() => overlay.Last?.Count == 1));
            ocr.Lines = new List<OcrTextLine>();
            grabber.Fill = 190;
            Assert.True(await WaitUntil(() => ocr.Calls >= 2));
            await Task.Delay(250);
            Assert.Equal(0, overlay.Clears);
            Assert.Equal(1, overlay.Last?.Count);

            // The subtitle returns before the miss grace period expires.
            ocr.Lines = new List<OcrTextLine> { L("Ali: All we have asked is protection", 100, 150, 360, 20) };
            grabber.Fill = 220;
            Assert.True(await WaitUntil(() => ocr.Calls >= 3));
            await Task.Delay(150);
            Assert.Equal(0, overlay.Clears);
            Assert.Equal(1, overlay.Last?.Count);
        }
        finally { await pipeline.DisposeAsync(); }
    }

    [Fact]
    public async Task Every_block_is_translated_and_shown_with_its_kind()
    {
        var (p, _, _, _, ov) = Make();
        Assert.True(await WaitUntil(() => ov.Last?.Count == 3));
        var last = ov.Last!;
        Assert.Equal(BlockKind.Heading, last[0].Block.Kind);
        Assert.Equal("AR:Active Quests", last[0].Arabic);
        Assert.Equal("AR:Find the key", last[1].Arabic);
        await p.DisposeAsync();
    }

    [Fact]
    public async Task Live_mode_reports_ocr_translation_and_total_scan_time()
    {
        var (p, _, _, _, ov) = Make();
        (int Lines, int Blocks, double Ocr, double Translation, double Total)? metrics = null;
        p.Performance += (lines, blocks, ocr, translation, total) =>
            metrics = (lines, blocks, ocr, translation, total);

        Assert.True(await WaitUntil(() => metrics.HasValue && ov.Last?.Count == 3));
        Assert.Equal(3, metrics!.Value.Blocks);
        Assert.True(metrics.Value.Lines >= 3);
        Assert.True(metrics.Value.Ocr >= 0);
        Assert.True(metrics.Value.Translation >= 0);
        Assert.True(metrics.Value.Total >= metrics.Value.Ocr);
        await p.DisposeAsync();
    }

    [Fact]
    public async Task Periodic_refresh_catches_small_dialogue_changes_without_pixel_motion()
    {
        var grabber = new FakeGrabber();
        var ocr = new FakeLayoutOcr
        {
            Lines = new List<OcrTextLine> { L("Find the key", 100, 150, 200, 20) }
        };
        var translator = new FakeTranslator();
        var overlay = new RecordingScreenOverlay();
        var pipeline = new ScreenPipeline(grabber, ocr,
            new TranslationResolver(translator, new TranslationCache()), overlay,
            () => new Rectangle(0, 0, 1920, 1080),
            new ScreenPipelineOptions
            {
                Interval = TimeSpan.FromMilliseconds(15),
                Settle = TimeSpan.FromMilliseconds(20),
                MaxWait = TimeSpan.FromMilliseconds(80),
                RefreshInterval = TimeSpan.FromMilliseconds(120),
                ClearDelay = TimeSpan.FromSeconds(2)
            });
        pipeline.Start();

        Assert.True(await WaitUntil(() => overlay.Last?.Count == 1));
        ocr.Lines = new List<OcrTextLine> { L("Open the golden door", 100, 150, 240, 20) };

        Assert.True(await WaitUntil(() =>
            overlay.Last?.Count == 1 &&
            overlay.Last[0].Block.Text == "Open the golden door"));
        await pipeline.DisposeAsync();
    }

    [Fact]
    public async Task An_unchanged_screen_is_not_scanned_beyond_the_two_stability_reads()
    {
        var (p, _, ocr, _, ov) = Make();
        Assert.True(await WaitUntil(() => ov.Last?.Count == 3));
        // Continuous mode confirms text on two OCR reads, then waits for the periodic refresh.
        await Task.Delay(500);
        Assert.Equal(2, ocr.Calls);
        await p.DisposeAsync();
    }

    [Fact]
    public async Task Known_texts_are_not_translated_again_when_the_screen_changes()
    {
        var (p, g, ocr, tr, ov) = Make();
        Assert.True(await WaitUntil(() => ov.Last?.Count == 3));
        ocr.Lines = new List<OcrTextLine>(ocr.Lines) { L("Talk to the guard", 100, 202, 250, 20) };
        g.Fill = 200;                                                       // the picture changes
        Assert.True(await WaitUntil(() => ov.Last?.Count == 4));
        Assert.Equal(4, tr.Calls);                                          // 3 old texts came from the cache
        await p.DisposeAsync();
    }

    private sealed class BlockingScreenTranslator : ITranslator
    {
        public readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<string> TranslateAsync(string text, CancellationToken ct)
        {
            Started.TrySetResult();
            await _release.Task.WaitAsync(ct);
            return "AR:" + text;
        }

        public void Release() => _release.TrySetResult();
    }

    [Fact]
    public async Task Translation_completion_keeps_the_latest_ocr_geometry_for_the_same_pending_text()
    {
        var grabber = new FakeGrabber();
        var ocr = new FakeLayoutOcr
        {
            Lines = new List<OcrTextLine> { L("Find the key", 100, 150, 200, 20) }
        };
        var translator = new BlockingScreenTranslator();
        var overlay = new RecordingScreenOverlay();
        var pipeline = new ScreenPipeline(grabber, ocr,
            new TranslationResolver(translator, new TranslationCache()), overlay,
            () => new Rectangle(0, 0, 1920, 1080),
            new ScreenPipelineOptions
            {
                Interval = TimeSpan.FromMilliseconds(15),
                Settle = TimeSpan.FromMilliseconds(15),
                MaxWait = TimeSpan.FromMilliseconds(60),
                RefreshInterval = TimeSpan.FromSeconds(2),
                ClearDelay = TimeSpan.FromSeconds(3)
            });
        var secondScanCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int performanceScans = 0;
        pipeline.Performance += (_, _, _, _, _) =>
        {
            if (Interlocked.Increment(ref performanceScans) >= 3)
                secondScanCompleted.TrySetResult();
        };
        pipeline.Start();

        try
        {
            await translator.Started.Task.WaitAsync(TimeSpan.FromSeconds(3));

            // The same pending text is seen again, but its position has moved on screen.
            ocr.Lines = new List<OcrTextLine> { L("Find the key", 132, 156, 200, 20) };
            grabber.Fill = 190;
            await secondScanCompleted.Task.WaitAsync(TimeSpan.FromSeconds(3));

            translator.Release();
            Assert.True(await WaitUntil(() => overlay.Last?.Count == 1));
            // BlockBuilder inflates each OCR box by 3 px horizontally and 2 px vertically.
            Assert.Equal(129, overlay.Last![0].Block.Box.X);
            Assert.Equal(154, overlay.Last[0].Block.Box.Y);
        }
        finally
        {
            translator.Release();
            await pipeline.DisposeAsync();
        }
    }

    private sealed class EmptyOnceScreenTranslator : ITranslator
    {
        public int Calls;

        public Task<string> TranslateAsync(string text, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var call = Interlocked.Increment(ref Calls);
            return Task.FromResult(call == 1 ? "" : "AR:" + text);
        }
    }

    [Fact]
    public async Task Empty_translation_response_is_retried_on_a_later_ocr_refresh()
    {
        var grabber = new FakeGrabber();
        var ocr = new FakeLayoutOcr
        {
            Lines = new List<OcrTextLine> { L("Find the key", 100, 150, 200, 20) }
        };
        var translator = new EmptyOnceScreenTranslator();
        var overlay = new RecordingScreenOverlay();
        var pipeline = new ScreenPipeline(grabber, ocr,
            new TranslationResolver(translator, new TranslationCache()), overlay,
            () => new Rectangle(0, 0, 1920, 1080),
            new ScreenPipelineOptions
            {
                Interval = TimeSpan.FromMilliseconds(15),
                Settle = TimeSpan.FromMilliseconds(15),
                MaxWait = TimeSpan.FromMilliseconds(60),
                RefreshInterval = TimeSpan.FromMilliseconds(100),
                ClearDelay = TimeSpan.FromSeconds(3)
            });
        pipeline.Start();

        try
        {
            Assert.True(await WaitUntil(() => overlay.Last?.Count == 1 &&
                overlay.Last[0].Arabic == "AR:Find the key", 5000));
            Assert.True(translator.Calls >= 2);
        }
        finally
        {
            await pipeline.DisposeAsync();
        }
    }

    private sealed class DelayedCountingScreenTranslator : ITranslator
    {
        private int _active;
        private int _maxConcurrent;
        public int Calls;
        public int MaxConcurrent => Volatile.Read(ref _maxConcurrent);
        public readonly ConcurrentQueue<string> Inputs = new();

        public async Task<string> TranslateAsync(string text, CancellationToken ct)
        {
            Inputs.Enqueue(text);
            Interlocked.Increment(ref Calls);
            int active = Interlocked.Increment(ref _active);
            int observed;
            while (active > (observed = Volatile.Read(ref _maxConcurrent)) &&
                   Interlocked.CompareExchange(ref _maxConcurrent, active, observed) != observed) { }
            try
            {
                await Task.Delay(80, ct);
                return "AR:" + text;
            }
            finally { Interlocked.Decrement(ref _active); }
        }
    }

    [Fact]
    public async Task Fair_queue_eventually_translates_every_zone_without_exceeding_two_workers()
    {
        var grabber = new FakeGrabber();
        var ocr = new FakeLayoutOcr
        {
            Lines = new List<OcrTextLine>
            {
                L("Find the first key", 100, 70, 250, 20),
                L("Open the second gate", 100, 125, 260, 20),
                L("Talk to the guard", 100, 180, 240, 20),
                L("Collect three coins", 100, 235, 250, 20),
                L("Return to the village", 100, 290, 270, 20),
            }
        };
        var translator = new DelayedCountingScreenTranslator();
        var overlay = new RecordingScreenOverlay();
        var pipeline = new ScreenPipeline(grabber, ocr,
            new TranslationResolver(translator, new TranslationCache()), overlay,
            () => new Rectangle(0, 0, 1920, 1080),
            new ScreenPipelineOptions
            {
                Interval = TimeSpan.FromMilliseconds(15),
                Settle = TimeSpan.FromMilliseconds(15),
                MaxWait = TimeSpan.FromMilliseconds(60),
                RefreshInterval = TimeSpan.FromMilliseconds(100),
                ClearDelay = TimeSpan.FromSeconds(4),
                MaxBlocks = 40
            });
        pipeline.Start();

        try
        {
            Assert.True(await WaitUntil(() => overlay.Last?.Count == 5, 5000));
            Assert.Equal(5, translator.Calls);
            Assert.Equal(5, translator.Inputs.Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.InRange(translator.MaxConcurrent, 1, 2);
        }
        finally { await pipeline.DisposeAsync(); }
    }

    private sealed class FirstCallBlockingScreenTranslator : ITranslator
    {
        private int _calls;
        public readonly TaskCompletionSource FirstStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _releaseFirst = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly ConcurrentQueue<string> Inputs = new();

        public async Task<string> TranslateAsync(string text, CancellationToken ct)
        {
            Inputs.Enqueue(text);
            if (Interlocked.Increment(ref _calls) == 1)
            {
                FirstStarted.TrySetResult();
                await _releaseFirst.Task.WaitAsync(ct);
            }
            return "AR:" + text;
        }

        public void ReleaseFirst() => _releaseFirst.TrySetResult();
    }

    [Fact]
    public async Task New_text_replaces_stale_pending_value_while_a_zone_is_translating()
    {
        var grabber = new FakeGrabber();
        var ocr = new FakeLayoutOcr
        {
            Lines = new List<OcrTextLine> { L("Find the key", 100, 150, 200, 20) }
        };
        var translator = new FirstCallBlockingScreenTranslator();
        var overlay = new RecordingScreenOverlay();
        var pipeline = new ScreenPipeline(grabber, ocr,
            new TranslationResolver(translator, new TranslationCache()), overlay,
            () => new Rectangle(0, 0, 1920, 1080),
            new ScreenPipelineOptions
            {
                Interval = TimeSpan.FromMilliseconds(15),
                Settle = TimeSpan.FromMilliseconds(15),
                MaxWait = TimeSpan.FromMilliseconds(60),
                RefreshInterval = TimeSpan.FromMilliseconds(100),
                ClearDelay = TimeSpan.FromSeconds(3)
            });
        pipeline.Start();

        try
        {
            await translator.FirstStarted.Task.WaitAsync(TimeSpan.FromSeconds(3));
            ocr.Lines = new List<OcrTextLine> { L("Open the door", 100, 150, 220, 20) };
            grabber.Fill = 190;
            Assert.True(await WaitUntil(() => ocr.Calls >= 2));
            translator.ReleaseFirst();
            Assert.True(await WaitUntil(() => overlay.Last?.Count == 1 &&
                overlay.Last[0].Block.Text == "Open the door" &&
                overlay.Last[0].Arabic == "AR:Open the door", 5000));
            Assert.Equal(new[] { "Find the key", "Open the door" }, translator.Inputs.ToArray());
        }
        finally
        {
            translator.ReleaseFirst();
            await pipeline.DisposeAsync();
        }
    }

    private sealed class SelectiveFailTranslator : ITranslator
    {
        public volatile bool FailSecond = true;

        public Task<string> TranslateAsync(string text, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (FailSecond && text.Equals("Open the door", StringComparison.Ordinal))
                throw new InvalidOperationException("temporary block failure");
            return Task.FromResult("AR:" + text);
        }
    }

    [Fact]
    public async Task A_real_text_change_is_not_hidden_by_fuzzy_ocr_jitter_detection()
    {
        var (pipeline, grabber, ocr, translator, overlay) = Make();
        Assert.True(await WaitUntil(() => overlay.Last?.Count == 3));

        ocr.Lines = new List<OcrTextLine> { L("Find the golden kcy quickly", 100, 150, 240, 20) };
        grabber.Fill = 190;

        Assert.True(await WaitUntil(() =>
            overlay.Last?.Any(block =>
                block.Block.Text == "Find the golden kcy quickly" &&
                block.Arabic == "AR:Find the golden kcy quickly") == true));
        Assert.Equal(4, translator.Calls);
        await pipeline.DisposeAsync();
    }

    [Fact]
    public async Task Failed_block_is_retried_after_a_new_frame_instead_of_being_marked_complete()
    {
        var grabber = new FakeGrabber();
        var ocr = new FakeLayoutOcr
        {
            Lines = new List<OcrTextLine>
            {
                L("Find the key", 100, 150, 200, 20),
                L("Open the door", 100, 176, 220, 20),
            }
        };
        var translator = new SelectiveFailTranslator();
        var overlay = new RecordingScreenOverlay();
        var pipeline = new ScreenPipeline(grabber, ocr,
            new TranslationResolver(translator, new TranslationCache()), overlay,
            () => new Rectangle(0, 0, 1920, 1080),
            new ScreenPipelineOptions
            {
                Interval = TimeSpan.FromMilliseconds(20),
                Settle = TimeSpan.FromMilliseconds(30),
                MaxWait = TimeSpan.FromMilliseconds(100),
                ClearDelay = TimeSpan.FromMilliseconds(250)
            });
        pipeline.Start();

        Assert.True(await WaitUntil(() => overlay.Last?.Count == 1));
        Assert.Equal("AR:Find the key", overlay.Last![0].Arabic);

        translator.FailSecond = false;
        grabber.Fill = 190;
        Assert.True(await WaitUntil(() => overlay.Last?.Count == 2));
        Assert.Contains(overlay.Last!, b => b.Block.Text == "Open the door" && b.Arabic == "AR:Open the door");
        await pipeline.DisposeAsync();
    }

    [Fact]
    public async Task Small_ocr_box_jitter_does_not_redraw_or_retranslate_the_same_text()
    {
        var (pipeline, grabber, ocr, translator, overlay) = Make();
        Assert.True(await WaitUntil(() => overlay.Last?.Count == 3));

        int snapshotsBeforeJitter = overlay.Shown.Count;
        var jitterScanCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int performanceScans = 0;
        pipeline.Performance += (_, _, _, _, _) =>
        {
            if (Interlocked.Increment(ref performanceScans) >= 1)
                jitterScanCompleted.TrySetResult();
        };
        ocr.Lines = new List<OcrTextLine>
        {
            L("Active Quests", 112, 108, 260, 32),
            L("Find the key", 112, 158, 200, 20),
            L("Open the door", 112, 184, 220, 20),
        };
        grabber.Fill = 190;
        await jitterScanCompleted.Task.WaitAsync(TimeSpan.FromSeconds(3));
        await Task.Delay(150);

        Assert.Equal(3, translator.Calls);
        Assert.Equal(snapshotsBeforeJitter, overlay.Shown.Count);
        Assert.Equal(3, overlay.Last?.Count);
        await pipeline.DisposeAsync();
    }

    [Fact]
    public async Task Unchanged_text_follows_its_zone_when_scene_motion_moves_the_ocr_box()
    {
        var (pipeline, grabber, ocr, translator, overlay) = Make();
        Assert.True(await WaitUntil(() => overlay.Last?.Count == 3));

        int callsBeforeMotion = translator.Calls;
        ocr.Lines = new List<OcrTextLine>
        {
            L("Active Quests", 190, 155, 260, 32),
            L("Find the key", 190, 205, 200, 20),
            L("Open the door", 190, 231, 220, 20),
        };
        grabber.Fill = 210;

        Assert.True(await WaitUntil(() => overlay.Last?.Count == 3 && overlay.Last.All(x => !string.IsNullOrWhiteSpace(x.Arabic))));
        await Task.Delay(180);

        Assert.Equal(callsBeforeMotion, translator.Calls);
        Assert.Equal(3, overlay.Last?.Count);
        Assert.Contains(overlay.Last!, block => block.Block.Text == "Find the key" && block.Arabic == "AR:Find the key");
        await pipeline.DisposeAsync();
    }

    [Fact]
    public async Task Translations_are_removed_after_a_black_fullscreen_transition()
    {
        var (pipeline, grabber, _, _, overlay) = Make();
        Assert.True(await WaitUntil(() => overlay.Last?.Count == 3));

        // Some exclusive-fullscreen transitions produce a black capture frame instead of OCR lines.
        grabber.Fill = 0;
        Assert.True(await WaitUntil(() => overlay.Clears >= 1));
        await pipeline.DisposeAsync();
    }

    [Fact]
    public async Task Translations_are_removed_after_all_text_is_gone()
    {
        var (p, g, ocr, _, ov) = Make();
        Assert.True(await WaitUntil(() => ov.Last?.Count == 3));
        ocr.Lines = new List<OcrTextLine>();
        g.Fill = 220;
        Assert.True(await WaitUntil(() => ov.Clears >= 1));
        await p.DisposeAsync();
    }

    [Fact]
    public async Task A_removed_text_is_cleared_while_other_screen_text_remains()
    {
        var grabber = new FakeGrabber();
        var ocr = new FakeLayoutOcr
        {
            Lines = new List<OcrTextLine>
            {
                L("Find the key", 100, 150, 200, 20),
                L("Open the door", 100, 210, 220, 20),
            }
        };
        var overlay = new RecordingScreenOverlay();
        var pipeline = new ScreenPipeline(grabber, ocr,
            new TranslationResolver(new FakeTranslator(), new TranslationCache()), overlay,
            () => new Rectangle(0, 0, 1920, 1080),
            new ScreenPipelineOptions
            {
                Interval = TimeSpan.FromMilliseconds(15),
                Settle = TimeSpan.FromMilliseconds(15),
                MaxWait = TimeSpan.FromMilliseconds(60),
                RefreshInterval = TimeSpan.FromMilliseconds(100),
                ClearDelay = TimeSpan.FromSeconds(3),
            });
        pipeline.Start();

        try
        {
            Assert.True(await WaitUntil(() => overlay.Last?.Count == 2));
            ocr.Lines = new List<OcrTextLine>
            {
                L("Find the key", 100, 150, 200, 20),
            };
            grabber.Fill = 190;

            Assert.True(await WaitUntil(() =>
                overlay.Last?.Count == 1 &&
                overlay.Last[0].Block.Text == "Find the key"));
        }
        finally
        {
            await pipeline.DisposeAsync();
        }
    }

    [Fact]
    public async Task In_on_demand_mode_nothing_happens_until_the_hotkey()
    {
        var (p, _, ocr, _, ov) = Make(continuous: false);
        await Task.Delay(400);
        Assert.Equal(0, ocr.Calls);
        p.ScanNow();
        Assert.True(await WaitUntil(() => ov.Last?.Count == 3));
        await p.DisposeAsync();
    }
}
