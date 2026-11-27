using ArkManager.Core;

namespace ArkManager.Infrastructure;

public sealed class ScheduleStore(Storage storage, ServerManager manager)
{
    private readonly object gate = new();
    private string Location => Path.Combine(storage.Data, "schedules.json");

    public IReadOnlyList<Schedule> List(Guid profileId)
    {
        lock (gate)
            return Load().Where(schedule => schedule.ProfileId == profileId).OrderBy(schedule => schedule.NextRun).ToArray();
    }

    public Schedule Create(Guid profileId, Operation operation, int interval, DateTimeOffset next, string? message,
        DayOfWeek[]? weekdays = null, TimeOnly? localTime = null, string? timeZoneId = null)
    {
        manager.Profile(profileId);
        if (operation is not (Operation.Backup or Operation.Restart or Operation.Update or Operation.Announce or
                Operation.Start or Operation.Stop or Operation.InstallMods or Operation.UpdateAndRestart or Operation.BackupAndRestart or Operation.CheckUpdate))
            throw new ManagerException("This operation cannot be scheduled.");
        if (next <= DateTimeOffset.UtcNow.AddSeconds(-30))
            throw new ManagerException("Choose a future start time.");
        if (weekdays is null && interval is < 1 or > 525600)
            throw new ManagerException("Repeat intervals must be between 1 minute and 365 days.");
        if (weekdays is not null && (weekdays.Length == 0 || weekdays.Length > 7 ||
            weekdays.Distinct().Count() != weekdays.Length || weekdays.Any(day => !Enum.IsDefined(day)) || localTime is null))
            throw new ManagerException("Select at least one weekday and a valid time.");
        if (operation == Operation.Announce && (string.IsNullOrWhiteSpace(message) || message.Length > 1000 ||
                message.Any(char.IsControl)))
            throw new ManagerException("Enter an announcement of up to 1,000 characters on one line.");

        var zone = weekdays is null ? null : ResolveZone(timeZoneId ?? TimeZoneInfo.Local.Id);
        if (zone is not null)
            next = NextWeekly(next.AddTicks(-1), weekdays!, localTime!.Value, zone);
        var task = new Schedule(Guid.NewGuid(), profileId, operation, interval, next.ToUniversalTime(), message,
            Weekdays: weekdays, LocalTime: localTime, TimeZoneId: zone?.Id);
        lock (gate)
        {
            var all = Load();
            all.Add(task);
            Storage.Save(Location, all);
        }
        return task;
    }

    public void Delete(Guid profileId, Guid taskId)
    {
        lock (gate)
        {
            var all = Load();
            all.RemoveAll(task => task.Id == taskId && task.ProfileId == profileId);
            Storage.Save(Location, all);
        }
    }

    public IReadOnlyList<Schedule> ClaimDue(DateTimeOffset now)
    {
        lock (gate)
        {
            var all = Load();
            var due = new List<Schedule>();
            for (var index = 0; index < all.Count; index++)
            {
                var task = all[index];
                if (task.NextRun > now || task.Result == "Running")
                    continue;
                var next = NextOccurrence(task, now);
                all[index] = task with
                {
                    NextRun = next,
                    LastRun = now,
                    Result = "Running"
                };
                due.Add(task);
            }
            if (due.Count != 0)
                Storage.Save(Location, all);
            return due;
        }
    }

    public void Complete(Guid taskId, string result)
    {
        lock (gate)
        {
            var all = Load();
            var index = all.FindIndex(task => task.Id == taskId);
            if (index < 0)
                return;
            all[index] = WithResult(all[index], result);
            Storage.Save(Location, all);
        }
    }

    public void Recover(ISet<Guid> profiles)
    {
        lock (gate)
        {
            var all = Load();
            var removed = all.RemoveAll(task => !profiles.Contains(task.ProfileId));
            var recovered = all.Where(task => task.Result == "Running").ToArray();
            foreach (var task in recovered)
                all[all.IndexOf(task)] = WithResult(task, "Interrupted when the manager stopped.");
            if (removed != 0 || recovered.Length != 0)
                Storage.Save(Location, all);
        }
    }

    private static DateTimeOffset NextOccurrence(Schedule task, DateTimeOffset now)
    {
        if (task.Weekdays is { Length: > 0 } days && task.LocalTime is { } time && task.TimeZoneId is { } zone)
            return NextWeekly(now, days, time, ResolveZone(zone));

        var interval = TimeSpan.FromMinutes(task.IntervalMinutes);
        var elapsed = (now - task.NextRun).Ticks / interval.Ticks + 1;
        return task.NextRun.AddTicks(elapsed * interval.Ticks);
    }

    public static DateTimeOffset NextWeekly(DateTimeOffset after, IReadOnlyList<DayOfWeek> weekdays, TimeOnly clock, TimeZoneInfo zone)
    {
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(after, zone).Date);
        for (var offset = 0; offset < 15; offset++)
        {
            var day = date.AddDays(offset);
            if (!weekdays.Contains(day.DayOfWeek))
                continue;
            var local = day.ToDateTime(clock, DateTimeKind.Unspecified);
            if (zone.IsInvalidTime(local))
                continue;
            var utc = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, zone));
            if (utc > after)
                return utc;
        }
        throw new ManagerException("No following occurrence was found for this weekly schedule.");
    }

    private static TimeZoneInfo ResolveZone(string id)
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (TimeZoneNotFoundException) { throw new ManagerException("This host does not recognize the schedule time zone."); }
        catch (InvalidTimeZoneException) { throw new ManagerException("The schedule time zone is invalid."); }
    }

    private static Schedule WithResult(Schedule task, string result)
    {
        var history = (task.History ?? []).Prepend(new ScheduleRun(DateTimeOffset.UtcNow, result)).Take(20).ToArray();
        return task with { Result = result, History = history };
    }

    private List<Schedule> Load() => Storage.Read<List<Schedule>>(Location) ?? [];
}





