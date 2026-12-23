using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Flafyo.Core;

namespace Flafyo.Commerce;

// Server-side, single-host store. Keep this directory private to the service.
// Callers must authenticate accounts and verify provider events before invoking it.
public sealed class CommerceStore(string directory)
{
    public async Task<EntitlementLedger> UpdateAsync(string accountId,
        Func<EntitlementLedger, EntitlementLedger> update, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountId);
        ArgumentNullException.ThrowIfNull(update);
        Directory.CreateDirectory(directory);
        var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(accountId)));
        var path = Path.Combine(directory, name + ".json");
        var lockPath = Path.Combine(directory, name + ".lock");
        using var gate = await AcquireAsync(lockPath, ct).ConfigureAwait(false);
        EntitlementLedger ledger = new();
        if (File.Exists(path))
        {
            var json = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
            ledger = JsonSerializer.Deserialize<EntitlementLedger>(json)
                ?? throw new InvalidDataException("Invalid entitlement record.");
        }
        var result = update(ledger);
        await AtomicFile.WriteAllTextAsync(path, JsonSerializer.Serialize(result),
            cancellationToken: ct).ConfigureAwait(false);
        return result;
    }

    public Task<EntitlementLedger> CreditVerifiedAsync(string accountId, VerifiedReward reward,
        CancellationToken ct = default) =>
        UpdateAsync(accountId, ledger => EntitlementPolicy.Credit(ledger, reward), ct);

    public Task<EntitlementLedger> ApplyVerifiedSubscriptionAsync(string accountId,
        VerifiedSubscription subscription, CancellationToken ct = default) =>
        UpdateAsync(accountId, ledger => EntitlementPolicy.UpdateSubscription(ledger, subscription), ct);

    private static async Task<FileStream> AcquireAsync(string path, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (attempt < 100)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(50), ct).ConfigureAwait(false);
            }
        }
    }
}
