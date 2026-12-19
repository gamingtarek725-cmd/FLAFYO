using System.Collections.Concurrent;
using System.Diagnostics;
using Flafyo.Core;
using Xunit;

namespace Flafyo.Core.Tests;

public class PipelineBehaviorTests
{
    private static Frame F(long id, byte fill) =>
        new(id, 1, 64, 32, Enumerable.Repeat(fill, 64 * 32).ToArray(), Stopwatch.GetTimestamp());

    private static async Task<bool> WaitUntil(Func<bool> cond, int timeoutMs = 6000)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs) { if (cond()) return true; await Task.Delay(10); }
        return cond();
    }

    private static (TranslationPipeline p, FakeOcr ocr, FakeTranslator tr, RecordingOverlay ov) Make(int settleMs)
    {
        var ocr = new FakeOcr(); var tr = new FakeTranslator(); var ov = new RecordingOverlay();
        var p = new TranslationPipeline(ocr, new TranslationResolver(tr, new TranslationCache()), ov,
            new PipelineOptions { SettleDelay = TimeSpan.FromMilliseconds(settleMs) });
        p.Start();
        return (p, ocr, tr, ov);
    }

    [Fact]
    public async Task Text_that_is_typed_gradually_is_translated_once_when_it_settles()
    {
        var (p, ocr, tr, ov) = Make(settleMs: 300);
        ocr.ByFrame[1] = ("Hello", 0);
        ocr.ByFrame[2] = ("Hello there", 0);
        ocr.ByFrame[3] = ("Hello there my friend", 0);
        p.Submit(F(1, 10)); await Task.Delay(40);
        p.Submit(F(2, 100)); await Task.Delay(40);
        p.Submit(F(3, 200));
        Assert.True(await WaitUntil(() => ov.Shown.Contains("AR:Hello there my friend")));
        await Task.Delay(500);
        Assert.Equal(1, tr.Calls);          // the half-typed versions were never translated
        Assert.Single(ov.Shown);
        await p.DisposeAsync();
    }

    [Fact]
    public async Task Periodic_ocr_refresh_finds_text_updates_missed_by_visual_change_detection()
    {
        var (p, ocr, _, ov) = Make(settleMs: 20);
        ocr.ByFrame[1] = ("First dialogue", 0);
        ocr.ByFrame[20] = ("Second dialogue", 0);

        p.Submit(F(1, 77));
        Assert.True(await WaitUntil(() => ov.Shown.Contains("AR:First dialogue")));

        // Same sampled pixels: periodic OCR must still inspect the latest frame and catch changed text.
        await Task.Delay(1050);
        p.Submit(F(20, 77));

        Assert.True(await WaitUntil(() => ov.Shown.Contains("AR:Second dialogue")));
        await p.DisposeAsync();
    }

    [Fact]
    public async Task Continuous_animation_still_scans_latest_frame_on_a_bounded_ocr_cadence()
    {
        var (p, ocr, _, ov) = Make(settleMs: 20);
        ocr.ByFrame[1] = ("First menu", 0);
        ocr.ByFrame[30] = ("New dialogue appeared", 0);

        p.Submit(F(1, 77));
        Assert.True(await WaitUntil(() => ov.Shown.Contains("AR:First menu")));

        // Keep submitting visually different frames faster than OCR can process them.
        for (int i = 2; i <= 30; i++)
        {
            ocr.ByFrame[i] = ("New dialogue appeared", 0);
            p.Submit(F(i, (byte)(77 + i)));
            await Task.Delay(20);
        }

        Assert.True(await WaitUntil(() => ov.Shown.Contains("AR:New dialogue appeared")));
        await p.DisposeAsync();
    }

    [Fact]
    public async Task Busy_background_does_not_starve_the_translation()
    {
        var (p, ocr, _, ov) = Make(settleMs: 40);
        for (int i = 1; i <= 80; i++) ocr.ByFrame[i] = ("Run now", 30);
        for (int i = 1; i <= 80; i++) { p.Submit(F(i, (byte)(i * 3 % 250))); await Task.Delay(15); }   // video-like noise every frame
        Assert.True(await WaitUntil(() => ov.Shown.Contains("AR:Run now")));
        await p.DisposeAsync();
    }

    [Fact]
    public async Task Sentence_continuing_in_the_next_box_is_translated_together()
    {
        var (p, ocr, _, ov) = Make(settleMs: 50);
        ocr.ByFrame[1] = ("I don't know what to do about", 0);
        ocr.ByFrame[2] = ("the situation.", 0);
        p.Submit(F(1, 10));
        Assert.True(await WaitUntil(() => ov.Shown.Count == 1));
        p.Submit(F(2, 200));
        Assert.True(await WaitUntil(() => ov.Shown.Contains("AR:I don't know what to do about the situation.")));
        await p.DisposeAsync();
    }

    [Fact]
    public async Task Translation_is_not_cleared_by_a_few_empty_reads_while_the_camera_moves()
    {
        var ocr = new FakeOcr(); var tr = new FakeTranslator(); var ov = new RecordingOverlay();
        await using var p = new TranslationPipeline(ocr, new TranslationResolver(tr, new TranslationCache()), ov,
            new PipelineOptions { SettleDelay = TimeSpan.FromMilliseconds(30), ClearDelay = TimeSpan.FromMilliseconds(700) });
        p.Start();
        ocr.ByFrame[1] = ("Hello there friend", 0);
        ocr.ByFrame[2] = ("", 0); ocr.ByFrame[3] = ("xx", 0);             // blur/motion: nothing readable
        ocr.ByFrame[4] = ("Hello there friend", 0);                        // readable again
        p.Submit(F(1, 10));
        Assert.True(await WaitUntil(() => ov.Shown.Count == 1));
        p.Submit(F(2, 90)); await Task.Delay(60);
        p.Submit(F(3, 160)); await Task.Delay(60);
        p.Submit(F(4, 230));
        await Task.Delay(1200);
        Assert.Equal(0, ov.Clears);                                         // never flickered away
        Assert.Single(ov.Shown);                                            // and was not translated again
    }

    [Fact]
    public async Task Translation_is_cleared_when_the_text_really_disappears()
    {
        var ocr = new FakeOcr(); var tr = new FakeTranslator(); var ov = new RecordingOverlay();
        await using var p = new TranslationPipeline(ocr, new TranslationResolver(tr, new TranslationCache()), ov,
            new PipelineOptions { SettleDelay = TimeSpan.FromMilliseconds(30), ClearDelay = TimeSpan.FromMilliseconds(300) });
        p.Start();
        ocr.ByFrame[1] = ("Hello there friend", 0);
        ocr.ByFrame[2] = ("", 0);
        p.Submit(F(1, 10));
        Assert.True(await WaitUntil(() => ov.Shown.Count == 1));
        p.Submit(F(2, 200));
        Assert.True(await WaitUntil(() => ov.Clears >= 1));
    }

    [Theory]
    [InlineData("Find the key", true)]
    [InlineData("I am", true)]
    [InlineData("Press E to open", true)]
    [InlineData("ke tt", false)]
    [InlineData("#$% 12", false)]
    [InlineData("", false)]
    public void Garbage_is_not_text(string s, bool expected) => Assert.Equal(expected, TextQuality.LooksLikeText(s));

    [Theory]
    [InlineData("•ght", false)]
    [InlineData("•ght—", false)]
    [InlineData("l!Jiii", false)]
    [InlineData("Li :Peter", false)]
    [InlineData("Wi :Peter", false)]
    [InlineData("#ps5pro #ps5 #ps5gameplay 656", false)]
    [InlineData("Ctrl + Alt + T", false)]
    [InlineData("P ter ow some insects, and uh, birds, reptiles can Just u 'Wot across a pond?", false)]
    [InlineData("Press E to open", true)]
    public void Region_ocr_garbage_is_rejected_without_changing_general_text_quality(string s, bool expected) =>
        Assert.Equal(expected, TextQuality.LooksLikeRegionText(s));

    [Fact]
    public async Task Persistent_small_ocr_difference_is_accepted_as_a_new_dialogue()
    {
        var (p, ocr, tr, ov) = Make(settleMs: 20);
        ocr.ByFrame[1] = ("Find the golden key quickly", 0);
        ocr.ByFrame[2] = ("Find the golden kcy quickly", 0);
        ocr.ByFrame[3] = ("Find the golden kcy quickly", 0);

        p.Submit(F(1, 10));
        Assert.True(await WaitUntil(() => ov.Shown.Contains("AR:Find the golden key quickly")));

        // A single similar OCR result is treated as a possible recognition wobble.
        p.Submit(F(2, 100));
        await Task.Delay(80);
        Assert.DoesNotContain("AR:Find the golden kcy quickly", ov.Shown);

        // The same alternative on a second OCR pass is stable text, not jitter.
        p.Submit(F(3, 210));
        Assert.True(await WaitUntil(() => ov.Shown.Contains("AR:Find the golden kcy quickly")));
        Assert.Equal(2, tr.Calls);
        await p.DisposeAsync();
    }

    [Theory]
    [InlineData("Find the golden key quickly", "Find the golden kcy quickly", true)]   // one misread letter
    [InlineData("Find the golden key", "Find the golden key now", false)]              // text grew
    [InlineData("Find the golden key quickly", "Open the silver door slowly", false)]
    public void Jitter_detection(string a, string b, bool expected) => Assert.Equal(expected, TextQuality.IsJitterOf(a, b));

    [Theory]
    [InlineData("I don't know what to do about", "the situation.", true)]
    [InlineData("I don't know what to do about", "The situation.", false)]   // new sentence
    [InlineData("It is over.", "and then nothing", false)]                    // previous sentence was finished
    [InlineData("Health", "ammo", false)]                                     // short UI labels are never merged
    public void Continuation_rules(string prev, string next, bool expected) =>
        Assert.Equal(expected, SentenceRules.LooksLikeContinuation(prev, next));
    private sealed class InputRecordingTranslator : ITranslator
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
    public void Region_ocr_builder_moves_a_standalone_character_name_out_of_the_dialogue()
    {
        Assert.Equal("Arthur: We need to leave now.",
            RegionOcrTextBuilder.Build(new[] { "Arthur", "We need to leave now." }));
        Assert.Equal("", RegionOcrTextBuilder.Build(new[] { "Arthur" }));
    }

    [Fact]
    public void Region_ocr_builder_repairs_a_period_used_instead_of_the_speaker_separator()
    {
        const string built = "Peter: Mr. Parker.";
        var actual = RegionOcrTextBuilder.Build(new[] { "Peter. Mr. Parker." });

        Assert.Equal(built, actual);
        Assert.Equal("Mr. Parker.", SpeakerTextParser.GetTranslationBody(actual));
    }

    [Fact]
    public void Region_ocr_builder_discards_a_garbage_name_or_hud_line()
    {
        Assert.Equal("We need to leave now.",
            RegionOcrTextBuilder.Build(new[] { "A9!# 3@", "We need to leave now." }));
        Assert.Equal("Press E to open",
            RegionOcrTextBuilder.Build(new[] { "Press E to open" }));
    }

    [Fact]
    public async Task Region_mode_does_not_send_a_detected_character_name_to_the_translator()
    {
        var ocr = new FakeOcr();
        var translator = new InputRecordingTranslator();
        var overlay = new RecordingOverlay();
        await using var pipeline = new TranslationPipeline(ocr,
            new TranslationResolver(translator, new TranslationCache()), overlay,
            new PipelineOptions { SettleDelay = TimeSpan.FromMilliseconds(10) });
        (string Source, string Arabic)? translated = null;
        (string Raw, string Normalized, string Source, string Input, string Decision)? observed = null;
        pipeline.Translated += (_, source, arabic) => translated = (source, arabic);
        pipeline.OcrObserved += (_, raw, normalized, source, input, decision) =>
        {
            if (decision == "queued")
                observed = (raw, normalized, source, input, decision);
        };
        ocr.ByFrame[1] = ("Arthur: Get to the gate now!", 0);
        pipeline.Start();
        pipeline.Submit(F(1, 10));

        Assert.True(await WaitUntil(() => translated.HasValue));
        Assert.Equal(new[] { "Get to the gate now!" }, translator.Inputs.ToArray());
        Assert.Equal("Arthur: Get to the gate now!", translated!.Value.Source);
        Assert.Equal("AR:Get to the gate now!", translated.Value.Arabic);
        Assert.NotNull(observed);
        Assert.Equal("Arthur: Get to the gate now!", observed!.Value.Raw);
        Assert.Equal("Arthur: Get to the gate now!", observed.Value.Normalized);
        Assert.Equal("Arthur: Get to the gate now!", observed.Value.Source);
        Assert.Equal("Get to the gate now!", observed.Value.Input);
        Assert.Equal("queued", observed.Value.Decision);
    }
}

public class OverlaySinkTests
{
    [Fact]
    public void Three_argument_show_falls_back_to_the_two_argument_one()
    {
        var ov = new RecordingOverlay();
        IOverlaySink sink = ov;
        sink.Show(1, "ar", "en");
        Assert.Equal(new[] { "ar" }, ov.Shown.ToArray());
    }
}

public class MotionTests
{
    private static Frame F(long id, byte fill) =>
        new(id, 1, 64, 32, Enumerable.Repeat(fill, 64 * 32).ToArray(), Stopwatch.GetTimestamp());

    private static async Task<bool> WaitUntil(Func<bool> cond, int timeoutMs = 8000)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs) { if (cond()) return true; await Task.Delay(10); }
        return cond();
    }

    [Fact]
    public async Task Translation_stays_while_the_camera_keeps_moving_and_is_removed_only_after_things_calm_down()
    {
        var ocr = new FakeOcr(); var tr = new FakeTranslator(); var ov = new RecordingOverlay();
        await using var p = new TranslationPipeline(ocr, new TranslationResolver(tr, new TranslationCache()), ov,
            new PipelineOptions { SettleDelay = TimeSpan.FromMilliseconds(30), ClearDelay = TimeSpan.FromMilliseconds(300), MotionHold = TimeSpan.FromMilliseconds(900) });
        p.Start();
        ocr.ByFrame[1] = ("Hello there friend", 0);
        for (int i = 2; i <= 40; i++) ocr.ByFrame[i] = ("", 0);          // the moving picture is unreadable
        p.Submit(F(1, 10));
        Assert.True(await WaitUntil(() => ov.Shown.Count == 1));

        for (int i = 2; i <= 40; i++) { p.Submit(F(i, (byte)(i * 9 % 250))); await Task.Delay(50); }   // ~2 s of constant motion
        Assert.Equal(0, ov.Clears);                                       // never flickered away during the motion

        Assert.True(await WaitUntil(() => ov.Clears >= 1));               // gone once the picture is calm and there is really no text
    }
}
