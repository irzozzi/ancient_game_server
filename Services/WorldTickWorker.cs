using AncientServer.Data;
using AncientServer.Models;
using AncientServer.Services.Combat;
using Microsoft.EntityFrameworkCore;
namespace AncientServer.Services;

// Durable deadlines are the source of truth. Restarting or delaying the worker cannot
// duplicate rewards: every transition rechecks state under row locks in its own context.
public sealed class WorldTickWorker(IServiceScopeFactory scopes, ILogger<WorldTickWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await TickAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception e) { logger.LogWarning("World tick failed: {ErrorType}", e.GetType().Name); }
        }
    }
    private async Task TickAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AncientGameContext>();
        var now = DateTime.UtcNow;
        await WorldAccess.OpenCentralIfReadyAsync(db, ct);
        var battles = await db.Set<Battle>().AsNoTracking().Where(x => x.Active && x.ReadyAtUtc <= now)
            .OrderBy(x => x.ReadyAtUtc).Take(100).Select(x => new { x.Id, x.PlayerId }).ToListAsync(ct);
        foreach (var battle in battles)
        {
            using var operation = scopes.CreateScope();
            var context = operation.ServiceProvider.GetRequiredService<AncientGameContext>();
            try { await BattleSession.FinishAsync(context, battle.PlayerId, battle.Id, false, TimeProvider.System, ct); }
            catch (Exception e) when (e is not OperationCanceledException) { logger.LogWarning("Battle transition failed: {ErrorType}", e.GetType().Name); }
        }
        var marches = await db.Set<March>().AsNoTracking().Where(x => x.Active && x.Status != "battling" && x.ArrivesAtUtc <= now)
            .OrderBy(x => x.ArrivesAtUtc).Take(100).Select(x => new { x.Id, x.OwnerId }).ToListAsync(ct);
        foreach (var hint in marches)
        {
            using var operation = scopes.CreateScope();
            var context = operation.ServiceProvider.GetRequiredService<AncientGameContext>();
            try
            {
                var result = await MarchJourney.AdvanceAsync(context, hint.OwnerId, hint.Id, false, TimeProvider.System, ct);
                var march = result.March;
                if (result.Code == "OK" && march is { Active: true, Status: "arrived" } && march.Kind is "camp" or "dungeon" or "city")
                {
                    // A separate context avoids stale tracked rows after the advance transaction.
                    using var engagement = scopes.CreateScope();
                    var combatDb = engagement.ServiceProvider.GetRequiredService<AncientGameContext>();
                    var combat = await BattleSession.StartAsync(combatDb, march.OwnerId, march.Kind, march.TargetId,
                        march.SquadId, "march-" + march.Id, TimeProvider.System, ct, march.Id);
                    if (combat.Code != "OK")
                        await MarchJourney.AdvanceAsync(context, hint.OwnerId, hint.Id, true, TimeProvider.System, ct);
                }
            }
            catch (Exception e) when (e is not OperationCanceledException) { logger.LogWarning("March transition failed: {ErrorType}", e.GetType().Name); }
        }
    }
}
