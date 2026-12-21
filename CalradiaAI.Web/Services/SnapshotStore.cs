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
        TroopCount = source.TroopCount,
        Roster = CloneRoster(source.Roster),
        PrisonerRoster = ClonePrisonerRoster(source.PrisonerRoster),
        WorldContext = CloneWorldContext(source.WorldContext),
        PartyUpgrades = ClonePartyUpgrades(source.PartyUpgrades),
        PrisonerRecruitment = ClonePrisonerRecruitment(source.PrisonerRecruitment),
        BattleContext = CloneBattleContext(source.BattleContext)
    };

    private static PartyRosterSnapshot? CloneRoster(PartyRosterSnapshot? source)
    {
        if (source is null)
        {
            return null;
        }

        var clonedEntries = source.Entries is { Count: > 0 }
            ? Array.AsReadOnly(source.Entries.Select(e => new PartyRosterEntry
            {
                TroopStringId = e.TroopStringId,
                Count = e.Count,
                WoundedCount = e.WoundedCount,
                IsHero = e.IsHero,
                RuntimeDisplayName = e.RuntimeDisplayName,
                RuntimeCultureId = e.RuntimeCultureId
            }).ToArray())
            : (IReadOnlyList<PartyRosterEntry>)Array.Empty<PartyRosterEntry>();

        var clonedDiagnostics = source.DiagnosticCodes is { Count: > 0 }
            ? Array.AsReadOnly(source.DiagnosticCodes.ToArray())
            : (IReadOnlyList<string>)Array.Empty<string>();

        return new PartyRosterSnapshot
        {
            CaptureStatus = source.CaptureStatus,
            Entries = clonedEntries,
            CapturedTotalCount = source.CapturedTotalCount,
            CapturedWoundedCount = source.CapturedWoundedCount,
            DiagnosticCodes = clonedDiagnostics
        };
    }

    private static PrisonerRosterSnapshot? ClonePrisonerRoster(PrisonerRosterSnapshot? source)
    {
        if (source is null)
        {
            return null;
        }

        var clonedEntries = source.Entries is { Count: > 0 }
            ? Array.AsReadOnly(source.Entries.Select(e => new PrisonerRosterEntry
            {
                TroopStringId = e.TroopStringId,
                Count = e.Count,
                IsHero = e.IsHero,
                RuntimeDisplayName = e.RuntimeDisplayName,
                RuntimeCultureId = e.RuntimeCultureId
            }).ToArray())
            : (IReadOnlyList<PrisonerRosterEntry>)Array.Empty<PrisonerRosterEntry>();

        var clonedDiagnostics = source.DiagnosticCodes is { Count: > 0 }
            ? Array.AsReadOnly(source.DiagnosticCodes.ToArray())
            : (IReadOnlyList<string>)Array.Empty<string>();

        return new PrisonerRosterSnapshot
        {
            CaptureStatus = source.CaptureStatus,
            Entries = clonedEntries,
            CapturedTotalCount = source.CapturedTotalCount,
            DiagnosticCodes = clonedDiagnostics
        };
    }

    private static WorldContextSnapshot? CloneWorldContext(WorldContextSnapshot? source)
    {
        if (source is null)
        {
            return null;
        }

        AttachedArmySnapshot? clonedArmy = source.AttachedArmy is null
            ? null
            : new AttachedArmySnapshot
            {
                ArmyName = source.AttachedArmy.ArmyName,
                LeaderName = source.AttachedArmy.LeaderName,
                PartyCount = source.AttachedArmy.PartyCount,
                TotalManCount = source.AttachedArmy.TotalManCount,
                TotalHealthyMembers = source.AttachedArmy.TotalHealthyMembers,
                TotalStrength = source.AttachedArmy.TotalStrength,
                IsPlayerLeader = source.AttachedArmy.IsPlayerLeader
            };

        var clonedSettlements = source.Settlements is { Count: > 0 }
            ? Array.AsReadOnly(source.Settlements.Select(s => new SettlementStatusSnapshot
            {
                SettlementId = s.SettlementId,
                Name = s.Name,
                SettlementType = s.SettlementType,
                CultureId = s.CultureId,
                OwnerClanName = s.OwnerClanName,
                OwnerFactionId = s.OwnerFactionId,
                OwnerFactionName = s.OwnerFactionName,
                IsAtWarWithPlayer = s.IsAtWarWithPlayer,
                IsPlayerOwned = s.IsPlayerOwned,
                GarrisonCount = s.GarrisonCount,
                GarrisonWoundedCount = s.GarrisonWoundedCount,
                GarrisonStrength = s.GarrisonStrength,
                MilitiaCount = s.MilitiaCount,
                MilitiaStrength = s.MilitiaStrength,
                StationedLordPartyCount = s.StationedLordPartyCount,
                StationedLordTroopCount = s.StationedLordTroopCount,
                StationedLordStrength = s.StationedLordStrength,
                WallLevel = s.WallLevel,
                FoodStocks = s.FoodStocks,
                IsUnderSiege = s.IsUnderSiege,
                SiegeAttackerCount = s.SiegeAttackerCount,
                SiegeDefenderCount = s.SiegeDefenderCount,
                SiegeAttackerStrength = s.SiegeAttackerStrength,
                SiegeDefenderStrength = s.SiegeDefenderStrength,
                AttackerSiegeEnginesCount = s.AttackerSiegeEnginesCount,
                DefenderSiegeEnginesCount = s.DefenderSiegeEnginesCount,
                IsPlayerSiege = s.IsPlayerSiege
            }).ToArray())
            : (IReadOnlyList<SettlementStatusSnapshot>)Array.Empty<SettlementStatusSnapshot>();

        var clonedDiagnostics = source.DiagnosticCodes is { Count: > 0 }
            ? Array.AsReadOnly(source.DiagnosticCodes.ToArray())
            : (IReadOnlyList<string>)Array.Empty<string>();

        IReadOnlyList<KingdomStatusSnapshot>? clonedKingdoms = source.Kingdoms is null
            ? null
            : source.Kingdoms.Count == 0
                ? (IReadOnlyList<KingdomStatusSnapshot>)Array.Empty<KingdomStatusSnapshot>()
                : Array.AsReadOnly(source.Kingdoms.Select(k => new KingdomStatusSnapshot
                {
                    KingdomId = k.KingdomId,
                    Name = k.Name,
                    InformalName = k.InformalName,
                    CultureId = k.CultureId,
                    LeaderName = k.LeaderName,
                    RulingClanName = k.RulingClanName,
                    IsEliminated = k.IsEliminated,
                    IsPlayerKingdom = k.IsPlayerKingdom,
                    CurrentTotalStrength = k.CurrentTotalStrength,
                    ClanCount = k.ClanCount,
                    ActiveLordPartyCount = k.ActiveLordPartyCount,
                    ActiveLordPartyTroopCount = k.ActiveLordPartyTroopCount,
                    ActiveArmyCount = k.ActiveArmyCount,
                    ActiveArmyTotalTroopCount = k.ActiveArmyTotalTroopCount,
                    ActiveArmyTotalHealthyCount = k.ActiveArmyTotalHealthyCount,
                    ActiveArmyTotalStrength = k.ActiveArmyTotalStrength,
                    Armies = k.Armies is { Count: > 0 }
                        ? Array.AsReadOnly(k.Armies.Select(a => new KingdomArmySnapshot
                        {
                            ArmyName = a.ArmyName,
                            LeaderName = a.LeaderName,
                            PartyCount = a.PartyCount,
                            TotalManCount = a.TotalManCount,
                            TotalHealthyMembers = a.TotalHealthyMembers,
                            TotalStrength = a.TotalStrength,
                            Cohesion = a.Cohesion,
                            TargetName = a.TargetName
                        }).ToArray())
                        : (IReadOnlyList<KingdomArmySnapshot>)Array.Empty<KingdomArmySnapshot>(),
                    TownCount = k.TownCount,
                    CastleCount = k.CastleCount,
                    SettlementNamesSample = k.SettlementNamesSample is { Count: > 0 }
                        ? Array.AsReadOnly(k.SettlementNamesSample.ToArray())
                        : (IReadOnlyList<string>)Array.Empty<string>(),
                    AtWarWithKingdomIds = k.AtWarWithKingdomIds is { Count: > 0 }
                        ? Array.AsReadOnly(k.AtWarWithKingdomIds.ToArray())
                        : (IReadOnlyList<string>)Array.Empty<string>(),
                    AtWarWithKingdomNames = k.AtWarWithKingdomNames is { Count: > 0 }
                        ? Array.AsReadOnly(k.AtWarWithKingdomNames.ToArray())
                        : (IReadOnlyList<string>)Array.Empty<string>(),
                    AtWarWithMinorFactionCount = k.AtWarWithMinorFactionCount,
                    AlliedKingdomIds = k.AlliedKingdomIds is { Count: > 0 }
                        ? Array.AsReadOnly(k.AlliedKingdomIds.ToArray())
                        : (IReadOnlyList<string>)Array.Empty<string>(),
                    AlliedKingdomNames = k.AlliedKingdomNames is { Count: > 0 }
                        ? Array.AsReadOnly(k.AlliedKingdomNames.ToArray())
                        : (IReadOnlyList<string>)Array.Empty<string>(),
                    IsAtWarWithPlayer = k.IsAtWarWithPlayer,
                    IsAlliedWithPlayer = k.IsAlliedWithPlayer,
                    PlayerStance = k.PlayerStance is null
                        ? null
                        : new KingdomWarStanceSnapshot
                        {
                            PlayerSideCasualties = k.PlayerStance.PlayerSideCasualties,
                            TargetSideCasualties = k.PlayerStance.TargetSideCasualties,
                            PlayerSideSuccessfulSieges = k.PlayerStance.PlayerSideSuccessfulSieges,
                            TargetSideSuccessfulSieges = k.PlayerStance.TargetSideSuccessfulSieges,
                            DailyTributePaidByPlayer = k.PlayerStance.DailyTributePaidByPlayer
                        },
                    MissingFields = k.MissingFields is { Count: > 0 }
                        ? Array.AsReadOnly(k.MissingFields.ToArray())
                        : (IReadOnlyList<string>)Array.Empty<string>()
                }).ToArray());

        return new WorldContextSnapshot
        {
            CaptureStatus = source.CaptureStatus,
            PlayerFactionId = source.PlayerFactionId,
            PlayerFactionName = source.PlayerFactionName,
            PlayerPartyStrength = source.PlayerPartyStrength,
            PlayerHealthyTroopCount = source.PlayerHealthyTroopCount,
            CurrentSettlementId = source.CurrentSettlementId,
            CurrentSettlementName = source.CurrentSettlementName,
            AttachedArmy = clonedArmy,
            Settlements = clonedSettlements,
            DiagnosticCodes = clonedDiagnostics,
            PlayerKingdomId = source.PlayerKingdomId,
            PlayerKingdomName = source.PlayerKingdomName,
            IsPlayerMercenary = source.IsPlayerMercenary,
            IsPlayerKingdomRuler = source.IsPlayerKingdomRuler,
            PlayerClanStrength = source.PlayerClanStrength,
            KingdomCaptureStatus = source.KingdomCaptureStatus,
            Kingdoms = clonedKingdoms
        };
    }

    private static PartyUpgradeSnapshot? ClonePartyUpgrades(PartyUpgradeSnapshot? source)
    {
        if (source is null) return null;
        return new PartyUpgradeSnapshot
        {
            CaptureStatus = source.CaptureStatus,
            PlayerGold = source.PlayerGold,
            TotalUpgradeReadyCount = source.TotalUpgradeReadyCount,
            Entries = source.Entries is { Count: > 0 }
                ? Array.AsReadOnly(source.Entries.Select(e => new PartyTroopUpgradeEntrySnapshot
                {
                    TroopStringId = e.TroopStringId,
                    Count = e.Count,
                    WoundedCount = e.WoundedCount,
                    CurrentXp = e.CurrentXp,
                    EligibilityState = e.EligibilityState,
                    TotalEligibleCount = e.TotalEligibleCount,
                    Targets = e.Targets is { Count: > 0 }
                        ? Array.AsReadOnly(e.Targets.Select(t => new PartyTroopUpgradeTargetSnapshot
                        {
                            TargetStringId = t.TargetStringId,
                            TargetDisplayName = t.TargetDisplayName,
                            RequiredXpPerTroop = t.RequiredXpPerTroop,
                            RequiredGoldPerTroop = t.RequiredGoldPerTroop,
                            RequiredItemCategoryId = t.RequiredItemCategoryId,
                            RequiredItemCategoryName = t.RequiredItemCategoryName,
                            AvailableRequiredItemCount = t.AvailableRequiredItemCount,
                            HasRequiredItems = t.HasRequiredItems,
                            HasRequiredPerks = t.HasRequiredPerks,
                            RequiredPerkName = t.RequiredPerkName,
                            XpReadyCount = t.XpReadyCount,
                            EligibleCount = t.EligibleCount,
                            EligibilityState = t.EligibilityState
                        }).ToArray())
                        : (IReadOnlyList<PartyTroopUpgradeTargetSnapshot>)Array.Empty<PartyTroopUpgradeTargetSnapshot>()
                }).ToArray())
                : (IReadOnlyList<PartyTroopUpgradeEntrySnapshot>)Array.Empty<PartyTroopUpgradeEntrySnapshot>(),
            DiagnosticCodes = source.DiagnosticCodes is { Count: > 0 }
                ? Array.AsReadOnly(source.DiagnosticCodes.ToArray())
                : (IReadOnlyList<string>)Array.Empty<string>()
        };
    }

    private static PrisonerRecruitmentSnapshot? ClonePrisonerRecruitment(PrisonerRecruitmentSnapshot? source)
    {
        if (source is null) return null;
        return new PrisonerRecruitmentSnapshot
        {
            CaptureStatus = source.CaptureStatus,
            TotalRecruitableNowCount = source.TotalRecruitableNowCount,
            Entries = source.Entries is { Count: > 0 }
                ? Array.AsReadOnly(source.Entries.Select(e => new PrisonerRecruitmentEntrySnapshot
                {
                    TroopStringId = e.TroopStringId,
                    Count = e.Count,
                    IsHero = e.IsHero,
                    RuntimeDisplayName = e.RuntimeDisplayName,
                    RuntimeCultureId = e.RuntimeCultureId,
                    RecruitmentState = e.RecruitmentState,
                    RecruitableNowCount = e.RecruitableNowCount,
                    CurrentConformity = e.CurrentConformity,
                    ConformityNeededPerPrisoner = e.ConformityNeededPerPrisoner,
                    ConformityGainPerHour = e.ConformityGainPerHour,
                    EstimatedHoursToNextRecruitable = e.EstimatedHoursToNextRecruitable,
                    MoraleEffectPerRecruit = e.MoraleEffectPerRecruit,
                    RestrictionReason = e.RestrictionReason
                }).ToArray())
                : (IReadOnlyList<PrisonerRecruitmentEntrySnapshot>)Array.Empty<PrisonerRecruitmentEntrySnapshot>(),
            DiagnosticCodes = source.DiagnosticCodes is { Count: > 0 }
                ? Array.AsReadOnly(source.DiagnosticCodes.ToArray())
                : (IReadOnlyList<string>)Array.Empty<string>()
        };
    }

    private static LiveBattleSnapshot? CloneBattleContext(LiveBattleSnapshot? source)
    {
        if (source is null) return null;
        return new LiveBattleSnapshot
        {
            CaptureStatus = source.CaptureStatus,
            BattleId = source.BattleId,
            CapturedAtUtc = source.CapturedAtUtc,
            MissionMode = source.MissionMode,
            BattleType = source.BattleType,
            SceneName = source.SceneName,
            TerrainType = source.TerrainType,
            SettlementName = source.SettlementName,
            PlayerSide = source.PlayerSide,
            BattleSize = source.BattleSize,
            IsDeploymentOver = source.IsDeploymentOver,
            MissionTimeSeconds = source.MissionTimeSeconds,
            FriendlySide = CloneBattleSide(source.FriendlySide),
            EnemySide = CloneBattleSide(source.EnemySide),
            DiagnosticCodes = source.DiagnosticCodes is { Count: > 0 }
                ? Array.AsReadOnly(source.DiagnosticCodes.ToArray())
                : (IReadOnlyList<string>)Array.Empty<string>()
        };
    }

    private static BattleSideSnapshot? CloneBattleSide(BattleSideSnapshot? source)
    {
        if (source is null) return null;
        return new BattleSideSnapshot
        {
            SideRole = source.SideRole,
            CommanderName = source.CommanderName,
            FactionName = source.FactionName,
            ParticipatingPartyCount = source.ParticipatingPartyCount,
            CampaignStartingHealthyCount = source.CampaignStartingHealthyCount,
            CampaignCurrentTroopCount = source.CampaignCurrentTroopCount,
            CampaignStrengthRatio = source.CampaignStrengthRatio,
            DeployedActiveCount = source.DeployedActiveCount,
            RemainingReinforcementsCount = source.RemainingReinforcementsCount,
            IsReinforcementEnabled = source.IsReinforcementEnabled,
            IsSideDepleted = source.IsSideDepleted,
            DeployedInfantryCount = source.DeployedInfantryCount,
            DeployedRangedCount = source.DeployedRangedCount,
            DeployedCavalryCount = source.DeployedCavalryCount,
            DeployedHorseArcherCount = source.DeployedHorseArcherCount,
            DeployedOtherCount = source.DeployedOtherCount,
            KilledCount = source.KilledCount,
            WoundedCount = source.WoundedCount,
            RoutedCount = source.RoutedCount,
            TotalCasualtiesCount = source.TotalCasualtiesCount,
            Formations = source.Formations is { Count: > 0 }
                ? Array.AsReadOnly(source.Formations.Select(f => new BattleFormationSnapshot
                {
                    FormationClass = f.FormationClass,
                    UnitCount = f.UnitCount,
                    ArrangementOrder = f.ArrangementOrder,
                    MovementOrder = f.MovementOrder,
                    FiringOrder = f.FiringOrder,
                    InfantryRatio = f.InfantryRatio,
                    RangedRatio = f.RangedRatio,
                    CavalryRatio = f.CavalryRatio,
                    HorseArcherRatio = f.HorseArcherRatio,
                    ShieldRatio = f.ShieldRatio,
                    FormationPower = f.FormationPower,
                    CasualtyRatio = f.CasualtyRatio,
                    IsUnderRangedAttack = f.IsUnderRangedAttack,
                    IsUnderCavalryCharge = f.IsUnderCavalryCharge
                }).ToArray())
                : (IReadOnlyList<BattleFormationSnapshot>)Array.Empty<BattleFormationSnapshot>()
        };
    }
}
