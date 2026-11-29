using System.Globalization;
using ArkManager.Core;
using ArkManager.Infrastructure;

namespace ArkManager.Web;

internal sealed class PrivateTemplatePreview
{
    private sealed record FileSetting(string Kind, ConfigFile File, string Section, string Key, IReadOnlyList<IniAssignment> Values);
    private sealed record Change(CommunityDifference Difference, Action<ServerProfile>? Profile = null, FileSetting? File = null, Schedule? Schedule = null);
    private const string Session = "/Script/Engine.GameSession";
    private const string Capacity = "MaxPlayers";
    private readonly ServerProfile target;
    private readonly List<Change> changes = [];

    public IReadOnlyList<CommunityDifference> Differences => changes.Select(change => change.Difference).ToArray();

    public PrivateTemplatePreview(ServerManager manager, ScheduleStore schedules, ServerProfile target, ProfileTemplateContent template)
    {
        this.target = target;
        var source = template.Profile!;
        Field("Server map", target.Map, source.Map, (profile, value) => profile.Map = value);
        Field("Workshop map ID", target.MapWorkshopId, source.MapWorkshopId, (profile, value) => profile.MapWorkshopId = value);
        Field("Total conversion ID", target.TotalConversionId, source.TotalConversionId, (profile, value) => profile.TotalConversionId = value);
        Field("Procedural world name", target.ProceduralMapName, source.ProceduralMapName, (profile, value) => profile.ProceduralMapName = value);
        Field("Maximum players", target.MaxPlayers, source.MaxPlayers, (profile, value) => profile.MaxPlayers = value);
        Field("Cluster ID", target.ClusterId, source.ClusterId, (profile, value) => profile.ClusterId = value);
        Field("Additional server flags", target.LaunchOptions, source.LaunchOptions, (profile, value) => profile.LaunchOptions = value);
        Field("Map URL options", target.TravelOptions, source.TravelOptions, (profile, value) => profile.TravelOptions = value);
        Field("Imprint limit (%)", target.ImprintLimit, source.ImprintLimit, (profile, value) => profile.ImprintLimit = value);
        Field("Steam branch", target.SteamBranch, source.SteamBranch, (profile, value) => profile.SteamBranch = value);
        Field("Start with manager", target.AutoStart, source.AutoStart, (profile, value) => profile.AutoStart = value);
        Field("Restart after unexpected exit", target.Recover, source.Recover, (profile, value) => profile.Recover = value);
        Field("Process priority", target.Priority, source.Priority, (profile, value) => profile.Priority = value);
        Field("Backups to retain", target.RetainBackups, source.RetainBackups, (profile, value) => profile.RetainBackups = value);
        Field("Install TEKWrapper after the ARK server files are ready", target.TekWrapperInstallPending,
            template.InstallTekWrapper || target.TekWrapperInstallPending, (profile, value) => profile.TekWrapperInstallPending = value);

        var currentTek = target.TekInformation ?? new();
        var templateTek = source.TekInformation ?? new();
        Field("Include the information URL when launching", currentTek.Enabled, templateTek.Enabled,
            (profile, value) => profile.TekInformation = (profile.TekInformation ?? new()) with { Enabled = value });
        Field("Publish information from this manager", currentTek.Publish, templateTek.Publish,
            (profile, value) => profile.TekInformation = (profile.TekInformation ?? new()) with { Publish = value });
        Field("External metadata URL", currentTek.InformationUrl, templateTek.InformationUrl,
            (profile, value) => profile.TekInformation = (profile.TekInformation ?? new()) with { InformationUrl = value });
        Field("TEK information JSON", currentTek.Json, templateTek.Json,
            (profile, value) => profile.TekInformation = (profile.TekInformation ?? new()) with { Json = value });

        foreach (var (kind, text) in template.Files)
            CompareFile(kind, manager.ReadConfig(target.Id, kind), text);

        var existing = schedules.List(target.Id).ToList();
        foreach (var schedule in template.Schedules)
        {
            if (existing.Any(item => ScheduleStore.MatchesTemplateSchedule(item, schedule))) continue;
            existing.Add(schedule);
            var timing = schedule.LocalTime is { } time && schedule.Weekdays is { Length: > 0 } days
                ? string.Join(", ", days) + " · " + time.ToString("t", CultureInfo.CurrentCulture) + " " + schedule.TimeZoneId
                : schedule.IntervalMinutes.ToString(CultureInfo.CurrentCulture) + " min";
            if (!string.IsNullOrWhiteSpace(schedule.Message)) timing += Environment.NewLine + schedule.Message;
            changes.Add(new(new(changes.Count, schedule.Operation.ToString(), "—", timing, schedule.IsPaused ? "Paused schedule" : "Schedule"),
                Schedule: schedule));
        }
    }

    public bool Apply(ServerManager manager, ScheduleStore schedules, IReadOnlySet<int> selection)
    {
        var selected = changes.Where(change => selection.Contains(change.Difference.Index)).ToArray();
        var replacement = target with { };
        foreach (var change in selected)
            change.Profile?.Invoke(replacement);
        var profileChanged = replacement != target;
        var files = selected.Select(change => change.File).OfType<FileSetting>().GroupBy(setting => setting.Kind).Select(group =>
        {
            var original = group.First().File;
            var text = group.Aggregate(original.Text, (current, change) =>
                IniDocument.ReplaceSettingGroup(current, change.Section, change.Key, change.Values));
            if (group.Key == "GameUserSettings" && replacement.MaxPlayers != target.MaxPlayers)
                text = IniDocument.Set(text, Session, Capacity, replacement.MaxPlayers.ToString(CultureInfo.InvariantCulture));
            return new ConfigurationChange(target.Id, group.Key, original with { Text = text });
        }).ToArray();
        var jobs = selected.Select(change => change.Schedule).OfType<Schedule>().ToArray();
        schedules.CopyTemplateSchedules(target.Id, jobs, () =>
        {
            manager.CheckTemplateTarget(target.Id, target.Revision);
            if (files.Length > 0 || profileChanged)
                manager.SaveConfigurationBatch(files, workshopBackup: true,
                    templateProfile: profileChanged ? replacement : null, privateTemplate: true);
        });
        return profileChanged;
    }

    private void Field<T>(string name, T before, T after, Action<ServerProfile, T> apply)
    {
        if (!EqualityComparer<T>.Default.Equals(before, after))
            changes.Add(new(new(changes.Count, name, Display(before), Display(after), "Profile settings"), profile => apply(profile, after)));
    }

    private void CompareFile(string kind, ConfigFile current, string template)
    {
        var from = IniDocument.ReadSettingGroups(current.Text);
        var to = IniDocument.ReadSettingGroups(template);
        foreach (var section in from.Keys.Union(to.Keys, StringComparer.OrdinalIgnoreCase))
        {
            var original = from.GetValueOrDefault(section);
            var updated = to.GetValueOrDefault(section);
            foreach (var key in (original?.Keys.AsEnumerable() ?? []).Union(updated?.Keys.AsEnumerable() ?? [], StringComparer.OrdinalIgnoreCase))
            {
                if (ProfileTemplateLibrary.IsHostSetting(section, key) ||
                    kind == "GameUserSettings" && section.Equals(Session, StringComparison.OrdinalIgnoreCase) &&
                    key.Equals(Capacity, StringComparison.OrdinalIgnoreCase))
                    continue;
                var before = original?.GetValueOrDefault(key) ?? [];
                var after = updated?.GetValueOrDefault(key) ?? [];
                if (before.Count == after.Count && before.Zip(after).All(pair =>
                    string.Equals(pair.First.Key, pair.Second.Key, StringComparison.OrdinalIgnoreCase) && pair.First.Value == pair.Second.Value))
                    continue;
                var location = kind + ".ini" + (section.Length == 0 ? "" : $" · [{section}]");
                changes.Add(new(new(changes.Count, key, DisplayIni(key, before), DisplayIni(key, after), location),
                    File: new(kind, current, section, key, after)));
            }
        }
    }

    private static string Display<T>(T value) => Convert.ToString(value, CultureInfo.CurrentCulture) is { Length: > 0 } text ? text : "—";

    private static string? DisplayIni(string key, IReadOnlyList<IniAssignment> values)
    {
        if (values.Count == 0) return null;
        if (key.Contains("password", StringComparison.OrdinalIgnoreCase)) return "••••••";
        if (values.Count == 1 && string.Equals(values[0].Key, key, StringComparison.OrdinalIgnoreCase))
            return Display(values[0].Value);
        return string.Join(Environment.NewLine, values.Select(item => item.Key + "=" + item.Value));
    }
}
