namespace ArkManager.Infrastructure;

public static class TekNativeFingerprints
{
    private static readonly IReadOnlyDictionary<(string Version, string Asset), string> Assets =
        new Dictionary<(string Version, string Asset), string>
        {
            [("1.1.1.0", "steam_api64.dll")] =
                "8b8237184cf08592f352ae33de6056dce1b932a15425cbe29ce709a98c8ebc97",
            [("1.1.1.0", "libsteam_api.so")] =
                "3ec11a9b9bf16205bcddd6bb5f4c647dcd57c22af51dbbb3716bc54207cc617a",
            [("1.0.0.0", "steam_api64.dll")] =
                "cf1b83ef4fb08b1974d168ab4fee89ff37c5d7dd432c9c1c293da53b03aed198",
            [("1.0.0.0", "libsteam_api.so")] =
                "01072b4fe72084d27fa8abe78cdae9a8643d20ffb986185c9d3fc95fd86d38cf"
        };

    public static string? Version(string sha256) =>
        Assets.FirstOrDefault(item => string.Equals(item.Value, sha256, StringComparison.OrdinalIgnoreCase))
            .Key.Version;

    public static string? AssetHash(string version, string asset) =>
        Assets.TryGetValue((version, asset), out var sha256) ? sha256 : null;
}
