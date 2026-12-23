using Flafyo.Core;
using Xunit;

namespace Flafyo.Core.Tests;

public sealed class SessionPerformanceTests
{
    [Fact]
    public void CalculatesAveragesAndMaximumWithoutRetainingText()
    {
        var performance = new SessionPerformance();
        performance.Add(10, 20, 35);
        performance.Add(30, 40, 75);
        performance.SetDropped(7);
        performance.SetDropped(3);
        var snapshot = performance.Snapshot();
        Assert.Equal(2, snapshot.Samples);
        Assert.Equal(20, snapshot.AverageOcrMs);
        Assert.Equal(30, snapshot.AverageTranslationMs);
        Assert.Equal(55, snapshot.AverageTotalMs);
        Assert.Equal(75, snapshot.MaxTotalMs);
        Assert.Equal(7, snapshot.DroppedItems);
        Assert.Contains("Samples: 2", snapshot.ToReport());
    }

    [Fact]
    public void IgnoresInvalidTimings()
    {
        var performance = new SessionPerformance();
        performance.Add(double.NaN, 1, 2);
        performance.Add(1, -1, 2);
        performance.Add(1, 2, double.PositiveInfinity);
        Assert.Equal(0, performance.Snapshot().Samples);
    }
}
