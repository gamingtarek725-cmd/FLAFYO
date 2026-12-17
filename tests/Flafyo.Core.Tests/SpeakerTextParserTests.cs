using System.Drawing;
using Flafyo.Core;
using Xunit;

namespace Flafyo.Core.Tests;

public class SpeakerTextParserTests
{
    private static OcrTextLine L(string text, int x, int y, int width, int height) =>
        new(text, new Rectangle(x, y, width, height));

    [Fact]
    public void Speaker_only_line_is_kept_and_joined_to_the_following_dialogue()
    {
        var blocks = BlockBuilder.Build(new[]
        {
            L("Tommy:", 100, 100, 64, 18),
            L("We need to find the exit.", 100, 122, 260, 20)
        });

        var block = Assert.Single(blocks);
        Assert.Equal("Tommy: We need to find the exit.", block.Text);
        Assert.Equal(BlockKind.Body, block.Kind);
    }

    [Fact]
    public void Short_initials_are_retained_as_speaker_labels()
    {
        var blocks = BlockBuilder.Build(new[]
        {
            L("CJ:", 100, 100, 34, 18),
            L("Get in the car.", 100, 122, 180, 20)
        });

        Assert.Equal("CJ: Get in the car.", Assert.Single(blocks).Text);
    }

    [Fact]
    public void Speaker_name_is_separated_from_translated_dialogue()
    {
        var block = new ScreenBlock("Tommy: We need to leave.", new Rectangle(0, 0, 300, 24), BlockKind.Body, 20);

        var parsed = SpeakerTextParser.Parse(block, "Tommy: لازم نمشي.");

        Assert.NotNull(parsed);
        Assert.Equal("Tommy", parsed.Name);
        Assert.Equal("لازم نمشي.", parsed.Body);
    }

    [Fact]
    public void Speaker_name_is_added_when_translation_omits_it()
    {
        var block = new ScreenBlock("Tommy: We need to leave.", new Rectangle(0, 0, 300, 24), BlockKind.Body, 20);

        var parsed = SpeakerTextParser.Parse(block, "لازم نمشي.");

        Assert.NotNull(parsed);
        Assert.Equal("Tommy", parsed.Name);
        Assert.Equal("لازم نمشي.", parsed.Body);
    }

    [Fact]
    public void All_caps_menu_headings_are_not_treated_as_speakers()
    {
        Assert.False(SpeakerTextParser.IsSpeakerCue("WARNING:"));
        Assert.Null(SpeakerTextParser.Parse(
            new ScreenBlock("WARNING: Enemy nearby", new Rectangle(0, 0, 200, 20), BlockKind.Heading, 20),
            "تحذير: العدو قريب"));
    }
}
