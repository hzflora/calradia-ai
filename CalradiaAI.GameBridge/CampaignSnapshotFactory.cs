using System;
using System.Text;
using CalradiaAI.Contracts;

namespace CalradiaAI.GameBridge
{
    internal static class CampaignSnapshotFactory
    {
        public static CampaignSnapshot CreateActiveSnapshot(
            string sessionId,
            DateTimeOffset capturedAtUtc,
            string gameState,
            string playerName,
            string clanName,
            string culture,
            int? gold,
            int? troopCount)
        {
            var effectiveState = SnapshotConstants.IsValidGameState(gameState)
                ? gameState
                : SnapshotConstants.GameStateCampaign;

            return new CampaignSnapshot
            {
                SchemaVersion = SnapshotConstants.SupportedSchemaVersion,
                SessionId = NormalizeSessionId(sessionId),
                CapturedAtUtc = capturedAtUtc.ToUniversalTime(),
                Source = SnapshotConstants.SourceGameBridge,
                GameState = effectiveState,
                PlayerName = NormalizeOptionalText(playerName, SnapshotConstants.MaxNameLength),
                ClanName = NormalizeOptionalText(clanName, SnapshotConstants.MaxNameLength),
                Culture = NormalizeOptionalText(culture, SnapshotConstants.MaxCultureLength),
                Gold = NormalizeMetric(gold, SnapshotConstants.MaxGold),
                TroopCount = NormalizeMetric(troopCount, SnapshotConstants.MaxTroopCount)
            };
        }

        public static CampaignSnapshot CreateActiveV2Snapshot(
            string sessionId,
            DateTimeOffset capturedAtUtc,
            string gameState,
            string playerName,
            string clanName,
            string culture,
            int? gold,
            int? troopCount,
            PartyRosterSnapshot roster)
        {
            var effectiveState = SnapshotConstants.IsValidGameState(gameState)
                ? gameState
                : SnapshotConstants.GameStateCampaign;

            return new CampaignSnapshot
            {
                SchemaVersion = SnapshotConstants.SchemaVersionV2,
                SessionId = NormalizeSessionId(sessionId),
                CapturedAtUtc = capturedAtUtc.ToUniversalTime(),
                Source = SnapshotConstants.SourceGameBridge,
                GameState = effectiveState,
                PlayerName = NormalizeOptionalText(playerName, SnapshotConstants.MaxNameLength),
                ClanName = NormalizeOptionalText(clanName, SnapshotConstants.MaxNameLength),
                Culture = NormalizeOptionalText(culture, SnapshotConstants.MaxCultureLength),
                Gold = NormalizeMetric(gold, SnapshotConstants.MaxGold),
                TroopCount = NormalizeMetric(troopCount, SnapshotConstants.MaxTroopCount),
                Roster = roster ?? new PartyRosterSnapshot
                {
                    CaptureStatus = PartyRosterCaptureStatus.Unavailable,
                    Entries = Array.Empty<PartyRosterEntry>(),
                    CapturedTotalCount = 0,
                    CapturedWoundedCount = 0,
                    DiagnosticCodes = new[] { PartyRosterDiagnosticCodes.RosterCaptureUnavailable }
                }
            };
        }

        public static CampaignSnapshot CreateActiveV3Snapshot(
            string sessionId,
            DateTimeOffset capturedAtUtc,
            string gameState,
            string playerName,
            string clanName,
            string culture,
            int? gold,
            int? troopCount,
            PartyRosterSnapshot roster,
            PrisonerRosterSnapshot prisonerRoster)
        {
            var effectiveState = SnapshotConstants.IsValidGameState(gameState)
                ? gameState
                : SnapshotConstants.GameStateCampaign;

            return new CampaignSnapshot
            {
                SchemaVersion = SnapshotConstants.SchemaVersionV3,
                SessionId = NormalizeSessionId(sessionId),
                CapturedAtUtc = capturedAtUtc.ToUniversalTime(),
                Source = SnapshotConstants.SourceGameBridge,
                GameState = effectiveState,
                PlayerName = NormalizeOptionalText(playerName, SnapshotConstants.MaxNameLength),
                ClanName = NormalizeOptionalText(clanName, SnapshotConstants.MaxNameLength),
                Culture = NormalizeOptionalText(culture, SnapshotConstants.MaxCultureLength),
                Gold = NormalizeMetric(gold, SnapshotConstants.MaxGold),
                // Preserve MainParty.MemberRoster.TotalManCount strictly (never include prisoners).
                TroopCount = NormalizeMetric(troopCount, SnapshotConstants.MaxTroopCount),
                Roster = roster ?? new PartyRosterSnapshot
                {
                    CaptureStatus = PartyRosterCaptureStatus.Unavailable,
                    Entries = Array.Empty<PartyRosterEntry>(),
                    CapturedTotalCount = 0,
                    CapturedWoundedCount = 0,
                    DiagnosticCodes = new[] { PartyRosterDiagnosticCodes.RosterCaptureUnavailable }
                },
                PrisonerRoster = prisonerRoster ?? new PrisonerRosterSnapshot
                {
                    CaptureStatus = PrisonerRosterCaptureStatus.Unavailable,
                    Entries = Array.Empty<PrisonerRosterEntry>(),
                    CapturedTotalCount = 0,
                    DiagnosticCodes = new[] { PrisonerRosterDiagnosticCodes.PrisonerCaptureUnavailable }
                }
            };
        }

        public static CampaignSnapshot CreateActiveV4Snapshot(
            string sessionId,
            DateTimeOffset capturedAtUtc,
            string gameState,
            string playerName,
            string clanName,
            string culture,
            int? gold,
            int? troopCount,
            PartyRosterSnapshot roster,
            PrisonerRosterSnapshot prisonerRoster)
        {
            return CreateActiveDetailedSnapshot(
                SnapshotConstants.SchemaVersionV4,
                sessionId,
                capturedAtUtc,
                gameState,
                playerName,
                clanName,
                culture,
                gold,
                troopCount,
                roster,
                prisonerRoster);
        }

        public static CampaignSnapshot CreateActiveV5Snapshot(
            string sessionId,
            DateTimeOffset capturedAtUtc,
            string gameState,
            string playerName,
            string clanName,
            string culture,
            int? gold,
            int? troopCount,
            PartyRosterSnapshot roster,
            PrisonerRosterSnapshot prisonerRoster)
        {
            return CreateActiveDetailedSnapshot(
                SnapshotConstants.SchemaVersionV5,
                sessionId,
                capturedAtUtc,
                gameState,
                playerName,
                clanName,
                culture,
                gold,
                troopCount,
                roster,
                prisonerRoster,
                worldContext: null);
        }

        public static CampaignSnapshot CreateActiveV6Snapshot(
            string sessionId,
            DateTimeOffset capturedAtUtc,
            string gameState,
            string playerName,
            string clanName,
            string culture,
            int? gold,
            int? troopCount,
            PartyRosterSnapshot roster,
            PrisonerRosterSnapshot prisonerRoster,
            WorldContextSnapshot worldContext)
        {
            return CreateActiveDetailedSnapshot(
                SnapshotConstants.SchemaVersionV6,
                sessionId,
                capturedAtUtc,
                gameState,
                playerName,
                clanName,
                culture,
                gold,
                troopCount,
                roster,
                prisonerRoster,
                worldContext ?? new WorldContextSnapshot
                {
                    CaptureStatus = WorldContextCaptureStatus.Unavailable,
                    Settlements = Array.Empty<SettlementStatusSnapshot>(),
                    DiagnosticCodes = new[] { WorldContextDiagnosticCodes.WorldContextUnavailable }
                });
        }

        public static CampaignSnapshot CreateActiveV7Snapshot(
            string sessionId,
            DateTimeOffset capturedAtUtc,
            string gameState,
            string playerName,
            string clanName,
            string culture,
            int? gold,
            int? troopCount,
            PartyRosterSnapshot roster,
            PrisonerRosterSnapshot prisonerRoster,
            WorldContextSnapshot worldContext)
        {
            return CreateActiveDetailedSnapshot(
                SnapshotConstants.SchemaVersionV7,
                sessionId,
                capturedAtUtc,
                gameState,
                playerName,
                clanName,
                culture,
                gold,
                troopCount,
                roster,
                prisonerRoster,
                worldContext ?? new WorldContextSnapshot
                {
                    CaptureStatus = WorldContextCaptureStatus.Unavailable,
                    Settlements = Array.Empty<SettlementStatusSnapshot>(),
                    DiagnosticCodes = new[] { WorldContextDiagnosticCodes.WorldContextUnavailable },
                    KingdomCaptureStatus = WorldContextCaptureStatus.Unavailable,
                    Kingdoms = Array.Empty<KingdomStatusSnapshot>()
                });
        }

        public static CampaignSnapshot CreateActiveV8Snapshot(
            string sessionId,
            DateTimeOffset capturedAtUtc,
            string gameState,
            string playerName,
            string clanName,
            string culture,
            int? gold,
            int? troopCount,
            PartyRosterSnapshot roster,
            PrisonerRosterSnapshot prisonerRoster,
            WorldContextSnapshot worldContext,
            PartyUpgradeSnapshot partyUpgrades,
            PrisonerRecruitmentSnapshot prisonerRecruitment,
            LiveBattleSnapshot battleContext)
        {
            return CreateActiveDetailedSnapshot(
                SnapshotConstants.SchemaVersionV8,
                sessionId,
                capturedAtUtc,
                gameState,
                playerName,
                clanName,
                culture,
                gold,
                troopCount,
                roster,
                prisonerRoster,
                worldContext ?? new WorldContextSnapshot
                {
                    CaptureStatus = WorldContextCaptureStatus.Unavailable,
                    Settlements = Array.Empty<SettlementStatusSnapshot>(),
                    DiagnosticCodes = new[] { WorldContextDiagnosticCodes.WorldContextUnavailable },
                    KingdomCaptureStatus = WorldContextCaptureStatus.Unavailable,
                    Kingdoms = Array.Empty<KingdomStatusSnapshot>()
                },
                partyUpgrades: partyUpgrades,
                prisonerRecruitment: prisonerRecruitment,
                battleContext: battleContext);
        }

        private static CampaignSnapshot CreateActiveDetailedSnapshot(
            int schemaVersion,
            string sessionId,
            DateTimeOffset capturedAtUtc,
            string gameState,
            string playerName,
            string clanName,
            string culture,
            int? gold,
            int? troopCount,
            PartyRosterSnapshot roster,
            PrisonerRosterSnapshot prisonerRoster,
            WorldContextSnapshot worldContext = null,
            PartyUpgradeSnapshot partyUpgrades = null,
            PrisonerRecruitmentSnapshot prisonerRecruitment = null,
            LiveBattleSnapshot battleContext = null)
        {
            var effectiveState = SnapshotConstants.IsValidGameState(gameState)
                ? gameState
                : SnapshotConstants.GameStateCampaign;

            return new CampaignSnapshot
            {
                SchemaVersion = schemaVersion,
                SessionId = NormalizeSessionId(sessionId),
                CapturedAtUtc = capturedAtUtc.ToUniversalTime(),
                Source = SnapshotConstants.SourceGameBridge,
                GameState = effectiveState,
                PlayerName = NormalizeOptionalText(playerName, SnapshotConstants.MaxNameLength),
                ClanName = NormalizeOptionalText(clanName, SnapshotConstants.MaxNameLength),
                Culture = NormalizeOptionalText(culture, SnapshotConstants.MaxCultureLength),
                Gold = NormalizeMetric(gold, SnapshotConstants.MaxGold),
                // Preserve MainParty.MemberRoster.TotalManCount strictly (never include prisoners).
                TroopCount = NormalizeMetric(troopCount, SnapshotConstants.MaxTroopCount),
                Roster = roster ?? new PartyRosterSnapshot
                {
                    CaptureStatus = PartyRosterCaptureStatus.Unavailable,
                    Entries = Array.Empty<PartyRosterEntry>(),
                    CapturedTotalCount = 0,
                    CapturedWoundedCount = 0,
                    DiagnosticCodes = new[] { PartyRosterDiagnosticCodes.RosterCaptureUnavailable }
                },
                PrisonerRoster = prisonerRoster ?? new PrisonerRosterSnapshot
                {
                    CaptureStatus = PrisonerRosterCaptureStatus.Unavailable,
                    Entries = Array.Empty<PrisonerRosterEntry>(),
                    CapturedTotalCount = 0,
                    DiagnosticCodes = new[] { PrisonerRosterDiagnosticCodes.PrisonerCaptureUnavailable }
                },
                WorldContext = schemaVersion >= SnapshotConstants.SchemaVersionV6 ? worldContext : null,
                PartyUpgrades = schemaVersion >= SnapshotConstants.SchemaVersionV8 ? partyUpgrades : null,
                PrisonerRecruitment = schemaVersion >= SnapshotConstants.SchemaVersionV8 ? prisonerRecruitment : null,
                BattleContext = schemaVersion >= SnapshotConstants.SchemaVersionV8 ? battleContext : null
            };
        }

        public static CampaignSnapshot CreateSessionEndedSnapshot(
            string sessionId,
            DateTimeOffset capturedAtUtc,
            string gameState)
        {
            var effectiveState = string.Equals(gameState, SnapshotConstants.GameStateDisconnected, StringComparison.Ordinal)
                ? SnapshotConstants.GameStateDisconnected
                : SnapshotConstants.GameStateMainMenu;

            return new CampaignSnapshot
            {
                SchemaVersion = SnapshotConstants.SupportedSchemaVersion,
                SessionId = NormalizeSessionId(sessionId),
                CapturedAtUtc = capturedAtUtc.ToUniversalTime(),
                Source = SnapshotConstants.SourceGameBridge,
                GameState = effectiveState,
                PlayerName = null,
                ClanName = null,
                Culture = null,
                Gold = null,
                TroopCount = null
            };
        }

        private static string NormalizeSessionId(string sessionId)
        {
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                return Guid.NewGuid().ToString("N").Substring(0, 12);
            }

            var sb = new StringBuilder(Math.Min(sessionId.Length, SnapshotConstants.MaxSessionIdLength));
            for (var i = 0; i < sessionId.Length && sb.Length < SnapshotConstants.MaxSessionIdLength; i++)
            {
                var c = sessionId[i];
                var allowed = (c >= 'a' && c <= 'z') ||
                              (c >= 'A' && c <= 'Z') ||
                              (c >= '0' && c <= '9') ||
                              c == '-' || c == '_' || c == '.';
                if (allowed)
                {
                    sb.Append(c);
                }
            }

            return sb.Length > 0 ? sb.ToString() : Guid.NewGuid().ToString("N").Substring(0, 12);
        }

        private static string NormalizeOptionalText(string value, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            var sb = new StringBuilder(Math.Min(value.Length, maxLength));
            for (var i = 0; i < value.Length && sb.Length < maxLength; i++)
            {
                var c = value[i];
                if (char.IsControl(c))
                {
                    sb.Append(' ');
                }
                else
                {
                    sb.Append(c);
                }
            }

            var cleaned = sb.ToString().Trim();
            if (cleaned.Length == 0)
            {
                return null;
            }

            return cleaned.Length <= maxLength ? cleaned : cleaned.Substring(0, maxLength);
        }

        private static int? NormalizeMetric(int? value, int maxValue)
        {
            if (!value.HasValue || value.Value < 0)
            {
                return null;
            }

            return value.Value > maxValue ? maxValue : value.Value;
        }
    }
}
