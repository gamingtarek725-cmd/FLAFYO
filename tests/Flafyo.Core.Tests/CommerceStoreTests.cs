using System.Security.Cryptography;
using Flafyo.Commerce;
using Flafyo.Core;
using Xunit;

namespace Flafyo.Core.Tests;

public class CommerceStoreTests
{
    [Fact]
    public async Task ConcurrentCallbacksCreditOnceAndSurviveReopening()
    {
        var directory = Path.Combine(Path.GetTempPath(), "flafyo-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new CommerceStore(directory);
            await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
                store.CreditVerifiedAsync("account", new("receipt", true, true))));
            var reopened = await new CommerceStore(directory).CreditVerifiedAsync("account",
                new("receipt", true, true));
            Assert.Equal(TimeSpan.FromMinutes(60).Ticks, reopened.RewardTicks);
            Assert.Single(reopened.CreditedRewardIds!);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void ServerSignatureVerifiesWithPublicKey()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var now = DateTimeOffset.UtcNow;
        var lease = new EntitlementLease("account", "device", 2, now, now.AddMinutes(5),
            AccessLevel.Rewarded, TimeSpan.FromMinutes(5).Ticks);
        var signed = LeaseSigner.Sign(lease, key.ExportECPrivateKeyPem());
        Assert.Equal(lease, EntitlementLeaseVerifier.Verify(signed,
            key.ExportSubjectPublicKeyInfoPem(), "device", now));
    }
}
