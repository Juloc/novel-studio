using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Base.Data;
using Npgsql;

namespace NovelStudio.Studio;

/// <summary>The key of the worker: 32 random bytes of the system's generator, shown once; only its SHA-256 is kept and it is compared in constant time (SEC-07).</summary>
public static class WorkerKeys
{
    public static string NewKey() => "nsw_" + Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));

    public static async Task<bool> MatchesAsync(NpgsqlDataSource db, string key, CancellationToken ct)
    {
        if (key.Length is 0 or > 100) return false;
        var given = Hash(key);
        var known = await db.QueryAsync("select hash from worker_keys where revoked_at is null", static r => r.GetFieldValue<byte[]>(0), ct);
        var match = false;
        foreach (var hash in known) match |= CryptographicOperations.FixedTimeEquals(hash, given);
        return match;
    }

    /// <summary>Remembers that the worker asked, at most once a minute.</summary>
    public static Task SeenAsync(NpgsqlDataSource db, string key, DateTimeOffset now, CancellationToken ct) =>
        db.ExecAsync("update worker_keys set seen_at = $2 where hash = $1 and revoked_at is null and (seen_at is null or seen_at < $3)", ct, Hash(key), now, now.AddMinutes(-1));
}
