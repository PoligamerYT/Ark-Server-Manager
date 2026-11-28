using ArkManager.Core;
using ArkManager.Infrastructure;

namespace ArkManager.Web;

public sealed class ManagerWorker(ServerManager manager, ScheduleStore schedules, MetricsHistory metrics, ManagerOptions options, ILogger<ManagerWorker> logger) : BackgroundService
{
    private readonly Dictionary<Guid, DateTimeOffset> recoveryAttempts = new();
    private DateTimeOffset lastMetrics;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var profiles = manager.Profiles();
        schedules.Recover(profiles.Select(profile => profile.Id).ToHashSet());
        if (Environment.GetEnvironmentVariable("ARK_MANAGER_SKIP_AUTOSTART") != "1")
            foreach (var profile in profiles.Where(profile => profile.AutoStart))
                await ConsiderRecovery(profile, startup: true, stoppingToken);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                foreach (var batch in schedules.ClaimDue(DateTimeOffset.UtcNow).GroupBy(job => job.ProfileId))
                    _ = RunBatch(batch, stoppingToken);
                var currentProfiles = manager.Profiles();
                foreach (var profile in currentProfiles.Where(profile => profile.Recover && profile.StartRequested))
                    await ConsiderRecovery(profile, startup: false, stoppingToken);
                var now = DateTimeOffset.UtcNow;
                if (now - lastMetrics >= TimeSpan.FromMinutes(1))
                {
                    lastMetrics = now;
                    foreach (var profile in currentProfiles)
                        Sample(profile, now);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError("Background maintenance could not scan managed state. {Error}", ServerManager.Error(ex));
            }
        }
    }

    private void Sample(ServerProfile profile, DateTimeOffset now)
    {
        try
        {
            var status = manager.Status(profile.Id);
            if (status.Pid is not null && status.MemoryBytes is long memory && status.Cpu is double cpu)
                metrics.Add(profile.Id, new(now, cpu, memory));
        }
        catch (Exception exception)
        {
            logger.LogDebug("Could not sample metrics for profile {ProfileId}: {Failure}", profile.Id, ServerManager.Error(exception));
        }
    }

    private async Task ConsiderRecovery(ServerProfile profile, bool startup, CancellationToken token)
    {
        try
        {
            if (manager.Status(profile.Id).State != "Stopped")
                return;
            var now = DateTimeOffset.UtcNow;
            if (!startup && recoveryAttempts.TryGetValue(profile.Id, out var last) && now - last < TimeSpan.FromMinutes(2))
                return;
            recoveryAttempts[profile.Id] = now;
            await manager.RunAsync(profile.Id, Operation.Start, null, token);
        }
        catch (Exception ex)
        {
            logger.LogWarning("Automatic start failed for {ProfileId}. {Error}", profile.Id, ServerManager.Error(ex));
        }
    }

    private async Task RunBatch(IEnumerable<Schedule> batch, CancellationToken token)
    {
        foreach (var job in batch.OrderBy(job => job.NextRun))
        {
            if (token.IsCancellationRequested)
                return;
            await RunSchedule(job, token);
        }
    }

    private async Task RunSchedule(Schedule schedule, CancellationToken token)
    {
        string result;
        try
        {
            var grace = Math.Clamp(options.ScheduledRestartGraceMinutes, 0, 525600);
            if (grace > 0 && schedule.RunRequestedAt is null && schedule.Operation is (Operation.Restart or Operation.RestartIfRunning or Operation.ShutdownUpdateRestart) &&
                manager.StartedWithin(schedule.ProfileId, TimeSpan.FromMinutes(grace)))
                result = "Skipped because the server recently started.";
            else
            {
                await manager.RunAsync(schedule.ProfileId, schedule.Operation, schedule.Message, token);
                result = "Completed";
            }
        }
        catch (Exception ex)
        {
            result = ServerManager.Error(ex);
            logger.LogWarning("Schedule {ScheduleId} failed. {Error}", schedule.Id, result);
        }

        try { schedules.Complete(schedule.Id, result); }
        catch (Exception ex) { logger.LogWarning("Could not record schedule {ScheduleId}. {Error}", schedule.Id, ServerManager.Error(ex)); }
    }
}


