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
        if (next <= DateTimeOffset.UtcNow.AddSeconds(-30))
            throw new ManagerException("Choose a future start time.");
        var task = ValidateTemplateSchedule(profileId, operation, interval, next, message, weekdays, localTime, timeZoneId, false);
        lock (gate)
        {
            var all = Load();
            all.Add(task);
            Storage.Save(Location, all);
        }
        return task;
    }

    public static Schedule ValidateTemplateSchedule(Guid profileId, Operation operation, int interval, DateTimeOffset next,
        string? message, DayOfWeek[]? weekdays, TimeOnly? localTime, string? timeZoneId, bool isPaused)
    {
        if (operation is not (Operation.Backup or Operation.Restart or Operation.Update or Operation.Announce or
                Operation.Start or Operation.Stop or Operation.InstallMods or Operation.UpdateAndRestart or Operation.BackupAndRestart or Operation.CheckUpdate or
                Operation.RestartIfRunning or Operation.StopAndUpdate or Operation.ShutdownUpdateRestart or Operation.BackupLive))
            throw new ManagerException("This operation cannot be scheduled.");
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
        return new Schedule(Guid.NewGuid(), profileId, operation, interval, next.ToUniversalTime(), message,
            Weekdays: weekdays, LocalTime: localTime, TimeZoneId: zone?.Id, IsPaused: isPaused);
    }

    public int ImportLegacy(Guid profileId, IReadOnlyList<LegacySchedule> drafts, DateTimeOffset now, string timeZoneId)
    {
        manager.Profile(profileId);
        var zone = drafts.Any(draft => draft.LocalTime is not null) ? ResolveZone(timeZoneId) : null;
        var tasks = drafts.Select(draft =>
        {
            DateTimeOffset start;
            if (draft.LocalTime is TimeOnly clock)
            {
                if (draft.Operation is not (Operation.Stop or Operation.Restart or Operation.StopAndUpdate or Operation.ShutdownUpdateRestart) ||
                    draft.IntervalMinutes != 0 || draft.Weekdays is not { Length: >= 1 and <= 7 } days ||
                    days.Distinct().Count() != days.Length || days.Any(day => !Enum.IsDefined(day)))
                    throw new ManagerException("Invalid weekly shutdown schedule.");
                start = NextWeekly(now, days, clock, zone!);
            }
            else
            {
                if (draft.Operation is not (Operation.BackupLive or Operation.UpdateAndRestart) || draft.Weekdays is not null ||
                    draft.IntervalMinutes is < 1 or > 525600)
                    throw new ManagerException("Invalid backup or update schedule.");
                start = now.AddMinutes(draft.IntervalMinutes);
            }
            return new Schedule(Guid.NewGuid(), profileId, draft.Operation, draft.IntervalMinutes, start,
                Weekdays: draft.Weekdays, LocalTime: draft.LocalTime, TimeZoneId: draft.LocalTime is null ? null : zone!.Id);
        }).ToArray();
        lock (gate)
        {
            var all = Load();
            var count = 0;
            foreach (var task in tasks)
            {
                if (all.Any(existing => existing.ProfileId == task.ProfileId && existing.Operation == task.Operation &&
                    existing.IntervalMinutes == task.IntervalMinutes && existing.TimeZoneId == task.TimeZoneId &&
                    existing.LocalTime == task.LocalTime && (existing.Weekdays ?? []).Order().SequenceEqual((task.Weekdays ?? []).Order())))
                    continue;
                all.Add(task);
                count++;
            }
            if (count != 0)
                Storage.Save(Location, all);
            return count;
        }
    }

    public void CopyTemplateSchedules(Guid profileId, IReadOnlyList<Schedule> templates)
        => CopyTemplateSchedules(profileId, templates, null);

    public void CopyTemplateSchedules(Guid profileId, IReadOnlyList<Schedule> templates, Action? applySettings)
    {
        if (templates.Count == 0)
        {
            applySettings?.Invoke();
            return;
        }
        manager.Profile(profileId);
        var now = DateTimeOffset.UtcNow;
        var copies = templates.Select(task => task with
        {
            Id = Guid.NewGuid(), ProfileId = profileId,
            NextRun = task.NextRun > now ? task.NextRun : NextOccurrence(task, now),
            LastRun = null, Result = null, History = null, RunRequestedAt = null
        }).ToArray();
        lock (gate)
        {
            var all = Load();
            var original = all.ToArray();
            foreach (var task in copies)
            {
                if (applySettings is not null && all.Any(existing => existing.ProfileId == profileId && MatchesTemplateSchedule(existing, task)))
                    continue;
                all.Add(task);
            }
            var changed = all.Count != original.Length;
            if (changed) Storage.Save(Location, all);
            try { applySettings?.Invoke(); }
            catch
            {
                if (changed) Storage.Save(Location, original);
                throw;
            }
        }
    }

    public static bool MatchesTemplateSchedule(Schedule existing, Schedule template) =>
        existing.Operation == template.Operation && existing.IntervalMinutes == template.IntervalMinutes &&
        existing.LocalTime == template.LocalTime && existing.TimeZoneId == template.TimeZoneId &&
        existing.Message == template.Message && existing.IsPaused == template.IsPaused &&
        (existing.Weekdays ?? []).Order().SequenceEqual((template.Weekdays ?? []).Order());

    public void Delete(Guid profileId, Guid taskId)
    {
        lock (gate)
        {
            var all = Load();
            all.RemoveAll(task => task.Id == taskId && task.ProfileId == profileId);
            Storage.Save(Location, all);
        }
    }

    public void RequestRun(Guid profileId, Guid taskId, DateTimeOffset now) => Update(profileId, taskId, task =>
    {
        if (task.Result == "Running") throw new ManagerException("This schedule is already running.");
        return task with { RunRequestedAt = task.RunRequestedAt ?? now };
    });

    public void SetPaused(Guid profileId, Guid taskId, bool paused, DateTimeOffset now) => Update(profileId, taskId, task =>
    {
        if (task.IsPaused == paused) return task;
        var next = !paused && task.NextRun <= now ? NextOccurrence(task, now) : task.NextRun;
        return task with { IsPaused = paused, NextRun = next };
    });

    private void Update(Guid profileId, Guid taskId, Func<Schedule, Schedule> update)
    {
        lock (gate)
        {
            var all = Load();
            var index = all.FindIndex(task => task.Id == taskId && task.ProfileId == profileId);
            if (index < 0) throw new ManagerException("Schedule not found for this profile.");
            var original = all[index];
            var changed = update(original);
            if (changed == original) return;
            all[index] = changed;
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
                var dueBySchedule = !task.IsPaused && task.NextRun <= now;
                if ((!dueBySchedule && task.RunRequestedAt is null) || task.Result == "Running")
                    continue;
                all[index] = task with
                {
                    NextRun = dueBySchedule ? NextOccurrence(task, now) : task.NextRun,
                    RunRequestedAt = null,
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





