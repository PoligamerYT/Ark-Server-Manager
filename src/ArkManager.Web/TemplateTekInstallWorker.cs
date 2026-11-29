using System.Threading.Channels;
using ArkManager.Core;
using ArkManager.Infrastructure;

namespace ArkManager.Web;

internal sealed class TemplateTekInstallWorker(ServerManager manager, TekWrapperInstaller installer,
    ILogger<TemplateTekInstallWorker> logger) : BackgroundService
{
    private readonly Channel<Guid> requests = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions { SingleReader = true });

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        manager.OperationFinished += QueueInstall;
        try
        {
            foreach (var profile in manager.Profiles().Where(profile => profile.TekWrapperInstallPending))
                requests.Writer.TryWrite(profile.Id);
            await foreach (var id in requests.Reader.ReadAllAsync(stoppingToken))
            {
                try { await installer.InstallFromTemplateAsync(id, stoppingToken); }
                catch (Exception error) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogWarning("Planned TEKWrapper installation for {ProfileId} could not finish. {Error}", id, ServerManager.Error(error));
                    manager.TekActivity(id, "Planned TEKWrapper installation could not finish. " + ServerManager.Error(error));
                }
            }
        }
        finally { manager.OperationFinished -= QueueInstall; }
    }

    private void QueueInstall(OperationNotice notice)
    {
        if (notice.Succeeded && notice.Operation is Operation.Install or Operation.Update or Operation.Validate)
            requests.Writer.TryWrite(notice.ProfileId);
    }
}
