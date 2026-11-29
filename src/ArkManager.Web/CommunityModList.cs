using ArkManager.Core;
using ArkManager.Infrastructure;

namespace ArkManager.Web;

internal static class CommunityModList
{
    private const string Prefix = "Steam Workshop mod IDs: ";
    private const string NoOverrides = "Workshop configuration: no overrides";

    public static string Attach(string changelog, string[] mods, bool noOverrides = false)
    {
        var notes = Read(changelog).Notes.Trim();
        var normalized = WorkshopInstaller.Parse(string.Join(",", mods));
        var lines = new List<string>();
        if (notes.Length != 0) lines.Add(notes);
        if (noOverrides) lines.Add(NoOverrides);
        if (normalized.Length != 0) lines.Add(Prefix + string.Join(",", normalized));
        var result = string.Join("\n\n", lines);
        if (result.Length > 700)
            throw new ManagerException("The mod list and changelog exceed the Workshop limit. Shorten the changelog or share fewer mods.");
        return result;
    }

    public static (string Notes, string[] Mods, bool NoOverrides) Read(string changelog)
    {
        var index = changelog.LastIndexOf("\n" + Prefix, StringComparison.Ordinal);
        var start = index >= 0 ? index + 1 : changelog.StartsWith(Prefix, StringComparison.Ordinal) ? 0 : -1;
        var mods = Array.Empty<string>();
        if (start >= 0)
        {
            var ids = changelog[(start + Prefix.Length)..];
            if (ids.Length > 0 && ids.All(character => char.IsAsciiDigit(character) || character == ','))
            {
                try
                {
                    mods = WorkshopInstaller.Parse(ids);
                    changelog = changelog[..start].TrimEnd();
                }
                catch (ManagerException) { }
            }
        }
        if (changelog == NoOverrides) return ("", mods, true);
        if (changelog.EndsWith("\n" + NoOverrides, StringComparison.Ordinal))
            return (changelog[..^NoOverrides.Length].TrimEnd(), mods, true);
        return (changelog, mods, false);
    }
}
