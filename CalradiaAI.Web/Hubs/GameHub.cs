using CalradiaAI.Web.Services;
using Microsoft.AspNetCore.SignalR;

namespace CalradiaAI.Web.Hubs;

public sealed class GameHub(SnapshotStore store) : Hub
{
    public const string StateSyncedEvent = "StateSynced";
    public const string SnapshotUpdatedEvent = "SnapshotUpdated";
    public const string ConnectionStateChangedEvent = "ConnectionStateChanged";
    public const string StaleStateChangedEvent = "StaleStateChanged";

    public override async Task OnConnectedAsync()
    {
        await Clients.Caller.SendAsync(StateSyncedEvent, store.GetCurrentState(), Context.ConnectionAborted);
        await base.OnConnectedAsync();
    }
}
