using CalradiaAI.Contracts;

namespace CalradiaAI.Web.Models;

public static class ConnectionStatuses
{
    public const string Waiting = "waiting";
    public const string Connected = "connected";
    public const string Stale = "stale";
    public const string Disconnected = "disconnected";

    public static string ToLabel(string status) => status switch
    {
        Waiting => "Oyun bağlantısı bekleniyor.",
        Connected => "Bağlı.",
        Stale => "Veri güncel değil.",
        Disconnected => "Bağlantı kesildi.",
        _ => "Bağlantı kesildi."
    };
}

public sealed record DashboardState(
    string ConnectionStatus,
    string StatusLabel,
    bool HasSnapshot,
    bool IsStale,
    DateTimeOffset? ReceivedAtUtc,
    CampaignSnapshot? Snapshot);

public sealed record DashboardOptions
{
    public TimeSpan StaleAfter { get; init; } = TimeSpan.FromSeconds(10);
    public TimeSpan MonitorPollInterval { get; init; } = TimeSpan.FromMilliseconds(500);
    public string? GameDataFilePath { get; init; }
}
