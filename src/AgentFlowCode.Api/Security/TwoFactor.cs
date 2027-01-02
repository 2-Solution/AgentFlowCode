namespace AgentFlowCode.Api.Security;

using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

/// <summary>
/// Numbers of an authenticator app (TOTP, RFC 6238: SHA-1, 30 seconds, six
/// digits, which every app knows) and the codes for an emergency (ADR 0064).
/// </summary>
public static class TwoFactor
{
    public const int SecondsOfANumber = 30;
    public const int EmergencyCodes = 10;
    private const string Letters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567"; // Base32, RFC 4648.

    public static string NewKey() => RandomNumberGenerator.GetString(Letters, 32);

    /// <summary>What an app reads from the picture.</summary>
    public static string Address(string key, string userName) =>
        $"otpauth://totp/AgentFlowCode:{Uri.EscapeDataString(userName)}?secret={key}&issuer=AgentFlowCode";

    public static long StepAt(DateTimeOffset time) => time.ToUnixTimeSeconds() / SecondsOfANumber;

    public static string NumberAt(string key, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
#pragma warning disable CA5350 // The standard the apps follow; its strength does not rest on collisions.
        var hash = HMACSHA1.HashData(Bytes(key), counter);
#pragma warning restore CA5350
        var number = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 15, 4)) & int.MaxValue;
        return (number % 1_000_000).ToString("000000", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The step a number belongs to, or null. One step before and after counts,
    /// because clocks differ; a step up to the last one used does not.
    /// </summary>
    public static long? StepOf(string key, string number, DateTimeOffset now, long lastUsed)
    {
        long? found = null;
        for (var step = StepAt(now) - 1; step <= StepAt(now) + 1; step++)
        {
            if (Same(NumberAt(key, step), number) && step > lastUsed)
            {
                found ??= step;
            }
        }

        return found;
    }

    /// <summary>Shown once; only their hashes are kept. 50 random bits each, so a plain hash is enough.</summary>
    public static IReadOnlyList<string> NewEmergencyCodes() =>
        [.. Enumerable.Range(0, EmergencyCodes).Select(_ => RandomNumberGenerator.GetString(Letters, 5) + "-" + RandomNumberGenerator.GetString(Letters, 5))];

    public static string HashesOf(IEnumerable<string> codes) => string.Join(',', codes.Select(HashOf));

    /// <summary>The hashes without the one of this code, or null when it is none of them.</summary>
    public static string? Without(string? hashes, string code)
    {
        var all = (hashes ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries);
        var left = all.Where(h => !Same(h, HashOf(code))).ToList();
        return left.Count == all.Length ? null : string.Join(',', left);
    }

    private static string HashOf(string code) =>
        SignInService.HashOf(new string([.. code.ToUpperInvariant().Where(char.IsAsciiLetterOrDigit)]));

    private static bool Same(string a, string b) => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    private static byte[] Bytes(string key)
    {
        var bytes = new List<byte>(key.Length * 5 / 8);
        int bits = 0, value = 0;
        foreach (var letter in key)
        {
            value = ((value << 5) | Letters.IndexOf(letter, StringComparison.Ordinal)) & 0xFFFF;
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                bytes.Add((byte)(value >> bits));
            }
        }

        return [.. bytes];
    }
}
