using Flafyo.Core;
using Xunit;

namespace Flafyo.Core.Tests;

public sealed class GameTranslationMemoryTests
{
    [Fact]
    public void Saved_memory_is_loaded_for_the_same_language_pair()
    {
        var path = Path.Combine(Path.GetTempPath(), "flafyo-memory-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var memory = new GameTranslationMemory(path, "en", "ar");
            Assert.True(memory.Remember("  Open the door  ", "افتح الباب"));

            var reloaded = new GameTranslationMemory(path, "EN", "AR");

            Assert.True(reloaded.TryGet("Open the door", out var translation));
            Assert.Equal("افتح الباب", translation);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void Memory_from_another_language_pair_is_not_returned()
    {
        var path = Path.Combine(Path.GetTempPath(), "flafyo-memory-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            Assert.True(new GameTranslationMemory(path, "en", "ar").Remember("Start", "ابدأ"));
            var otherPair = new GameTranslationMemory(path, "en", "fr");

            Assert.False(otherPair.TryGet("Start", out _));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void Empty_entries_are_rejected_and_memory_starts_empty()
    {
        var path = Path.Combine(Path.GetTempPath(), "flafyo-memory-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var memory = new GameTranslationMemory(path, "en", "ar");
            Assert.False(memory.Remember(" ", "ignored"));
            Assert.False(memory.Remember("source", " "));
            Assert.Equal(0, memory.Count);
            Assert.True(memory.Remember("first", "one"));
            Assert.Equal(1, memory.Count);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}

