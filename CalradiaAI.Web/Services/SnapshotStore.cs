using CalradiaAI.Contracts;
using CalradiaAI.Web.Models;

namespace CalradiaAI.Web.Services;

public sealed record SnapshotUpdateOutcome(
    DashboardState State,
    bool ConnectionStatusChanged,
    bool StaleStatusChanged,
    bool SnapshotUpdated);

public sealed class SnapshotStore
{
    private readonly Lock _gate = new();
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _staleAfter;

    private CampaignSnapshot? _snapshot;
    private DateTimeOffset? _receivedAtUtc;
    private string _connectionStatus = ConnectionStatuses.Waiting;

    public SnapshotStore(TimeProvider timeProvider, DashboardOptions options)
    {
        _timeProvider = timeProvider;
        _staleAfter = options.StaleAfter;
    }

    public DashboardState GetCurrentState()
    {
        lock (_gate)
        {
            var now = _timeProvider.GetUtcNow();
            EvaluateStalenessLocked(now);
            return BuildStateLocked();
        }
    }

    public SnapshotUpdateOutcome ApplyValidatedSnapshot(CampaignSnapshot snapshot)
    {
        lock (_gate)
        {
            var now = _timeProvider.GetUtcNow();
            EvaluateStalenessLocked(now);

            var previousStatus = _connectionStatus;
            var previousStale = previousStatus == ConnectionStatuses.Stale;

            if (!SnapshotConstants.IsActiveSessionState(snapshot.GameState))
            {
                _snapshot = null;
                _receivedAtUtc = null;
                _connectionStatus = string.Equals(snapshot.GameState, SnapshotConstants.GameStateDisconnected, StringComparison.Ordinal)
                    ? ConnectionStatuses.Disconnected
                    : ConnectionStatuses.Waiting;

                var clearedState = BuildStateLocked();
                return new SnapshotUpdateOutcome(
                    clearedState,
                    ConnectionStatusChanged: !string.Equals(previousStatus, _connectionStatus, StringComparison.Ordinal),
                    StaleStatusChanged: previousStale,
                    SnapshotUpdated: true);
            }

            _snapshot = CloneSnapshot(snapshot);
            _receivedAtUtc = now;

            var isStale = IsSnapshotStaleLocked(now);
            _connectionStatus = isStale ? ConnectionStatuses.Stale : ConnectionStatuses.Connected;

            var nextState = BuildStateLocked();
            return new SnapshotUpdateOutcome(
                nextState,
                ConnectionStatusChanged: !string.Equals(previousStatus, _connectionStatus, StringComparison.Ordinal),
                StaleStatusChanged: previousStale != isStale,
                SnapshotUpdated: true);
        }
    }

    public DashboardState? TryTransitionToStale()
    {
        lock (_gate)
        {
            var now = _timeProvider.GetUtcNow();
            if (_snapshot is null || _connectionStatus != ConnectionStatuses.Connected)
            {
                return null;
            }

            if (!IsSnapshotStaleLocked(now))
            {
                return null;
            }

            _connectionStatus = ConnectionStatuses.Stale;
            return BuildStateLocked();
        }
    }

    private void EvaluateStalenessLocked(DateTimeOffset now)
    {
        if (_snapshot is not null &&
            _connectionStatus == ConnectionStatuses.Connected &&
            IsSnapshotStaleLocked(now))
        {
            _connectionStatus = ConnectionStatuses.Stale;
        }
    }

    private bool IsSnapshotStaleLocked(DateTimeOffset now)
    {
        if (_snapshot is null || _receivedAtUtc is null)
        {
            return false;
        }

        return (now - _receivedAtUtc.Value) >= _staleAfter ||
               (now - _snapshot.CapturedAtUtc) >= _staleAfter;
    }

    private DashboardState BuildStateLocked() => new(
        ConnectionStatus: _connectionStatus,
        StatusLabel: ConnectionStatuses.ToLabel(_connectionStatus),
        HasSnapshot: _snapshot is not null,
        IsStale: _connectionStatus == ConnectionStatuses.Stale,
        ReceivedAtUtc: _receivedAtUtc,
        Snapshot: _snapshot is null ? null : CloneSnapshot(_snapshot));

    private static CampaignSnapshot CloneSnapshot(CampaignSnapshot source) => new()
    {
        SchemaVersion = source.SchemaVersion,
        SessionId = source.SessionId,
        CapturedAtUtc = source.CapturedAtUtc,
        Source = source.Source,
        GameState = source.GameState,
        PlayerName = source.PlayerName,
        ClanName = source.ClanName,
        Culture = source.Culture,
        Gold = source.Gold,
        TroopCount = source.TroopCount
    };
}
