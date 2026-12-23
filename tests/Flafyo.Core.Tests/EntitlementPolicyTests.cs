using System.Text.Json;
using Flafyo.Core;
using Xunit;

namespace Flafyo.Core.Tests;

public class EntitlementPolicyTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-01-01T00:00:00Z");

    [Fact]
    public void RewardsRequireVerificationAndCompletionAndAreIdempotent()
    {
        var empty = new EntitlementLedger();
        Assert.Equal(empty, EntitlementPolicy.Credit(empty, new("a", false, true)));
        Assert.Equal(empty, EntitlementPolicy.Credit(empty, new("a", true, false)));
        var first = EntitlementPolicy.Credit(empty, new("a", true, true));
        Assert.Equal(TimeSpan.FromMinutes(60).Ticks, first.RewardTicks);
        Assert.Equal(first, EntitlementPolicy.Credit(first, new("a", true, true)));
        var second = EntitlementPolicy.Credit(first, new("b", true, true));
        Assert.Equal(TimeSpan.FromMinutes(90).Ticks, second.RewardTicks);
    }

    [Fact]
    public void BalanceIsCappedAndFirstRewardDoesNotResetAfterRestart()
    {
        var ledger = new EntitlementLedger();
        for (int i = 0; i < 10; i++)
            ledger = EntitlementPolicy.Credit(ledger, new(i.ToString(), true, true));
        Assert.Equal(EntitlementPolicy.MaximumReward.Ticks, ledger.RewardTicks);
        ledger = EntitlementPolicy.Consume(ledger, TimeSpan.FromHours(4), Now);
        ledger = JsonSerializer.Deserialize<EntitlementLedger>(JsonSerializer.Serialize(ledger))!;
        Assert.Equal(AccessLevel.Free, EntitlementPolicy.Access(ledger, Now));
        ledger = EntitlementPolicy.Credit(ledger, new("next", true, true));
        Assert.Equal(TimeSpan.FromMinutes(30).Ticks, ledger.RewardTicks);
    }

    [Fact]
    public void SubscriptionTakesPrecedenceAndRevocationIsImmediate()
    {
        var ledger = EntitlementPolicy.Credit(new(), new("a", true, true));
        ledger = EntitlementPolicy.UpdateSubscription(ledger, new(1, Now.AddDays(1), false));
        Assert.Equal(AccessLevel.Subscription, EntitlementPolicy.Access(ledger, Now));
        Assert.Equal(ledger, EntitlementPolicy.Consume(ledger, TimeSpan.FromMinutes(5), Now));
        Assert.Equal(AccessLevel.Rewarded, EntitlementPolicy.Access(ledger, Now.AddDays(1)));
        ledger = EntitlementPolicy.UpdateSubscription(ledger, new(2, Now.AddDays(1), true));
        Assert.Equal(AccessLevel.Rewarded, EntitlementPolicy.Access(ledger, Now));
        Assert.Equal(ledger, EntitlementPolicy.UpdateSubscription(ledger, new(1, Now.AddDays(2), false)));
    }

    [Fact]
    public void NegativeElapsedTimeIsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            EntitlementPolicy.Consume(new(), TimeSpan.FromSeconds(-1), Now));
    }
}
