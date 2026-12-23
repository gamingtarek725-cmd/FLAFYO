using System.Security.Cryptography;
using System.Text.Json;
using Flafyo.Core;

namespace Flafyo.Commerce;

// Instantiate only on the server with a secret-managed P-256 private key.
public static class LeaseSigner
{
    public static SignedLease Sign(EntitlementLease lease, string privateKeyPem)
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(privateKeyPem);
        if (key.KeySize != 256) throw new ArgumentException("A P-256 key is required.");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(lease);
        return new(Convert.ToBase64String(bytes),
            Convert.ToBase64String(key.SignData(bytes, HashAlgorithmName.SHA256)));
    }
}
