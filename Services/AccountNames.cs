using AncientServer.Data;
using Microsoft.EntityFrameworkCore;

namespace AncientServer.Services;

internal static class AccountNames
{
    internal static string Key(string name) => name.Trim().ToLowerInvariant();

    internal static Task LockAsync(AncientGameContext db, string key, CancellationToken ct = default) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 917002))", ct);
}
