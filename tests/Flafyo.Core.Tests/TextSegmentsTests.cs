using Flafyo.Core;
using Xunit;

namespace Flafyo.Core.Tests;

public sealed class TextSegmentsTests
{
    [Fact]
    public void SplitsRealLineEndings()
    {
        Assert.Equal(new[] { "First", "Second", "Third" },
            TextSegments.SplitLines(" First\r\nSecond\rThird\n"));
    }

    [Fact]
    public void DoesNotSplitSurrogatePairs()
    {
        var parts = TextSegments.SplitLongText("abc😀def", 4).ToArray();
        Assert.Equal(new[] { "abc", "😀de", "f" }, parts);
        Assert.Equal("abc😀def", string.Concat(parts));
    }

    [Fact]
    public void RejectsTooSmallLimit()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => TextSegments.SplitLongText("abc", 1).ToArray());
    }
}
