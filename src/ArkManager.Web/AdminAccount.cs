using System.Security.Cryptography;
using System.Text;
using ArkManager.Infrastructure;
using Microsoft.AspNetCore.Identity;

namespace ArkManager.Web;

public sealed class AdminAccount
{
    private readonly PasswordHasher<string> hasher = new();
    private readonly object gate = new();
    private readonly string path;
    private string hash;
    private string version;
    public const string Name = "admin";

    public AdminAccount(Storage storage, IConfiguration configuration)
    {
        path = Storage.SafePath(Path.Combine(storage.Data, "admin.hash"));
        if (File.Exists(path))
            hash = File.ReadAllText(path).Trim();
        else
        {
            var password = configuration["ARK_MANAGER_ADMIN_PASSWORD"];
            if (!ValidLength(password))
                throw new InvalidOperationException("Set ARK_MANAGER_ADMIN_PASSWORD to a password of 12–256 characters before first startup.");
            hash = hasher.HashPassword(Name, password!);
            Storage.Write(path, hash);
        }
        version = Fingerprint(hash);
    }

    public string? Login(string password)
    {
        lock (gate)
            return Verify(password) ? version : null;
    }

    public bool IsCurrent(string? candidate)
    {
        lock (gate)
            return string.Equals(candidate, version, StringComparison.Ordinal);
    }

    public bool Change(string current, string next)
    {
        if (!ValidLength(next))
            return false;
        lock (gate)
        {
            if (!Verify(current))
                return false;
            var replacement = hasher.HashPassword(Name, next);
            Storage.Write(path, replacement);
            hash = replacement;
            version = Fingerprint(hash);
            return true;
        }
    }

    private bool Verify(string password)
    {
        if (password.Length is < 1 or > 256)
            return false;
        try { return hasher.VerifyHashedPassword(Name, hash, password) != PasswordVerificationResult.Failed; }
        catch (FormatException) { return false; }
    }

    private static bool ValidLength(string? password) => password is { Length: >= 12 and <= 256 };

    private static string Fingerprint(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}

