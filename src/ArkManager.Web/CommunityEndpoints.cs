using System.Globalization;
using System.Net.Mail;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArkManager.Core;
using ArkManager.Infrastructure;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Caching.Memory;

namespace ArkManager.Web;

internal sealed record CommunitySession(string Secret);
internal sealed record CommunityChallenge(string UserId, DateTimeOffset Sent, int Attempts, string Destination, string Nonce, string Template, string? ItemId = null);
internal sealed record CommunityInstalled(Guid Profile, string Id, string Version, DateTimeOffset Applied, int[] Settings, CommunityInstalled? Previous = null);

internal sealed class CommunityState(IDataProtectionProvider protection, Storage storage, IMemoryCache cache)
{
    private const string CookiePath = "/community-workshop";
    private const string SessionName = "ark-community-session";
    private const string ChallengeName = "ark-community-challenge";
    private readonly object gate = new();
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public CommunitySession? Session(HttpContext context) => Read<CommunitySession>(context, SessionName);
    public CommunityChallenge? Challenge(HttpContext context) => Read<CommunityChallenge>(context, ChallengeName);
    public void Session(HttpContext context, string secret, DateTimeOffset expiry) =>
        Cookie(context, SessionName, new CommunitySession(secret), expiry);
    public void Challenge(HttpContext context, CommunityChallenge challenge) =>
        Cookie(context, ChallengeName, challenge, challenge.Sent.AddMinutes(10));
    public void ClearSession(HttpContext context) => context.Response.Cookies.Delete(SessionName, Options(context, null));
    public void ClearChallenge(HttpContext context) => context.Response.Cookies.Delete(ChallengeName, Options(context, null));

    public bool Allow(string purpose, string account, int limit, TimeSpan window)
    {
        lock (gate)
        {
            var key = ("community-rate", purpose, account);
            if (!cache.TryGetValue(key, out (int Count, DateTimeOffset Expiry) state))
                state = (0, DateTimeOffset.UtcNow.Add(window));
            if (state.Count >= limit) return false;
            cache.Set(key, (state.Count + 1, state.Expiry), state.Expiry);
            return true;
        }
    }

    public string Protect<T>(string purpose, T value, TimeSpan duration) =>
        protection.CreateProtector("CommunityWorkshop." + purpose + ".v1").ToTimeLimitedDataProtector()
            .Protect(JsonSerializer.Serialize(value, Json), duration);

    public T? Unprotect<T>(string purpose, string? value) where T : class
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 24_000) return null;
        try
        {
            return JsonSerializer.Deserialize<T>(
                protection.CreateProtector("CommunityWorkshop." + purpose + ".v1").ToTimeLimitedDataProtector().Unprotect(value), Json);
        }
        catch (Exception exception) when (exception is System.Security.Cryptography.CryptographicException or JsonException)
        {
            return null;
        }
    }

    public CommunityInstalled[] Installed()
    {
        lock (gate)
            return Storage.Read<CommunityInstalled[]>(InstalledPath) ?? [];
    }

    public void Record(CommunityPreview preview, HashSet<int> selected)
    {
        lock (gate)
        {
            var installed = Installed().ToList();
            var previous = installed.Find(item => item.Profile == preview.Profile && item.Id == preview.Source);
            if (previous is not null) installed.Remove(previous);
            installed.Add(new CommunityInstalled(preview.Profile, preview.Source, preview.Version, DateTimeOffset.UtcNow,
                selected.Order().ToArray(), previous is null ? null : previous with { Previous = null }));
            Storage.Save(InstalledPath, installed.ToArray());
        }
    }

    public void UndoLastRecord(Guid profile)
    {
        lock (gate)
        {
            var installed = Installed().ToList();
            var last = installed.Where(item => item.Profile == profile).MaxBy(item => item.Applied);
            if (last is null) return;
            installed.Remove(last);
            if (last.Previous is { } previous) installed.Add(previous);
            Storage.Save(InstalledPath, installed.ToArray());
        }
    }

    private string InstalledPath => Storage.SafePath(Path.Combine(storage.Data, "workshop", "installed.json"));

    private T? Read<T>(HttpContext context, string name) where T : class =>
        context.Request.Cookies.TryGetValue(name, out var value) ? Unprotect<T>(name, value) : null;

    private void Cookie<T>(HttpContext context, string name, T value, DateTimeOffset expiry) =>
        context.Response.Cookies.Append(name, Protect(name, value, expiry - DateTimeOffset.UtcNow), Options(context, expiry));

    private static CookieOptions Options(HttpContext context, DateTimeOffset? expiry) => new()
    {
        Path = CookiePath, HttpOnly = true, Secure = context.Request.IsHttps, SameSite = SameSiteMode.Strict,
        IsEssential = true, Expires = expiry
    };
}

internal static partial class CommunityEndpoints
{
    public const string Root = "/community-workshop";
    public static readonly string[] Categories = ["PvE", "PvP", "Breeding", "Taming", "Difficulty", "Clustering", "Other"];

    public static void MapCommunityWorkshop(this WebApplication app)
    {
        var group = app.MapGroup(Root).AllowAnonymous();
        group.MapPost("/action", Action);
        group.MapPost("/private-template", EditPrivateTemplate);
        group.MapGet("/package", Package);
        group.MapGet("/image", Image);
    }

    private static async Task<IResult> EditPrivateTemplate(HttpContext context, IAntiforgery antiforgery,
        CommunityState state, ProfileTemplateLibrary templates)
    {
        if (context.User.Identity?.IsAuthenticated != true) return Results.Unauthorized();
        if (!context.Request.HasFormContentType) return Results.BadRequest();
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limits)
            limits.MaxRequestBodySize = 28_000_000;
        if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();

        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        var key = form["template"].ToString();
        if (!ProfileTemplateLibrary.IsPrivateKey(key)) return Results.BadRequest();
        var view = "?installed=1&template=" + Uri.EscapeDataString(key);
        try
        {
            if (form["action"] != "remove" || form["confirm"] != "1") return Results.BadRequest();
            templates.RemovePrivate(key, form["revision"].ToString());
            return Redirect("?installed=1", "template-removed");
        }
        catch (ManagerException exception)
        {
            return TemplateNotice(state, view, exception.Message);
        }
    }

    private static async Task<IResult> Action(HttpContext context, IAntiforgery antiforgery, CommunityCloud cloud,
        CommunityState state, ServerManager manager, ProfileTemplateLibrary templates)
    {
        if (!context.Request.HasFormContentType) return Results.BadRequest();
        var multipart = context.Request.ContentType!.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase);
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limits)
            limits.MaxRequestBodySize = multipart ? 1_100_000 : 32_768;
        if (!await antiforgery.IsRequestValidAsync(context)) return Results.BadRequest();
        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        var token = context.RequestAborted;
        var action = form["action"].ToString();
        if (multipart && action is not ("publish" or "profile")) return Results.BadRequest();
        var id = SafeId(form["id"]);
        var itemId = form["id"] == CommunityPreset.Builtin ? CommunityPreset.Builtin : id;
        var view = ItemView(itemId);
        if (CommunityPreset.IsOfficial(itemId) && (form["mode"] == "pvp" || context.Request.Query["mode"] == "pvp"))
            view += "&mode=pvp";
        var session = state.Session(context)?.Secret;
        try
        {
            if (action is "otp-send" or "otp-verify" or "otp-change" or "signout")
            {
                var challenge = state.Challenge(context);
                var destination = form["destination"] == "publish" || challenge?.Destination == "publish" ? "publish" : "";
                var template = challenge?.Template ?? form["template"].ToString();
                if (!ProfileTemplateLibrary.IsPrivateKey(template)) template = "";
                var item = challenge?.ItemId ?? itemId;
                var resume = destination == "publish" ? PublishView(template, item) : ItemView(item);
                var login = "?login=1" + (resume.Length == 0 ? "" : "&" + resume[1..]);
                if (action == "signout")
                {
                    state.ClearSession(context);
                    state.ClearChallenge(context);
                    if (session is not null)
                        try { await cloud.SignOut(session, token); }
                        catch (CommunityCloudException exception) when (exception.Status is 401 or 404) { }
                    return Redirect("", "signed-out");
                }
                if (action == "otp-change")
                {
                    state.ClearChallenge(context);
                    return Results.Redirect(Root + login);
                }
                var ip = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                if (action == "otp-send")
                {
                    var email = form["email"].ToString().Trim().ToLowerInvariant();
                    if (!MailAddress.TryCreate(email, out var address) || address.Address != email || email.Length > 254)
                        return Redirect(login, "email");
                    if ((challenge is not null && DateTimeOffset.UtcNow - challenge.Sent < TimeSpan.FromSeconds(60)) ||
                        !state.Allow("email-ip", ip, 12, TimeSpan.FromMinutes(15)) ||
                        !state.Allow("email-cooldown", CommunityPreset.Hash(email), 1, TimeSpan.FromMinutes(1)) ||
                        !state.Allow("email-address", CommunityPreset.Hash(email), 4, TimeSpan.FromHours(1)))
                        return Redirect(login, "cooldown");
                    var userId = await cloud.BeginCode(email, token);
                    state.Challenge(context, new(userId, DateTimeOffset.UtcNow, 0, destination, Guid.NewGuid().ToString("N"), template, item));
                    return Redirect(login, "code-sent");
                }
                var code = form["code"].ToString().Trim();
                if (challenge is null || !SixDigits().IsMatch(code)) return Redirect(login, "code");
                if (challenge.Attempts >= 5 || !state.Allow("otp-challenge", challenge.Nonce, 5, TimeSpan.FromMinutes(10)) ||
                    !state.Allow("otp-ip", ip, 35, TimeSpan.FromMinutes(15)))
                {
                    state.ClearChallenge(context);
                    return Redirect(login, "cooldown");
                }
                try
                {
                    var result = await cloud.ExchangeCode(challenge.UserId, code, token);
                    state.Session(context, result.Secret, result.Expiry);
                    state.ClearChallenge(context);
                    if (context.User.Identity?.IsAuthenticated != true || templates.List().Any(option => option.CommunityId == CommunityPreset.Builtin))
                    {
                        try { await cloud.Run<JsonElement>("subscribe-default", null, result.Secret, token); }
                        catch (CommunityCloudException) { }
                    }
                    return Redirect(resume, "signed-in");
                }
                catch (CommunityCloudException exception) when (exception.Status is 400 or 401 or 404)
                {
                    state.Challenge(context, challenge with { Attempts = challenge.Attempts + 1 });
                    return Redirect(login, "code");
                }
            }

            if (action == "save-full-template")
            {
                if (context.User.Identity?.IsAuthenticated != true) return Results.Unauthorized();
                view = "?installed=1";
                if (!Guid.TryParse(form["profile"], out var sourceProfile)) return Results.BadRequest();
                templates.SavePrivate(sourceProfile, form["name"].ToString());
                return Redirect(view, "template-ready");
            }

            if (action is "subscribe" or "unsubscribe")
            {
                var localAdmin = context.User.Identity?.IsAuthenticated == true;
                if (!localAdmin && session is null) return Results.Unauthorized();
                if (itemId is null) return Results.BadRequest();
                if (form["destination"] == "installed") view = "?installed=1";
                var subscribe = action == "subscribe";
                var official = CommunityPreset.IsOfficial(itemId);
                var publishedId = official ? CommunityPreset.OfficialListingId : itemId;
                if (session is not null && !subscribe)
                    await cloud.Run<JsonElement>(action, new { id = publishedId }, session, token);
                if (localAdmin && subscribe)
                {
                    CommunityDetail? item = null;
                    try { item = await cloud.Detail(publishedId, null, token); }
                    catch (CommunityCloudException) when (official) { }
                    if (item?.Item.Status == "published")
                        await cloud.InstallSubscription(item, templates, token);
                    else if (official) templates.SetSubscription(CommunityPreset.Builtin, true);
                    else return Redirect(view, "missing");
                }
                else if (localAdmin) templates.SetSubscription(official ? CommunityPreset.Builtin : itemId, false);
                if (session is not null && subscribe)
                {
                    try { await cloud.Run<JsonElement>(action, new { id = publishedId }, session, token); }
                    catch (CommunityCloudException) when (localAdmin) { return Redirect(view, "subscription-local"); }
                }
                return Redirect(view, localAdmin ? (subscribe ? "subscribed" : "unsubscribed") : (subscribe ? "workshop-subscribed" : "workshop-unsubscribed"));
            }

            if (action == "restore")
            {
                if (context.User.Identity?.IsAuthenticated != true) return Results.Unauthorized();
                if (!Guid.TryParse(form["profile"], out var profile) ||
                    !DateTimeOffset.TryParseExact(form["timestamp"], "O", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var timestamp)) return Results.BadRequest();
                if (manager.RestoreWorkshopBackup(profile, timestamp))
                {
                    try { state.UndoLastRecord(profile); }
                    catch (IOException) { return Redirect("?installed=1", "restore-tracking-failed"); }
                }
                return Redirect("?installed=1", "restored");
            }

            var requestedTemplate = action == "publish" ? form["template"].ToString() : "";
            var localAdministrator = context.User.Identity?.IsAuthenticated == true;
            if (action == "publish" && id is null && !localAdministrator) return Results.Unauthorized();
            if (session is null)
                return Redirect(action == "publish" ? PublishView(requestedTemplate, id) : LoginView(id), "signin");
            object data;
            switch (action)
            {
                case "publish":
                {
                    view = PublishView(requestedTemplate, id);
                    if (string.IsNullOrWhiteSpace(form["title"])) return Redirect(view, "invalid");
                    CommunityRelease? currentRelease = null;
                    if (id is not null)
                    {
                        var current = await cloud.Detail(id, session, token);
                        if (current is null) return Redirect(view, "missing");
                        var account = await cloud.Run<CommunityAccount>("account", null, session, token);
                        if (account is not { Suspended: false } || current.Item.OwnerId != account.Id)
                            return Redirect(view, "permission");
                        if (current.Pending || current.Item.Status != "published" || current.Item.Version != form["base-version"])
                            return Redirect(view, "conflict");
                        currentRelease = current.ReleaseForVersion(current.Item.Version);
                        if (currentRelease is null) return Redirect(view, "missing");
                    }
                    var (package, mods) = id is not null && string.IsNullOrEmpty(requestedTemplate)
                        ? ReadEditedSettings(form) : localAdministrator
                            ? templates.Publication(requestedTemplate, form["share-mods"] == "1")
                            : throw new CommunityCloudException(403);
                    var noOverrides = package == CommunityPreset.EmptyPackage;
                    var changelog = CommunityModList.Attach(form["changelog"].ToString(), mods, noOverrides);
                    if (noOverrides) package = CommunityPreset.EmptyPackageCarrier;
                    var screenshots = await Upload(form.Files.GetFiles("screenshots"), "screenshot", 3, session, cloud, token);
                    if (screenshots.Length == 0 && form["remove-screenshots"] != "1" && currentRelease?.Screenshots is { } existing)
                        screenshots = existing;
                    data = new { screenshots, package, baseVersion = currentRelease?.Version,
                        id = id ?? "", title = form["title"].ToString(), description = form["description"].ToString(),
                        category = form["category"].ToString(), tags = form["tags"].ToString(), changelog,
                        compatibility = form["compatibility"].ToString() };
                    break;
                }
                case "profile":
                    view = "?account=1";
                    var bio = form["bio"].ToString();
                    if (bio.Length > 2500) return Redirect(view, "invalid");
                    var avatar = await Upload(form.Files.GetFiles("avatar"), "avatar", 1, session, cloud, token);
                    data = new { name = form["name"].ToString(), bio, avatar = avatar.SingleOrDefault(),
                        removeAvatar = avatar.Length == 0 && form["removeAvatar"] == "1" };
                    break;
                case "rate":
                    if (id is null) return Results.BadRequest();
                    if (!int.TryParse(form["rating"], out var rating) || rating is < 1 or > 5) return Redirect(view, "invalid");
                    data = new { id, rating };
                    break;
                case "takedown": case "approve": case "suspend": case "dismiss":
                    if (id is null) return Results.BadRequest();
                    data = new { id };
                    view = "?moderate=1";
                    break;
                case "comment": case "report":
                    if (id is null) return Results.BadRequest();
                    data = new { id, text = form["text"].ToString() };
                    break;
                case "remove-comment":
                    if (id is null || SafeId(form["commentId"]) is not { } commentId || form["confirm"] != "1") return Results.BadRequest();
                    if (SafeId(form["commentsAfter"]) is { } after) view += "&commentsAfter=" + after;
                    data = new { id, commentId };
                    break;
                case "delete":
                    if (id is null || form["confirm"] != "1") return Results.BadRequest();
                    data = new { id };
                    break;
                case "unrate":
                    if (id is null) return Results.BadRequest();
                    data = new { id };
                    break;
                default: return Results.BadRequest();
            }
            var resultJson = await cloud.Run<JsonElement>(action, data, session, token);
            if (action == "publish" && resultJson.TryGetProperty("id", out var created) && SafeId(created.GetString()) is { } entry)
                view = ItemView(entry);
            return action switch
            {
                "publish" => Redirect(view, "submitted"),
                "delete" => Redirect("?account=1", "publication-removed"),
                "rate" => Redirect(view, "rating-saved", "community-rating"),
                "unrate" => Redirect(view, "rating-removed", "community-rating"),
                "comment" => Redirect(view, "comment-posted", "community-comments"),
                "remove-comment" => Redirect(view, "comment-removed", "community-comments"),
                _ => Redirect(view, "saved")
            };
        }
        catch (CommunityCloudException exception)
        {
            if (action.StartsWith("otp-", StringComparison.Ordinal))
            {
                var challenge = state.Challenge(context);
                view = form["destination"] == "publish" || challenge?.Destination == "publish"
                    ? PublishView(challenge?.Template ?? form["template"].ToString(), challenge?.ItemId ?? id) : LoginView(challenge?.ItemId ?? itemId);
            }
            else if (exception.Status == 401)
            {
                state.ClearSession(context);
                return Redirect(action == "publish" ? PublishView(form["template"].ToString(), id) : LoginView(itemId), "session-expired");
            }
            return Redirect(view, exception.Status switch
            {
                400 or 422 => "invalid", 403 => "permission", 404 => action == "remove-comment" ? "comment-missing" : "missing", 409 => "conflict",
                413 => "large", 429 => "cooldown", 507 => "quota", _ => "unavailable"
            });
        }
        catch (ManagerException exception)
        {
            return TemplateNotice(state, view, exception.Message);
        }
    }

    private static (string Package, string[] Mods) ReadEditedSettings(IFormCollection form)
    {
        var values = new Dictionary<int, decimal>();
        foreach (var setting in CommunityPreset.Settings)
        {
            var input = form[$"setting-{setting.Index}"].ToString().Trim();
            if (input.Length == 0) continue;
            if (!setting.TryParse(input, out var value))
                throw new ManagerException($"Enter a valid value for {setting.Name}.");
            values.Add(setting.Index, value);
        }
        return (CommunityPreset.Encode(values), WorkshopInstaller.Parse(form["mod-ids"].ToString()));
    }

    private static string PublishView(string? key, string? item) =>
        "?publish=1" + (ProfileTemplateLibrary.IsPrivateKey(key) ? "&template=" + Uri.EscapeDataString(key!) : "") +
        (item is null ? "" : "&id=" + Uri.EscapeDataString(item));

    private static string ItemView(string? id) => id is null ? "" : "?id=" + Uri.EscapeDataString(
        CommunityPreset.IsOfficial(id) ? CommunityPreset.Builtin : id);
    private static string LoginView(string? id) => "?login=1" + (id is null ? "" : "&id=" + Uri.EscapeDataString(id));

    private static IResult TemplateNotice(CommunityState state, string view, string message)
    {
        var reason = state.Protect("notice", new CommunityNotice(message), TimeSpan.FromMinutes(2));
        return Results.Redirect(Root + view + (view.Length == 0 ? "?" : "&") + "message=" + Uri.EscapeDataString(reason));
    }

    private static async Task<string[]> Upload(IReadOnlyList<IFormFile> files, string kind, int max, string session,
        CommunityCloud cloud, CancellationToken cancellation)
    {
        if (files.Count == 0) return [];
        if (files.Count > max) throw new CommunityCloudException(413);
        var jwt = await cloud.MediaToken(session, cancellation);
        var uploaded = new List<string>();
        foreach (var file in files)
            uploaded.Add(await cloud.UploadMedia(file, kind, jwt, cancellation));
        return uploaded.Distinct().ToArray();
    }

    private static async Task<IResult> Image(HttpContext context, CommunityCloud cloud, CommunityState state,
        string? id, string? item, string? version, bool? thumbnail)
    {
        if (SafeId(id) is null || (item is not null && (SafeId(item) is null || version is null || !ReleaseNumber().IsMatch(version))))
            return Results.BadRequest();
        try
        {
            var bytes = await cloud.ReadMedia(id!, item, version, thumbnail == true, null, context.RequestAborted);
            context.Response.Headers.CacheControl = "public, max-age=60";
            return Results.File(bytes, "image/webp");
        }
        catch (CommunityCloudException error) when (error.Status == 404 && state.Session(context) is { } session)
        {
            try
            {
                var bytes = await cloud.ReadMedia(id!, item, version, thumbnail == true, session.Secret, context.RequestAborted);
                context.Response.Headers.CacheControl = "private, no-store";
                return Results.File(bytes, "image/webp");
            }
            catch (CommunityCloudException) { return Results.NotFound(); }
        }
        catch (CommunityCloudException error) { return Results.StatusCode(error.Status); }
    }

    private static async Task<IResult> Package(HttpContext context, CommunityCloud cloud, string? id, string? version, string? mode)
    {
        try
        {
            if (CommunityPreset.IsOfficial(id))
            {
                var variant = mode ?? "pve";
                var package = CommunityPreset.Baseline(variant);
                if (version is not null && (version != CommunityPreset.BuiltinVersion || cloud.Enabled))
                {
                    if (!IsReleaseNumber(version)) return Results.BadRequest();
                    try
                    {
                        var release = await cloud.Download(CommunityPreset.OfficialListingId, version, context.RequestAborted);
                        package = CommunityPreset.OfficialVariant(release.Package, variant);
                    }
                    catch (CommunityCloudException) when (version == CommunityPreset.BuiltinVersion) { }
                }
                return Results.File(Encoding.UTF8.GetBytes(package), "application/json", "ark-official-server-settings-" + variant + ".json");
            }
            if (SafeId(id) is null || version is null || !ReleaseNumber().IsMatch(version))
                return Results.BadRequest();
            var item = await cloud.Download(id!, version, context.RequestAborted);
            return Results.File(Encoding.UTF8.GetBytes(item.Package), "application/json", "ark-community-" + id + "-v" + version + ".json");
        }
        catch (ManagerException) { return Results.BadRequest(); }
        catch (CommunityCloudException exception) { return Results.StatusCode(exception.Status); }
    }

    internal sealed record CommunityNotice(string Text);
    private static IResult Redirect(string view, string status, string? anchor = null) =>
        Results.Redirect(Root + view + (view.Length == 0 ? "?" : "&") + "status=" + status + (anchor is null ? "" : "#" + anchor));

    public static string? SafeId(string? value) => value is not null && ItemId().IsMatch(value) ? value : null;
    public static string? SafeMemberId(string? value) => value is not null && MemberId().IsMatch(value) ? value : null;

    [GeneratedRegex("^[0-9a-f]{32}$", RegexOptions.CultureInvariant)] private static partial Regex ItemId();
    [GeneratedRegex("^[a-zA-Z0-9][a-zA-Z0-9._-]{0,35}$", RegexOptions.CultureInvariant)] private static partial Regex MemberId();
    internal static bool IsReleaseNumber(string value) => ReleaseNumber().IsMatch(value);

    [GeneratedRegex("^[1-9][0-9]{0,4}$", RegexOptions.CultureInvariant)] private static partial Regex ReleaseNumber();
    [GeneratedRegex("^[0-9]{6}$", RegexOptions.CultureInvariant)] private static partial Regex SixDigits();
}
