using System.Security.Cryptography;
using System.Text.Json;

namespace Flafyo.Core;

public sealed record EntitlementLease(string AccountId, string DeviceId, long Revision,
    DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt, AccessLevel Level, long RewardTicks);
public sealed record SignedLease(string Payload, string Signature);

// The service signs the exact serialized payload bytes with ECDSA P-256.
// The desktop receives only the public key. A lease is short lived and device bound.
public static class EntitlementLeaseVerifier
{
    public static EntitlementLease? Verify(SignedLease signed, string publicKeyPem,
        string deviceId, DateTimeOffset now)
    {
        try
        {
            var payload = Convert.FromBase64String(signed.Payload);
            var signature = Convert.FromBase64String(signed.Signature);
            if (payload.Length > 8192 || signature.Length > 128) return null;
            using var key = ECDsa.Create();
            key.ImportFromPem(publicKeyPem);
            if (key.KeySize != 256 || !key.VerifyData(payload, signature, HashAlgorithmName.SHA256))
                return null;
            var lease = JsonSerializer.Deserialize<EntitlementLease>(payload);
            if (lease is null || string.IsNullOrWhiteSpace(lease.AccountId) ||
                string.IsNullOrWhiteSpace(deviceId) || lease.DeviceId != deviceId ||
                lease.Revision < 0 || lease.IssuedAt > now || lease.ExpiresAt <= now ||
                lease.ExpiresAt - lease.IssuedAt > TimeSpan.FromHours(24) ||
                lease.RewardTicks < 0 || lease.RewardTicks > EntitlementPolicy.MaximumReward.Ticks ||
                !Enum.IsDefined(lease.Level) ||
                (lease.Level == AccessLevel.Rewarded && lease.RewardTicks == 0))
                return null;
            return lease;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or
            JsonException or ArgumentException)
        {
            return null;
        }
    }
}

// Session time comes from a monotonic clock and stops while the feature is idle.
public sealed class RewardUsageClock(TimeProvider time)
{
    private long? _started;
    public void Start() => _started ??= time.GetTimestamp();
    public TimeSpan Checkpoint()
    {
        if (_started is not long start) return TimeSpan.Zero;
        long end = time.GetTimestamp();
        _started = end;
        return time.GetElapsedTime(start, end);
    }
    public TimeSpan Stop()
    {
        var elapsed = Checkpoint();
        _started = null;
        return elapsed;
    }
}
