using CalradiaAI.Web.Hubs;
using CalradiaAI.Web.Models;
using Microsoft.AspNetCore.SignalR;

namespace CalradiaAI.Web.Services;

public sealed class StalenessMonitorService(
    SnapshotStore store,
    IHubContext<GameHub> hubContext,
    TimeProvider timeProvider,
    DashboardOptions options) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(options.MonitorPollInterval, timeProvider, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            var staleState = store.TryTransitionToStale();
            if (staleState is not null)
            {
                await hubContext.Clients.All.SendAsync(GameHub.StaleStateChangedEvent, staleState, stoppingToken);
                await hubContext.Clients.All.SendAsync(GameHub.ConnectionStateChangedEvent, staleState, stoppingToken);
            }
        }
    }
}
