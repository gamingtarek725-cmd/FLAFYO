namespace Flafyo.Core;

// These transitions belong on the trusted service. Never accept verification
// flags, balances or subscription events directly from a desktop client.
public sealed record EntitlementLedger(
    bool HasReceivedReward = false,
    long RewardTicks = 0,
    string[]? CreditedRewardIds = null,
    long SubscriptionRevision = 0,
    DateTimeOffset? SubscriptionUntil = null,
    bool SubscriptionRevoked = false);

public sealed record VerifiedReward(string Id, bool Completed, bool Verified);
public sealed record VerifiedSubscription(long Revision, DateTimeOffset Until, bool Revoked);
public enum AccessLevel { Free, Rewarded, Subscription }

public static class EntitlementPolicy
{
    public static readonly TimeSpan MaximumReward = TimeSpan.FromMinutes(180);

    public static AccessLevel Access(EntitlementLedger ledger, DateTimeOffset now) =>
        !ledger.SubscriptionRevoked && ledger.SubscriptionUntil > now
            ? AccessLevel.Subscription
            : ledger.RewardTicks > 0 ? AccessLevel.Rewarded : AccessLevel.Free;

    public static EntitlementLedger Credit(EntitlementLedger ledger, VerifiedReward reward)
    {
        Validate(ledger);
        if (!reward.Verified || !reward.Completed || string.IsNullOrWhiteSpace(reward.Id))
            return ledger;
        var ids = ledger.CreditedRewardIds ?? [];
        if (ids.Contains(reward.Id, StringComparer.Ordinal)) return ledger;
        var grant = TimeSpan.FromMinutes(ledger.HasReceivedReward ? 30 : 60).Ticks;
        return ledger with
        {
            HasReceivedReward = true,
            RewardTicks = Math.Min(MaximumReward.Ticks, ledger.RewardTicks + grant),
            CreditedRewardIds = [.. ids, reward.Id]
        };
    }

    // Revisions must be assigned by the trusted service after verifying provider events.
    public static EntitlementLedger UpdateSubscription(EntitlementLedger ledger, VerifiedSubscription subscription)
    {
        Validate(ledger);
        if (subscription.Revision <= ledger.SubscriptionRevision) return ledger;
        return ledger with
        {
            SubscriptionRevision = subscription.Revision,
            SubscriptionUntil = subscription.Until,
            SubscriptionRevoked = subscription.Revoked
        };
    }

    // Pass elapsed monotonic time only while Premium functionality is in use.
    public static EntitlementLedger Consume(EntitlementLedger ledger, TimeSpan elapsed, DateTimeOffset now)
    {
        Validate(ledger);
        if (elapsed < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(elapsed));
        if (Access(ledger, now) != AccessLevel.Rewarded) return ledger;
        return ledger with { RewardTicks = Math.Max(0, ledger.RewardTicks - elapsed.Ticks) };
    }

    private static void Validate(EntitlementLedger ledger)
    {
        if (ledger.RewardTicks < 0 || ledger.RewardTicks > MaximumReward.Ticks ||
            ledger.SubscriptionRevision < 0 ||
            (ledger.RewardTicks > 0 && !ledger.HasReceivedReward))
            throw new ArgumentException("Invalid entitlement ledger.", nameof(ledger));
    }
}
