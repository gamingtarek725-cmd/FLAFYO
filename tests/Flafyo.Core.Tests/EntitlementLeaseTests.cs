using System.Security.Cryptography;
using System.Text.Json;
using Flafyo.Core;
using Xunit;

namespace Flafyo.Core.Tests;

public class EntitlementLeaseTests
{
    [Fact]
    public void RejectsTamperingWrongDeviceAndExpiredLeases()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var now = DateTimeOffset.UtcNow;
        var lease = new EntitlementLease("account", "device", 1, now, now.AddHours(1),
            AccessLevel.Subscription, 0);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(lease);
        var signed = new SignedLease(Convert.ToBase64String(bytes),
            Convert.ToBase64String(key.SignData(bytes, HashAlgorithmName.SHA256)));
        var publicKey = key.ExportSubjectPublicKeyInfoPem();
        Assert.Equal(lease, EntitlementLeaseVerifier.Verify(signed, publicKey, "device", now));
        Assert.Null(EntitlementLeaseVerifier.Verify(signed, publicKey, "other", now));
        Assert.Null(EntitlementLeaseVerifier.Verify(signed, publicKey, "device", now.AddHours(1)));
        Assert.Null(EntitlementLeaseVerifier.Verify(signed with { Payload = "AA==" }, publicKey, "device", now));
        Assert.Null(EntitlementLeaseVerifier.Verify(signed with { Signature = "invalid" }, publicKey, "device", now));
    }
}
