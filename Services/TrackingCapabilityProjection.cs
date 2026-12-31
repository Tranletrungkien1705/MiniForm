using System.Security.Cryptography;
using System.Text;

namespace MiniForm.Services;

internal static class TrackingCapabilityProjection
{
    internal const int MaxChars = 64 * 1024;
    private const int MaxCandidates = 4096;
    internal static bool IsHex(char c) => c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F';

    // Compare the same normalized 12 ASCII hex characters used by public tracking.
    internal static string? Redact(string? text, string? storedHash)
    {
        if (text is null || text.Length > MaxChars) return null;
        if (string.IsNullOrWhiteSpace(storedHash)) return text; // no usable public capability
        var hash = storedHash.Trim();
        if (hash.Length != 64 || !hash.All(IsHex)) return null;
        var expected = Convert.FromHexString(hash);
        Span<byte> candidate = stackalloc byte[12];
        Span<byte> digest = stackalloc byte[32];
        var run = 0;
        var candidates = 0;
        var last = 0;
        StringBuilder? safe = null;
        for (var i = 0; i < text.Length; i++)
        {
            if (!IsHex(text[i])) { run = 0; continue; }
            if (++run < candidate.Length) continue;
            if (++candidates > MaxCandidates) return null;
            var start = i - candidate.Length + 1;
            for (var j = 0; j < candidate.Length; j++)
                candidate[j] = (byte)char.ToUpperInvariant(text[start + j]);
            SHA256.HashData(candidate, digest);
            if (!CryptographicOperations.FixedTimeEquals(expected, digest)) continue;

            safe ??= new StringBuilder(text.Length);
            if (start >= last) safe.Append(text, last, start - last).Append("[redacted]");
            last = i + 1;
        }
        return safe is null ? text : safe.Append(text, last, text.Length - last).ToString();
    }
}
