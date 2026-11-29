using System.Net;
using Microsoft.AspNetCore.Localization;
using System.Globalization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using System.Security.Claims;
using System.Threading.RateLimiting;
using ArkManager.Core;
using ArkManager.Infrastructure;
using ArkManager.Web;
using ArkManager.Web.Components;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

if (args is ["stage-manager-update", ..])
{
    Environment.ExitCode = await ManagerUpdateStaging.RunAsync(args);
    return;
}

if (args is ["migrate-asm-settings", ..])
{
    Environment.ExitCode = LegacyManagerSettings.Run(args);
    return;
}

var builder = Microsoft.Extensions.Hosting.WindowsServices.WindowsServiceHelpers.IsWindowsService()
    ? WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory })
    : WebApplication.CreateBuilder(args);
if (File.Exists(Path.Combine(AppContext.BaseDirectory, "ArkManager.Web.staticwebassets.runtime.json")))
    builder.WebHost.UseStaticWebAssets();
builder.Services.AddWindowsService(service => service.ServiceName = "ArkManagerWeb");
var options = builder.Configuration.GetSection("Manager").Get<ManagerOptions>() ?? new();
var contentRoot = builder.Environment.ContentRootPath;
options.DataPath = Path.GetFullPath(options.DataPath, contentRoot);
options.ServerRoots = options.ServerRoots.Select(root => Path.GetFullPath(root, contentRoot)).ToArray();
if (!string.IsNullOrWhiteSpace(options.BackupPath))
    options.BackupPath = Path.GetFullPath(options.BackupPath, contentRoot);
if (!string.IsNullOrWhiteSpace(options.ClusterPath))
    options.ClusterPath = Path.GetFullPath(options.ClusterPath, contentRoot);
if (!string.IsNullOrWhiteSpace(options.GameDataPath))
    options.GameDataPath = Path.GetFullPath(options.GameDataPath, contentRoot);
if (!string.IsNullOrWhiteSpace(options.LegacyLocalizationPath))
    options.LegacyLocalizationPath = Path.GetFullPath(options.LegacyLocalizationPath, contentRoot);
else
{
    var gameData = options.GameDataPath is null ? null : Path.TrimEndingDirectorySeparator(options.GameDataPath);
    var adjacent = gameData is not null && Path.GetFileName(gameData).Equals("GameData", StringComparison.OrdinalIgnoreCase)
        ? Path.Combine(Path.GetDirectoryName(gameData)!, "Globalization") : null;
    options.LegacyLocalizationPath = adjacent is not null && Directory.Exists(adjacent) ? adjacent : null;
}
if (builder.Configuration["urls"] is { } configuredUrls)
{
    if (Environment.GetEnvironmentVariable("ARK_MANAGER_SUPERVISED_ROOT") is not null)
    {
        var first = configuredUrls.Split(';', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        var port = Uri.TryCreate(first, UriKind.Absolute, out var address) ? address.Port : 5080;
        builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
    }
}
else
    builder.WebHost.UseUrls("http://0.0.0.0:5080");

builder.Services.AddSingleton(options);
builder.Services.AddSingleton<PortalText>();
builder.Services.AddHttpClient<SteamDirectory>().ConfigurePrimaryHttpMessageHandler(() =>
    new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddHttpClient<ManagerUpdates>().ConfigurePrimaryHttpMessageHandler(() =>
    new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<CommunityState>();
builder.Services.AddSingleton<ProfileTemplateLibrary>();
builder.Services.AddHttpClient<CommunityCloud>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(10);
    client.MaxResponseContentBufferSize = 360_000;
}).ConfigurePrimaryHttpMessageHandler(() =>
    new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddHttpClient<GitHubManagerReleases>().ConfigurePrimaryHttpMessageHandler(() =>
    new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddHttpClient<TekUpstreamReleases>().ConfigurePrimaryHttpMessageHandler(() =>
    new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddHttpClient<TekWrapperInstaller>().ConfigurePrimaryHttpMessageHandler(() =>
    new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
builder.Services.AddSingleton<PanelUpdater>();
builder.Services.AddSingleton<Storage>();
builder.Services.AddSingleton<IArkPlatform, ArkPlatform>();
builder.Services.AddSingleton<SteamTools>();
builder.Services.AddSingleton<SteamInstaller>();
builder.Services.AddSingleton<WorkshopInstaller>();
builder.Services.AddSingleton<WorkshopMetadata>();
builder.Services.AddSingleton<WorkshopCatalog>();
builder.Services.AddSingleton<GameDataLibrary>();
builder.Services.AddSingleton<BackupStore>();
builder.Services.AddSingleton<RconClient>();
builder.Services.AddSingleton<SteamQuery>();
builder.Services.AddSingleton<ServerManager>();
builder.Services.AddSingleton<ScheduleStore>();
builder.Services.AddSingleton<MetricsHistory>();
builder.Services.AddSingleton<SettingsCatalog>();
builder.Services.AddSingleton<SettingsPresets>();
builder.Services.AddSingleton<AdminAccount>();
builder.Services.AddSingleton<DataLease>();
builder.Services.AddSingleton<SessionRegistry>();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<AuthenticationStateProvider, CircuitAuthentication>();
builder.Services.AddHostedService<OperationNotifications>();
builder.Services.AddHostedService<TemplateTekInstallWorker>();
builder.Services.AddSingleton<PluginHub>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<PluginHub>());
builder.Services.AddHostedService<DiscordCommands>();
builder.Services.AddHostedService<ManagerWorker>();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(cookie =>
{
    cookie.LoginPath = "/login";
    cookie.Cookie.Name = "ark-manager";
    cookie.Cookie.HttpOnly = true;
    cookie.Cookie.SameSite = SameSiteMode.Strict;
    cookie.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    cookie.ExpireTimeSpan = TimeSpan.FromHours(8);
    cookie.SlidingExpiration = false;
    cookie.Events.OnValidatePrincipal = context =>
    {
        var id = context.Principal?.FindFirst("ark-session")?.Value;
        var expires = context.Principal?.FindFirst("ark-expiry")?.Value;
        if (id is null || !long.TryParse(expires, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks) ||
            (!context.HttpContext.RequestServices.GetRequiredService<SessionRegistry>().Valid(id, ticks) ||
             !context.HttpContext.RequestServices.GetRequiredService<AdminAccount>().IsCurrent(context.Principal?.FindFirst("ark-account")?.Value)))
            context.RejectPrincipal();
        return Task.CompletedTask;
    };
    cookie.Events.OnRedirectToLogin = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api"))
            context.Response.StatusCode = 401;
        else
            context.Response.Redirect("/login");
        return Task.CompletedTask;
    };
});
builder.Services.AddAuthorization();
builder.Services.ConfigureHttpJsonOptions(json => json.SerializerOptions.Converters.Add(
    new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddDataProtection().SetApplicationName("ArkManagerWeb:" + options.DataPath)
    .PersistKeysToFileSystem(new DirectoryInfo(Storage.SafePath(Path.Combine(options.DataPath, "panel-keys"))));
builder.Services.AddRateLimiter(rate =>
{
    rate.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    rate.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 6, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();
_ = app.Services.GetRequiredService<DataLease>();
_ = app.Services.GetRequiredService<AdminAccount>();
app.UseExceptionHandler(handler => handler.Run(context =>
    Results.Problem("The requested operation could not be completed.").ExecuteAsync(context)));
app.Use(async (context, next) =>
{
    if (!PanelNetworkAccess.Allowed(options.AllowRemote, options.AllowLocalNetwork,
            context.Request.IsHttps, context.Connection.RemoteIpAddress, context.Request.Host.Host))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers.XFrameOptions = "DENY";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    await next();
});
app.UseRequestLocalization(PortalText.RequestOptions(options.DefaultCulture));
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseAntiforgery();
app.MapCommunityWorkshop();

app.MapPost("/session/login", async (HttpContext context, IAntiforgery antiforgery, AdminAccount account) =>
{
    if (!await antiforgery.IsRequestValidAsync(context) || !context.Request.HasFormContentType)
        return Results.BadRequest();
    var form = await context.Request.ReadFormAsync();
    var accountVersion = account.Login(form["password"].ToString());
    if (accountVersion is null)
        return Results.Redirect("/login?failed=1");
    var expires = DateTimeOffset.UtcNow.AddHours(8);
    var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, AdminAccount.Name),
        new Claim(ClaimTypes.Role, "Administrator"), new Claim("ark-session", Guid.NewGuid().ToString("N")),
        new Claim("ark-account", accountVersion),
        new Claim("ark-expiry", expires.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture))],
        CookieAuthenticationDefaults.AuthenticationScheme);
    await context.SignInAsync(new ClaimsPrincipal(identity), new AuthenticationProperties { ExpiresUtc = expires });
    return Results.Redirect("/");
}).AllowAnonymous().RequireRateLimiting("login").WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(8192));

app.MapPost("/session/language", async (HttpContext context, IAntiforgery antiforgery) =>
{
    if (!context.Request.HasFormContentType || !await antiforgery.IsRequestValidAsync(context))
        return Results.BadRequest();
    var form = await context.Request.ReadFormAsync();
    var culture = form["culture"].ToString();
    if (!PortalText.Cultures.Contains(culture, StringComparer.Ordinal))
        return Results.BadRequest();
    context.Response.Cookies.Append(CookieRequestCultureProvider.DefaultCookieName,
        CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture)),
        new CookieOptions { Secure = context.Request.IsHttps, HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/" });
    return Results.LocalRedirect(form["page"] == "login" ? "/login" : "/");
}).AllowAnonymous().WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(4096));

app.MapPost("/session/password", async (HttpContext context, IAntiforgery antiforgery, AdminAccount account) =>
{
    if (!await antiforgery.IsRequestValidAsync(context) || !context.Request.HasFormContentType)
        return Results.BadRequest();
    var form = await context.Request.ReadFormAsync();
    var next = form["next"].ToString();
    if (next != form["confirm"].ToString() || !account.Change(form["current"].ToString(), next))
        return Results.Redirect("/account?failed=1");
    await context.SignOutAsync();
    return Results.Redirect("/login?changed=1");
}).RequireAuthorization().RequireRateLimiting("login").WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(8192));

app.MapPost("/logout", async (HttpContext context, IAntiforgery antiforgery, SessionRegistry sessions) =>
{
    if (!await antiforgery.IsRequestValidAsync(context))
        return Results.BadRequest();
    var id = context.User.FindFirst("ark-session")?.Value;
    if (id is not null && long.TryParse(context.User.FindFirst("ark-expiry")?.Value, out var expires))
        sessions.Revoke(id, expires);
    await context.SignOutAsync();
    return Results.Redirect("/login");
}).RequireAuthorization();

var api = app.MapGroup("/api").RequireAuthorization().AddEndpointFilter(async (context, next) =>
{
    if (!HttpMethods.IsGet(context.HttpContext.Request.Method) &&
        !await context.HttpContext.RequestServices.GetRequiredService<IAntiforgery>().IsRequestValidAsync(context.HttpContext))
        return Results.BadRequest(new { error = "A valid request verification token is required." });
    try { return await next(context); }
    catch (Exception ex)
    {
        return Results.BadRequest(new { error = ServerManager.Error(ex) });
    }
});
app.MapGet("/health", () => Results.Ok(new { version = ManagerUpdates.Current.ToString() })).AllowAnonymous();
app.MapGet("/health/ready", (HttpContext context, ServerManager manager) =>
    context.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip) &&
    Environment.GetEnvironmentVariable("ARK_MANAGER_READY_TOKEN") is { Length: > 0 } nonce &&
    string.Equals(context.Request.Headers["X-Ark-Manager-Ready"], nonce, StringComparison.Ordinal)
        ? Results.Ok(new { version = ManagerUpdates.Current.ToString(), profiles = manager.Profiles().Count })
        : Results.NotFound()).AllowAnonymous();
app.MapGet("/tek-information/{id:guid}.json", (Guid id, ServerManager manager) =>
    manager.PublishedTekInformation(id) is { } information ? Results.Json(information) : Results.NotFound()).AllowAnonymous();

api.MapGet("/token", (HttpContext context, IAntiforgery antiforgery) => new
{
    token = antiforgery.GetAndStoreTokens(context).RequestToken,
    header = "RequestVerificationToken"
});
api.MapPost("/profiles/import-installation", (InstallationRequest import, ServerManager manager) =>
    manager.ImportInstallation(import.Directory, import.Name, import.Map));
api.MapPost("/profiles/import", (ImportRequest import, ServerManager manager) =>
{
    if (import.Json is null || import.Json.Length > 2_000_000)
        return Results.BadRequest(new { error = "The uploaded profile must be smaller than 2 million characters." });
    return Results.Ok(manager.Import(Guid.NewGuid(), import.Json, import.Directory ?? ""));
});
api.MapGet("/steamcmd", (SteamTools tools) => new { path = tools.Detected() });
api.MapPost("/steamcmd/setup", async (SteamTools tools, IHostApplicationLifetime lifetime) =>
{
    await tools.SetupAsync(lifetime.ApplicationStopping);
    return Results.Ok(new { path = tools.Detected() });
});
api.MapGet("/profiles", (ServerManager manager) => manager.Profiles());
api.MapGet("/manager-update", (PanelUpdater updater) => new { status = updater.Status(), history = updater.History() });
api.MapPost("/manager-update", (PanelUpdateRequest request, PanelUpdater updater) =>
{
    updater.Queue(request.Version, request.Rollback);
    return Results.Accepted();
});
api.MapGet("/tekwrapper/upstream-release", async (bool force, TekUpstreamReleases releases, CancellationToken token) =>
    await releases.LatestAsync(token, force));
api.MapPost("/profiles", (ServerProfile profile, ServerManager manager) => manager.Save(profile));
api.MapPost("/profiles/{id:guid}/duplicate", (Guid id, DuplicateProfileRequest request, ServerManager manager) => manager.Duplicate(id, request.Name));
api.MapGet("/profiles/{id:guid}/export", (Guid id, ServerManager manager) =>
    Results.File(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(manager.Profile(id),
        new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web) { WriteIndented = true }),
        "application/json", $"ark-server-{id:N}.json"));
api.MapGet("/profiles/{id:guid}/support", (Guid id, ServerManager manager, ScheduleStore schedules, SettingsCatalog catalog) =>
    Results.File(SupportArchive.Create(id, manager, schedules, catalog), "application/zip", "ark-support.zip"));
api.MapDelete("/profiles/{id:guid}", (Guid id, ServerManager manager) => { manager.Delete(id); return Results.NoContent(); });
api.MapGet("/profiles/{id:guid}/launch", (Guid id, ServerManager manager) => manager.Preview(id));
api.MapGet("/profiles/{id:guid}/status", (Guid id, ServerManager manager) => manager.Status(id));
api.MapGet("/profiles/{id:guid}/tek-information", (Guid id, ServerManager manager, TekWrapperInstaller installer) =>
    new
    {
        metadata = manager.Profile(id).TekInformation,
        layout = manager.TekNativeLayout(id),
        native = manager.InspectTekNative(id),
        management = installer.Status(id)
    });
api.MapPut("/profiles/{id:guid}/tek-information", (Guid id, TekMetadataOptions metadata, ServerManager manager) =>
    manager.Save(manager.Profile(id) with { TekInformation = metadata }).TekInformation);
api.MapPost("/profiles/{id:guid}/tekwrapper/install",
    async (Guid id, TekWrapperInstallRequest request, TekWrapperInstaller installer, CancellationToken token) =>
        await installer.InstallAsync(id, request.Version ?? "", token));
api.MapPost("/profiles/{id:guid}/tekwrapper/rollback",
    (Guid id, TekWrapperInstaller installer) => installer.Rollback(id));
api.MapPost("/profiles/{id:guid}/tekwrapper/uninstall",
    (Guid id, TekWrapperInstaller installer) => installer.Uninstall(id));
api.MapPost("/profiles/{id:guid}/tekwrapper/recover",
    (Guid id, TekWrapperInstaller installer) => installer.Recover(id));
api.MapGet("/profiles/{id:guid}/query", async (Guid id, ServerManager manager, SteamQuery query, CancellationToken token) =>
{
    if (manager.Status(id).Pid is null)
        return null;
    var profile = manager.Profile(id);
    return await query.ReadAsync(ServerManager.LocalAddress(profile), profile.QueryPort, token);
});
api.MapGet("/profiles/{id:guid}/activity", (Guid id, ServerManager manager) => manager.Activities(id));
api.MapGet("/profiles/{id:guid}/workshop", (Guid id, ServerManager manager, WorkshopMetadata steam,
    CancellationToken token) => steam.ReadAsync(manager.Inspect(id).Mods.Select(mod => mod.Id), token));
api.MapGet("/profiles/{id:guid}/installation", (Guid id, ServerManager manager) => manager.Inspect(id));
api.MapGet("/profiles/{id:guid}/ini/{kind}", (Guid id, string kind, ServerManager manager) => manager.ReadConfig(id, kind));
api.MapPut("/profiles/{id:guid}/ini/{kind}", (Guid id, string kind, ConfigFile file, ServerManager manager) => manager.SaveConfig(id, kind, file));
api.MapGet("/profiles/{id:guid}/schedules", (Guid id, ScheduleStore schedules) => schedules.List(id));
api.MapPost("/profiles/{id:guid}/schedules", (Guid id, ScheduleRequest body, ScheduleStore schedules) =>
    schedules.Create(id, body.Operation, body.IntervalMinutes, body.FirstRun, body.Message, body.Weekdays, body.LocalTime, body.TimeZoneId));
api.MapPost("/profiles/{id:guid}/schedules/{job:guid}/run", (Guid id, Guid job, ScheduleStore schedules) =>
{
    schedules.RequestRun(id, job, DateTimeOffset.UtcNow);
    return Results.Accepted();
});
api.MapPut("/profiles/{id:guid}/schedules/{job:guid}/paused", (Guid id, Guid job, bool paused, ScheduleStore schedules) =>
{
    schedules.SetPaused(id, job, paused, DateTimeOffset.UtcNow);
    return Results.NoContent();
});
api.MapDelete("/profiles/{id:guid}/schedules/{job:guid}", (Guid id, Guid job, ScheduleStore schedules) =>
{
    schedules.Delete(id, job);
    return Results.NoContent();
});
api.MapGet("/profiles/{id:guid}/backups", (Guid id, ServerManager manager) => manager.Backups(id));
api.MapGet("/profiles/{id:guid}/world-snapshots", (Guid id, ServerManager manager) => manager.WorldSnapshots(id));
api.MapGet("/profiles/{id:guid}/saved-accounts", (Guid id, ServerManager manager, CancellationToken cancellationToken) =>
    manager.ReadSavedAccountsAsync(id, cancellationToken));
api.MapGet("/profiles/{id:guid}/saved-accounts/{kind}/{key}", (Guid id, string kind, string key, ServerManager manager) =>
{
    var file = manager.SavedAccountFile(id, kind, key);
    return Results.File(file, "application/octet-stream", Path.GetFileName(file), enableRangeProcessing: true);
});
api.MapGet("/profiles/{id:guid}/metrics", (Guid id, ServerManager manager, MetricsHistory metrics) =>
{
    manager.Profile(id);
    return metrics.Read(id);
});
api.MapGet("/profiles/{id:guid}/backups/{name}", (Guid id, string name, ServerManager manager) =>
    Results.File(manager.BackupArchive(id, name), "application/zip", name, enableRangeProcessing: true));
api.MapDelete("/profiles/{id:guid}/backups/{name}", (Guid id, string name, ServerManager manager) =>
{
    manager.DeleteBackup(id, name);
    return Results.NoContent();
});
api.MapDelete("/profiles/{id:guid}/world-snapshots/{name}", (Guid id, string name, ServerManager manager) =>
{
    manager.DeleteBackup(id, name, snapshot: true);
    return Results.NoContent();
});
api.MapGet("/profiles/{id:guid}/log", (Guid id, ServerManager manager, CancellationToken token) => manager.ReadLogAsync(id, token));
api.MapPost("/profiles/{id:guid}/operations/{operation}", (Guid id, Operation operation, string? argument,
    ServerManager manager, IHostApplicationLifetime lifetime) =>
{
    if (!Enum.IsDefined(operation))
        return Results.BadRequest(new { error = "Unknown server operation." });
    _ = Observe(manager.RunAsync(id, operation, argument, lifetime.ApplicationStopping));
    return Results.Accepted();
});
api.MapPost("/profiles/{id:guid}/cancel-operation", (Guid id, ServerManager manager) =>
    manager.CancelOperation(id) ? Results.Accepted() : Results.BadRequest(new { error = "There is no cancelable operation." }));
api.MapPost("/profiles/{id:guid}/console", (Guid id, ConsoleRequest body, ServerManager manager, CancellationToken token) =>
    manager.ConsoleAsync(id, body.Command, token));

app.MapGet("/theme-art/{edition}/{asset}", ThemeArtwork.Serve).AllowAnonymous();
app.MapStaticAssets().AllowAnonymous();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode().RequireAuthorization();
app.Run();

static async Task Observe(Task task)
{
    try { await task; }
    catch (Exception) { /* The operation records the failure in the activity feed. */ }
}

public sealed record ConsoleRequest(string Command);
public sealed record ImportRequest(string Json, string? Directory);
public sealed record InstallationRequest(string Directory, string? Name, string? Map);
public sealed record PanelUpdateRequest(string Version, bool Rollback = false);
public sealed record TekWrapperInstallRequest(string? Version);
public sealed record DuplicateProfileRequest(string Name);
public sealed record ScheduleRequest(Operation Operation, int IntervalMinutes, DateTimeOffset FirstRun, string? Message,
    DayOfWeek[]? Weekdays = null, TimeOnly? LocalTime = null, string? TimeZoneId = null);
public partial class Program;




















