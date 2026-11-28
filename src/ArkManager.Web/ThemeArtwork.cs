using ArkManager.Core;
using ArkManager.Infrastructure;

namespace ArkManager.Web;

internal sealed record ThemeEdition(string Id, string Name);

internal static class ThemeArtwork
{
    internal static IReadOnlyList<ThemeEdition> Editions { get; } =
    [
        new("default", "Default"),
        new("tanya", "Tanya Degurechaff"),
        new("cc", "C.C."),
        new("zero-two", "Zero Two"),
        new("kurei-kei", "Kurei Kei")
    ];

    internal static string? Url(Storage storage, string edition, string asset) =>
        Find(storage, edition, asset) is null ? null : $"/theme-art/{edition}/{asset}";

    internal static string? CharacterUrl(Storage storage, string edition, bool preview = false) =>
        edition == "default" ? null : Url(storage, edition, "character") ??
            $"/themes/{edition}/{(preview ? "character-preview.webp" : "character.webp")}";

    internal static IResult Serve(Storage storage, string edition, string asset) =>
        Find(storage, edition, asset) is { } file
            ? Results.File(file.Path, file.ContentType, lastModified: File.GetLastWriteTimeUtc(file.Path))
            : Results.NotFound();

    private static (string Path, string ContentType)? Find(Storage storage, string edition, string asset)
    {
        if (edition == "default" || !Editions.Any(item => item.Id == edition) ||
            asset is not ("background" or "character" or "thumbnail"))
            return null;

        try
        {
            foreach (var (extension, contentType) in Formats)
            {
                var path = Storage.SafePath(Path.Combine(storage.Data, "themes", edition, asset + extension));
                var file = new FileInfo(path);
                if (file.Exists && file.Length is > 0 and <= 8 * 1024 * 1024)
                    return (path, contentType);
            }
        }
        catch (Exception exception) when (exception is ManagerException or IOException or UnauthorizedAccessException)
        {
            // A missing or unreadable optional asset leaves the built-in theme visible.
        }

        return null;
    }

    private static readonly (string Extension, string ContentType)[] Formats =
        [(".webp", "image/webp"), (".avif", "image/avif"), (".png", "image/png")];
}
