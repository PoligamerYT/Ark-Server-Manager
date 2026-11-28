namespace ArkManager.Infrastructure;

internal static class TekNativeFingerprints
{
    private static readonly IReadOnlyDictionary<string, string> Releases =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["8b8237184cf08592f352ae33de6056dce1b932a15425cbe29ce709a98c8ebc97"] = "1.1.1.0",
            ["3ec11a9b9bf16205bcddd6bb5f4c647dcd57c22af51dbbb3716bc54207cc617a"] = "1.1.1.0",
            ["cf1b83ef4fb08b1974d168ab4fee89ff37c5d7dd432c9c1c293da53b03aed198"] = "1.0.0.0",
            ["01072b4fe72084d27fa8abe78cdae9a8643d20ffb986185c9d3fc95fd86d38cf"] = "1.0.0.0"
        };

    public static string? Version(string sha256) => Releases.GetValueOrDefault(sha256);
}
