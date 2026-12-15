using System.Security.Cryptography;
using System.Text;

namespace CoWork.Server;

/// <summary>
/// Standard Webhooks (standardwebhooks.com): a message is signed with HMAC-SHA256 over "{webhook-id}.{webhook-timestamp}.{body}", with a secret
/// written "whsec_" + base64 of its bytes; webhook-signature holds one or more "v1,{base64 signature}" separated by spaces. A receiver refuses a
/// timestamp more than 5 minutes from its own clock.
/// </summary>
public static class StandardWebhooks
{
    public static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(5);

    /// <summary>A new secret, "whsec_" and 32 random bytes in base64.</summary>
    public static string NewSecret() => "whsec_" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    static byte[] KeyOf(string secret) => Convert.FromBase64String(secret.StartsWith("whsec_") ? secret[6..] : secret);

    /// <summary>The signature header for a message: "v1,{base64}".</summary>
    public static string Sign(string secret, string id, long timestamp, string body) =>
        "v1," + Convert.ToBase64String(HMACSHA256.HashData(KeyOf(secret), Encoding.UTF8.GetBytes($"{id}.{timestamp}.{body}")));

    /// <summary>Why a message isn't one the secrets signed, or null when one of them did and its timestamp is within the tolerance of
    /// <paramref name="now"/> (Unix seconds).</summary>
    public static string? Refusal(IEnumerable<string> secrets, string? id, string? timestamp, string? signature, string body, long now)
    {
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(timestamp) || string.IsNullOrWhiteSpace(signature)) return "it isn't signed (webhook-id, webhook-timestamp and webhook-signature are needed)";
        if (!long.TryParse(timestamp, out var ts)) return "its timestamp isn't a number";
        if (Math.Abs(now - ts) > Tolerance.TotalSeconds) return "its timestamp is more than 5 minutes from now";
        var given = signature.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(s => s.StartsWith("v1,")).Select(s => s[3..]).ToList();
        foreach (var secret in secrets)
        {
            byte[] expected;
            try { expected = Convert.FromBase64String(Sign(secret, id, ts, body)[3..]); } catch (FormatException) { continue; }
            foreach (var g in given)
            {
                byte[] got;
                try { got = Convert.FromBase64String(g); } catch (FormatException) { continue; }
                if (CryptographicOperations.FixedTimeEquals(expected, got)) return null;
            }
        }
        return "its signature doesn't match";
    }
}
