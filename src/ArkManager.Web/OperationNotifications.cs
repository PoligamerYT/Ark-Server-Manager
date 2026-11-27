using System.Text.RegularExpressions;
using System.Threading.Channels;
using ArkManager.Core;
using ArkManager.Infrastructure;
using MailKit.Security;
using MimeKit;

namespace ArkManager.Web;

public sealed class OperationNotifications(ManagerOptions options, ServerManager manager, ILogger<OperationNotifications> logger) : BackgroundService
{
    private readonly Channel<OperationNotice> queue = Channel.CreateBounded<OperationNotice>(new BoundedChannelOptions(64)
    {
        FullMode = BoundedChannelFullMode.DropOldest
    });

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Uri? webhook = null;
        if (!string.IsNullOrWhiteSpace(options.DiscordWebhookUrl) && !TryWebhook(options.DiscordWebhookUrl, out webhook))
        {
            logger.LogWarning("Discord notifications require a valid HTTPS Discord webhook.");
            webhook = null;
        }
        var smtp = ReadSmtp(options.Smtp);
        if (webhook is null && smtp is null)
            return;

        using var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false })
        {
            Timeout = TimeSpan.FromSeconds(10)
        };
        manager.OperationFinished += Enqueue;
        try
        {
            await foreach (var notice in queue.Reader.ReadAllAsync(stoppingToken))
            {
                var outcome = notice.Succeeded ? "completed" : "failed";
                var content = $"ARK Server Manager: {notice.Operation} {outcome} for {notice.Profile}.";
                if (webhook is not null)
                    await SendDiscordAsync(client, webhook, content, stoppingToken);
                if (smtp is { } mailAddresses)
                    await SendMailAsync(mailAddresses, content, stoppingToken);
            }
        }
        finally
        {
            manager.OperationFinished -= Enqueue;
        }
    }

    private async Task SendDiscordAsync(HttpClient client, Uri webhook, string content, CancellationToken stoppingToken)
    {
        try
        {
            using var response = await client.PostAsJsonAsync(webhook, new
            {
                content,
                allowed_mentions = new { parse = Array.Empty<string>() }
            }, stoppingToken);
            if (!response.IsSuccessStatusCode)
                logger.LogWarning("Discord notification returned HTTP {StatusCode}.", (int)response.StatusCode);
        }
        catch (HttpRequestException)
        {
            logger.LogWarning("The Discord notification could not be delivered.");
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning("The Discord notification timed out.");
        }
    }

    private (MailboxAddress From, InternetAddressList To)? ReadSmtp(SmtpOptions smtp)
    {
        if (string.IsNullOrWhiteSpace(smtp.Host))
            return null;
        if (smtp.Port is < 1 or > 65535 || string.IsNullOrWhiteSpace(smtp.From) || string.IsNullOrWhiteSpace(smtp.To) ||
            !MailboxAddress.TryParse(smtp.From, out var from) || !InternetAddressList.TryParse(smtp.To, out var to) ||
            to.Count == 0 || (string.IsNullOrEmpty(smtp.Username) != string.IsNullOrEmpty(smtp.Password)))
        {
            logger.LogWarning("SMTP notifications have incomplete host, account or recipient settings.");
            return null;
        }
        return (from, to);
    }

    private async Task SendMailAsync((MailboxAddress From, InternetAddressList To) address, string content, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            using var smtp = new MailKit.Net.Smtp.SmtpClient();
            var configuration = options.Smtp;
            await smtp.ConnectAsync(configuration.Host!, configuration.Port,
                configuration.ImplicitTls ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls, timeout.Token);
            if (configuration.Username is { Length: > 0 })
                await smtp.AuthenticateAsync(configuration.Username, configuration.Password!, timeout.Token);
            using var message = new MimeMessage { Subject = "ARK Server Manager", Body = new TextPart("plain") { Text = content } };
            message.From.Add(address.From);
            message.To.AddRange(address.To);
            await smtp.SendAsync(FormatOptions.Default, new MailKit.SendRequest(message), timeout.Token);
            await smtp.DisconnectAsync(true, timeout.Token);
        }
        catch (Exception exception) when (!token.IsCancellationRequested)
        {
            logger.LogWarning("SMTP notification could not be delivered ({ErrorType}).", exception.GetType().Name);
        }
    }

    private void Enqueue(OperationNotice notice)
    {
        if (notice.Operation != Operation.CheckUpdate)
            queue.Writer.TryWrite(notice);
    }

    private static bool TryWebhook(string value, out Uri? webhook)
    {
        return Uri.TryCreate(value, UriKind.Absolute, out webhook) &&
            webhook.Scheme == Uri.UriSchemeHttps && webhook.Host.Equals("discord.com", StringComparison.OrdinalIgnoreCase) &&
            webhook.IsDefaultPort && webhook.UserInfo.Length == 0 && webhook.Fragment.Length == 0 &&
            Regex.IsMatch(webhook.AbsolutePath, "^/api/(?:v[0-9]+/)?webhooks/[0-9]+/[A-Za-z0-9_-]+$",
                RegexOptions.NonBacktracking);
    }
}
