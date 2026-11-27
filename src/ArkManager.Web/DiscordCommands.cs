using ArkManager.Core;
using ArkManager.Infrastructure;
using Discord;
using Discord.WebSocket;

namespace ArkManager.Web;

public sealed class DiscordCommands(ManagerOptions options, ServerManager manager, ILogger<DiscordCommands> logger) : BackgroundService
{
    private static readonly IReadOnlyDictionary<string, Operation> Operations = new Dictionary<string, Operation>(StringComparer.OrdinalIgnoreCase)
    {
        ["start"] = Operation.Start,
        ["stop"] = Operation.Stop,
        ["restart"] = Operation.Restart,
        ["backup"] = Operation.Backup,
        ["update"] = Operation.Update
    };

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var configuration = options.DiscordBot;
        if (string.IsNullOrWhiteSpace(configuration.Token))
            return;
        if (configuration.GuildId == 0 || !configuration.OperatorIds.Any(id => id != 0))
        {
            logger.LogWarning("Discord commands require a guild and at least one authorized user.");
            return;
        }
        var allowed = configuration.AllowedOperations.Where(Operations.ContainsKey).ToHashSet(StringComparer.OrdinalIgnoreCase);
        using var client = new DiscordSocketClient(new DiscordSocketConfig { GatewayIntents = GatewayIntents.Guilds });
        client.Ready += async () =>
        {
            try
            {
                var guild = client.GetGuild(configuration.GuildId);
                if (guild is null)
                {
                    logger.LogWarning("The configured Discord guild is unavailable to the bot.");
                    return;
                }
                var action = new SlashCommandOptionBuilder().WithName("action").WithDescription("Server action")
                    .WithType(ApplicationCommandOptionType.String).WithRequired(true)
                    .AddChoice("List", "list").AddChoice("Status", "status");
                foreach (var operation in allowed.Order(StringComparer.OrdinalIgnoreCase))
                    action.AddChoice(operation, operation.ToLowerInvariant());
                var command = new SlashCommandBuilder().WithName("ark").WithDescription("Manage ARK server profiles")
                    .AddOption(action).AddOption("profile", ApplicationCommandOptionType.String, "Profile name or ID");
                await guild.CreateApplicationCommandAsync(command.Build());
            }
            catch (Exception exception)
            {
                logger.LogWarning("Discord command registration failed ({ErrorType}).", exception.GetType().Name);
            }
        };
        client.SlashCommandExecuted += command =>
        {
            if (command.Data.Name == "ark")
                _ = Task.Run(() => DispatchAsync(command, configuration, allowed, stoppingToken), stoppingToken);
            return Task.CompletedTask;
        };
        try
        {
            await client.LoginAsync(TokenType.Bot, configuration.Token);
            await client.StartAsync();
            await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception exception)
        {
            logger.LogWarning("The Discord bot could not connect ({ErrorType}).", exception.GetType().Name);
        }
        finally
        {
            try { await client.StopAsync(); }
            catch (Exception exception)
            {
                logger.LogWarning("The Discord bot could not stop cleanly ({ErrorType}).", exception.GetType().Name);
            }
        }
    }

    private async Task DispatchAsync(SocketSlashCommand command, DiscordBotOptions configuration, HashSet<string> allowed,
        CancellationToken stoppingToken)
    {
        try
        {
            if (command.GuildId != configuration.GuildId || !configuration.OperatorIds.Contains(command.User.Id))
            {
                await command.RespondAsync("You are not authorized to manage ARK servers.", ephemeral: true);
                return;
            }
            await command.DeferAsync(ephemeral: true);
            var action = command.Data.Options.FirstOrDefault(option => option.Name == "action")?.Value as string;
            var selector = command.Data.Options.FirstOrDefault(option => option.Name == "profile")?.Value as string;
            string result;
            try
            {
                result = await ExecuteCommandAsync(action, selector, allowed, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception exception)
            {
                logger.LogWarning("Discord server operation failed ({ErrorType}).", exception.GetType().Name);
                result = "The operation failed. See the profile activity in the web panel.";
            }
            await command.ModifyOriginalResponseAsync(properties =>
            {
                properties.Content = result.Length <= 1900 ? result : result[..1900] + "…";
                properties.AllowedMentions = AllowedMentions.None;
            });
        }
        catch (Exception exception)
        {
            logger.LogWarning("Discord command response failed ({ErrorType}).", exception.GetType().Name);
        }
    }

    private async Task<string> ExecuteCommandAsync(string? action, string? selector, HashSet<string> allowed,
        CancellationToken stoppingToken)
    {
        var profiles = manager.Profiles();
        if (action == "list")
            return profiles.Count == 0 ? "No server profiles." :
                string.Join(Environment.NewLine, profiles.Select(profile => $"{profile.Name} ({profile.Id})"));
        var matches = profiles.Where(profile => Guid.TryParse(selector, out var id) ? profile.Id == id :
            profile.Name.Equals(selector, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        if (matches.Length != 1)
            return "Supply a unique profile name or ID. Use /ark list to see available profiles.";
        var selected = matches[0];
        if (action == "status")
            return $"{selected.Name}: {manager.Status(selected.Id).State}";
        if (action is null || !allowed.Contains(action) || !Operations.TryGetValue(action, out var operation))
            return "That operation is disabled.";
        await manager.RunAsync(selected.Id, operation, null, stoppingToken);
        return $"{operation} completed for {selected.Name}.";
    }
}
