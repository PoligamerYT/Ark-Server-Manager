using System.Globalization;
using System.Text.Json;
using ArkManager.Core;

namespace ArkManager.Infrastructure;

public sealed record LegacySchedule(Operation Operation, int IntervalMinutes, TimeOnly? LocalTime = null, DayOfWeek[]? Weekdays = null);

public static class LegacySchedules
{
    public static IReadOnlyList<LegacySchedule> Read(string json, int backupMinutes, int updateMinutes)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("ProfileName", out _))
            throw new ManagerException("Select an ASM JSON .profile file with automation settings.");
        var schedules = new List<LegacySchedule>(4);
        if (Enabled("EnableAutoBackup"))
            schedules.Add(new(Operation.BackupLive, Interval(backupMinutes)));
        if (Enabled("EnableAutoUpdate"))
            schedules.Add(new(Operation.UpdateAndRestart, Interval(updateMinutes)));

        for (var index = 1; index <= 2; index++)
        {
            if (!Enabled("EnableAutoShutdown" + index))
                continue;
            var time = Property("AutoShutdownTime" + index);
            var text = time.ValueKind == JsonValueKind.Undefined ? "00:00" :
                time.ValueKind == JsonValueKind.String ? time.GetString() : null;
            if (!TimeOnly.TryParseExact(text, ["H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var clock))
                throw new ManagerException($"Legacy shutdown {index} has an invalid time.");
            var days = ReadDays(Property("ShutdownDaysOfTheWeek" + index));
            var restart = Property("RestartAfterShutdown" + index).ValueKind != JsonValueKind.False;
            var update = Enabled("UpdateAfterShutdown" + index);
            var operation = (update, restart) switch
            {
                (true, true) => Operation.ShutdownUpdateRestart,
                (true, false) => Operation.StopAndUpdate,
                (false, true) => Operation.Restart,
                _ => Operation.Stop
            };
            schedules.Add(new(operation, 0, clock, days));
        }
        return schedules;

        JsonElement Property(string name) => root.TryGetProperty(name, out var value) ? value : default;
        bool Enabled(string name) => Property(name).ValueKind == JsonValueKind.True;
    }

    private static int Interval(int minutes) => minutes is >= 1 and <= 525600 ? minutes :
        throw new ManagerException("Repeat intervals must be between 1 minute and 365 days.");

    private static DayOfWeek[] ReadDays(JsonElement value)
    {
        int mask;
        if (value.ValueKind == JsonValueKind.Undefined)
            mask = 127;
        else if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
            mask = number;
        else if (value.ValueKind == JsonValueKind.String && value.GetString() is { } labels)
        {
            if (labels.Equals("AllDays", StringComparison.OrdinalIgnoreCase))
                mask = 127;
            else if (!int.TryParse(labels, NumberStyles.None, CultureInfo.InvariantCulture, out mask))
            {
                mask = 0;
                foreach (var label in labels.Split(',', StringSplitOptions.TrimEntries))
                {
                    if (!Enum.TryParse<DayOfWeek>(label, true, out var day) || !Enum.IsDefined(day))
                        throw new ManagerException("A legacy shutdown lists an invalid weekday.");
                    mask |= 1 << (int)day;
                }
            }
        }
        else
            mask = 0;
        if (mask is < 1 or > 127)
            throw new ManagerException("A legacy shutdown must select at least one valid weekday.");
        return Enum.GetValues<DayOfWeek>().Where(day => (mask & (1 << (int)day)) != 0).ToArray();
    }
}
