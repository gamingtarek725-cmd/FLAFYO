using Flafyo.Core;
using Xunit;

namespace Flafyo.Core.Tests;

public class GameTitleGuardTests
{
    [Theory]
    [InlineData("I started Far Cry 3 yesterday.", "I started [1] yesterday.", "Far Cry 3")]
    [InlineData("Resident Evil 6 is installed.", "[1] is installed.", "Resident Evil 6")]
    [InlineData("Talk to Tommy near the gate.", "Talk to [1] near the gate.", "Tommy")]
    [InlineData("PC Building Simulator 2 is installed.", "[1] is installed.", "PC Building Simulator 2")]
    [InlineData("The Walking Dead is my favorite.", "[1] is my favorite.", "The Walking Dead")]
    [InlineData("Need for Speed Most Wanted Black Edition", "[1]", "Need for Speed Most Wanted Black Edition")]
    [InlineData("Ravenfield is installed.", "[1] is installed.", "Ravenfield")]
    [InlineData("Dying Light is set in Harran.", "[1] is set in Harran.", "Dying Light")]
    [InlineData("Rais is waiting near the tower.", "[1] is waiting near the tower.", "Rais")]
    [InlineData("Zere has more information.", "[1] has more information.", "Zere")]
    public void Known_game_names_are_masked_and_restored(string source, string expectedMasked, string expectedName)
    {
        var masked = GameTitleGuard.Protect(source, out var names);

        Assert.Equal(expectedMasked, masked);
        Assert.Equal(new[] { expectedName }, names);
        Assert.Equal(source, GameTitleGuard.Restore(masked, names));
    }

    [Fact]
    public void Arabic_numbered_placeholder_is_restored()
    {
        var source = "Resident Evil 6";
        GameTitleGuard.Protect(source, out var names);

        Assert.Equal("عنوان " + source, GameTitleGuard.Restore("عنوان [١]", names));
    }

    [Fact]
    public void Text_without_known_names_is_unchanged()
    {
        const string source = "Find the key and open the door.";
        Assert.Equal(source, GameTitleGuard.Protect(source, out var names));
        Assert.Empty(names);
    }

    [Fact]
    public async Task Resolver_restores_game_names_after_model_translation()
    {
        var translator = new PlaceholderTranslator();
        var resolver = new TranslationResolver(translator, new TranslationCache());

        var result = await resolver.ResolveAsync("Far Cry 3 is here.", CancellationToken.None);

        Assert.Equal("AR Far Cry 3", result.Text);
        Assert.Equal("[1] is here.", translator.Input);
    }

    private sealed class PlaceholderTranslator : ITranslator
    {
        public string? Input { get; private set; }

        public Task<string> TranslateAsync(string text, CancellationToken ct)
        {
            Input = text;
            return Task.FromResult("AR [1]");
        }
    }
}
