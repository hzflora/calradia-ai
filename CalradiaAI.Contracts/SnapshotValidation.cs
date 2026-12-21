using System;
using System.Collections.Generic;

namespace CalradiaAI.Contracts
{
    public static class SnapshotConstants
    {
        public const int SchemaVersionV1 = 1;
        public const int SchemaVersionV2 = 2;
        public const int SchemaVersionV3 = 3;
        public const int SchemaVersionV4 = 4;
        public const int SchemaVersionV5 = 5;
        public const int SchemaVersionV6 = 6;
        public const int SchemaVersionV7 = 7;
        public const int SchemaVersionV8 = 8;

        /// <summary>
        /// Preserved at 1 for backward compatibility with existing GameBridge-4.1 V1 publishers.
        /// </summary>
        public const int SupportedSchemaVersion = SchemaVersionV1;

        /// <summary>
        /// Latest campaign snapshot schema version supported by Contracts and Web ingestion.
        /// </summary>
        public const int LatestSchemaVersion = SchemaVersionV8;

        public static readonly IReadOnlyList<int> SupportedSchemaVersions =
            Array.AsReadOnly(new[]
            {
                SchemaVersionV1,
                SchemaVersionV2,
                SchemaVersionV3,
                SchemaVersionV4,
                SchemaVersionV5,
                SchemaVersionV6,
                SchemaVersionV7,
                SchemaVersionV8
            });

        /// <summary>
        /// Maximum UTF-8 JSON payload size for V1 snapshots (16 KiB).
        /// </summary>
        public const int MaxPayloadBytes = 16 * 1024;

        /// <summary>
        /// Maximum UTF-8 JSON payload size for V2 snapshots carrying detailed party rosters (64 KiB).
        /// Covers up to 256 max-length roster entries (~46.6 KiB) + envelope + 16 diagnostics (~1.8 KiB) with safety margin.
        /// </summary>
        public const int MaxV2PayloadBytes = 64 * 1024;

        /// <summary>
        /// Maximum UTF-8 JSON payload size for V3 snapshots carrying both regular member and prisoner rosters (128 KiB).
        /// Covers worst-case V2 (~47.0 KiB) + worst-case 256 max-length prisoner entries + 16 diagnostics (~42.7 KiB) = ~89.7 KiB with >38 KiB safety margin.
        /// </summary>
        public const int MaxV3PayloadBytes = 128 * 1024;

        /// <summary>
        /// Maximum UTF-8 JSON payload size for V4 snapshots carrying regular/prisoner rosters plus runtime Hero identity fields (256 KiB).
        /// Covers worst-case bounded V4 dual rosters including runtimeDisplayName fields with safety margin while keeping V1/V2/V3 caps unchanged.
        /// </summary>
        public const int MaxV4PayloadBytes = 256 * 1024;

        /// <summary>
        /// Maximum UTF-8 JSON payload size for V5 snapshots carrying runtime Hero identity and runtimeCultureId fields (384 KiB).
        /// Covers worst-case bounded V5 dual rosters (~313 KiB) with >70 KiB safety margin while keeping V1/V2/V3/V4 caps unchanged.
        /// </summary>
        public const int MaxV5PayloadBytes = 384 * 1024;

        /// <summary>
        /// Maximum UTF-8 JSON payload size for V6 snapshots carrying V5 dual rosters plus live world/settlement intelligence (512 KiB).
        /// Covers ~120 fortified Calradia settlements (~35-60 KiB) alongside full V5 rosters while keeping V1-V5 caps unchanged.
        /// </summary>
        public const int MaxV6PayloadBytes = 512 * 1024;

        /// <summary>
        /// Maximum UTF-8 JSON payload size for V7 snapshots carrying V6 world/settlement intelligence plus live kingdom
        /// military, territorial, and diplomatic registries (768 KiB). Preserves V1-V6 payload limits unchanged.
        /// </summary>
        public const int MaxV7PayloadBytes = 768 * 1024;

        /// <summary>
        /// Maximum UTF-8 JSON payload size for V8 snapshots carrying V7 telemetry plus party upgrade eligibility,
        /// prisoner recruitment readiness, and active battle telemetry (1 MiB). Preserves V1-V7 payload limits unchanged.
        /// </summary>
        public const int MaxV8PayloadBytes = 1024 * 1024;

        public const int MaxUpgradeEntries = 256;
        public const int MaxUpgradeTargetsPerTroop = 8;
        public const int MaxPrisonerRecruitmentEntries = 256;
        public const int MaxBattleFormationsPerSide = 16;
        public const int MaxBattleDiagnosticCodes = 16;

        public const int MaxSettlementEntries = 256;
        public const int MaxKingdomEntries = 64;
        public const int MaxKingdomArmiesPerKingdom = 24;
        public const int MaxKingdomSettlementSample = 10;
        public const int MaxKingdomRelationEntries = 64;
        public const int MaxKingdomMissingFields = 16;
        public const int MaxWorldContextDiagnosticCodes = 16;
        public const int MaxSettlementIdLength = 128;
        public const int MaxSettlementNameLength = 128;
        public const int MaxKingdomIdLength = 128;
        public const int MaxKingdomNameLength = 128;
        public const int MaxFactionNameLength = 128;
        public const int MaxWallLevel = 10;

        public const int MaxSessionIdLength = 64;
        public const int MaxNameLength = 80;
        public const int MaxCultureLength = 64;
        // Bannerlord Hero.Gold is System.Int32; allow the full non-negative Int32 range without artificial capping.
        public const int MaxGold = int.MaxValue;
        public const int MaxTroopCount = 100_000;
        public const int MaxPrisonerCount = 100_000;

        public const int MaxRosterEntries = 256;
        public const int MaxPrisonerRosterEntries = 256;
        public const int MaxTroopStringIdLength = 128;
        public const int MaxRuntimeDisplayNameLength = 256;
        public const int MaxRuntimeCultureIdLength = 128;
        public const int MaxRosterDiagnosticCodes = 16;
        public const int MaxPrisonerDiagnosticCodes = 16;
        public const int MaxDiagnosticCodeLength = 64;

        public const string SourceDemo = "demo";
        public const string SourceGameBridge = "gameBridge";

        public const string GameStateCampaign = "campaign";
        public const string GameStateSandbox = "sandbox";
        public const string GameStateLoading = "loading";
        public const string GameStateMainMenu = "mainMenu";
        public const string GameStateDisconnected = "disconnected";

        public static readonly DateTimeOffset MinimumValidTimestampUtc =
            new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public static readonly TimeSpan MaxFutureClockSkew = TimeSpan.FromMinutes(2);
        public static readonly TimeSpan MaxPastTimestampAge = TimeSpan.FromHours(24);

        public static bool IsSupportedSchemaVersion(int schemaVersion) =>
            schemaVersion == SchemaVersionV1 ||
            schemaVersion == SchemaVersionV2 ||
            schemaVersion == SchemaVersionV3 ||
            schemaVersion == SchemaVersionV4 ||
            schemaVersion == SchemaVersionV5 ||
            schemaVersion == SchemaVersionV6 ||
            schemaVersion == SchemaVersionV7 ||
            schemaVersion == SchemaVersionV8;

        public static int GetMaxPayloadBytesForVersion(int schemaVersion)
        {
            if (schemaVersion == SchemaVersionV8)
            {
                return MaxV8PayloadBytes;
            }

            if (schemaVersion == SchemaVersionV7)
            {
                return MaxV7PayloadBytes;
            }

            if (schemaVersion == SchemaVersionV6)
            {
                return MaxV6PayloadBytes;
            }

            if (schemaVersion == SchemaVersionV5)
            {
                return MaxV5PayloadBytes;
            }

            if (schemaVersion == SchemaVersionV4)
            {
                return MaxV4PayloadBytes;
            }

            if (schemaVersion == SchemaVersionV3)
            {
                return MaxV3PayloadBytes;
            }

            if (schemaVersion == SchemaVersionV2)
            {
                return MaxV2PayloadBytes;
            }

            return MaxPayloadBytes;
        }

        public static bool IsValidSource(string? source) =>
            string.Equals(source, SourceDemo, StringComparison.Ordinal) ||
            string.Equals(source, SourceGameBridge, StringComparison.Ordinal);

        public static bool IsValidGameState(string? gameState) =>
            string.Equals(gameState, GameStateCampaign, StringComparison.Ordinal) ||
            string.Equals(gameState, GameStateSandbox, StringComparison.Ordinal) ||
            string.Equals(gameState, GameStateLoading, StringComparison.Ordinal) ||
            string.Equals(gameState, GameStateMainMenu, StringComparison.Ordinal) ||
            string.Equals(gameState, GameStateDisconnected, StringComparison.Ordinal);

        public static bool IsActiveSessionState(string? gameState) =>
            string.Equals(gameState, GameStateCampaign, StringComparison.Ordinal) ||
            string.Equals(gameState, GameStateSandbox, StringComparison.Ordinal) ||
            string.Equals(gameState, GameStateLoading, StringComparison.Ordinal);
    }

    public sealed class SnapshotValidationResult
    {
        public bool IsValid => Errors.Count == 0;
        public IReadOnlyList<string> Errors { get; }

        public SnapshotValidationResult(IReadOnlyList<string> errors)
        {
            Errors = errors;
        }
    }

    public static class SnapshotValidator
    {
        public static SnapshotValidationResult Validate(CampaignSnapshot? snapshot, DateTimeOffset utcNow)
        {
            var errors = new List<string>();
            if (snapshot is null)
            {
                errors.Add("Snapshot payload cannot be null.");
                return new SnapshotValidationResult(errors);
            }

            if (!SnapshotConstants.IsSupportedSchemaVersion(snapshot.SchemaVersion))
            {
                errors.Add(
                    $"Unsupported schemaVersion value: {snapshot.SchemaVersion}. Supported versions: {SnapshotConstants.SchemaVersionV1}, {SnapshotConstants.SchemaVersionV2}, {SnapshotConstants.SchemaVersionV3}, {SnapshotConstants.SchemaVersionV4}, {SnapshotConstants.SchemaVersionV5}, {SnapshotConstants.SchemaVersionV6}, {SnapshotConstants.SchemaVersionV7}, {SnapshotConstants.SchemaVersionV8}.");
            }

            ValidateSessionId(snapshot.SessionId, errors);
            ValidateTimestamp(snapshot.CapturedAtUtc, utcNow, errors);

            if (!SnapshotConstants.IsValidSource(snapshot.Source))
            {
                errors.Add("source must be 'demo' or 'gameBridge'.");
            }

            if (!SnapshotConstants.IsValidGameState(snapshot.GameState))
            {
                errors.Add("gameState is not a valid game state value.");
            }

            ValidateOptionalText(snapshot.PlayerName, "playerName", SnapshotConstants.MaxNameLength, errors);
            ValidateOptionalText(snapshot.ClanName, "clanName", SnapshotConstants.MaxNameLength, errors);
            ValidateOptionalText(snapshot.Culture, "culture", SnapshotConstants.MaxCultureLength, errors);

            if (snapshot.Gold.HasValue && (snapshot.Gold.Value < 0 || snapshot.Gold.Value > SnapshotConstants.MaxGold))
            {
                errors.Add($"gold must be between 0 and {SnapshotConstants.MaxGold}.");
            }

            if (snapshot.TroopCount.HasValue && (snapshot.TroopCount.Value < 0 || snapshot.TroopCount.Value > SnapshotConstants.MaxTroopCount))
            {
                errors.Add($"troopCount must be between 0 and {SnapshotConstants.MaxTroopCount}.");
            }

            if (snapshot.SchemaVersion == SnapshotConstants.SchemaVersionV1)
            {
                if (snapshot.Roster is not null)
                {
                    errors.Add("schemaVersion 1 snapshots must not include a roster payload.");
                }

                if (snapshot.PrisonerRoster is not null)
                {
                    errors.Add("schemaVersion 1 snapshots must not include a prisonerRoster payload.");
                }

                if (snapshot.WorldContext is not null)
                {
                    errors.Add("schemaVersion 1 snapshots must not include a worldContext payload.");
                }
            }
            else if (snapshot.SchemaVersion == SnapshotConstants.SchemaVersionV2)
            {
                ValidateRoster(snapshot, errors);

                if (snapshot.PrisonerRoster is not null)
                {
                    errors.Add("schemaVersion 2 snapshots must not include a prisonerRoster payload.");
                }

                if (snapshot.WorldContext is not null)
                {
                    errors.Add("schemaVersion 2 snapshots must not include a worldContext payload.");
                }
            }
            else if (snapshot.SchemaVersion == SnapshotConstants.SchemaVersionV3 ||
                     snapshot.SchemaVersion == SnapshotConstants.SchemaVersionV4 ||
                     snapshot.SchemaVersion == SnapshotConstants.SchemaVersionV5)
            {
                ValidateRoster(snapshot, errors);
                ValidatePrisonerRoster(snapshot.PrisonerRoster, snapshot.SchemaVersion, errors);

                if (snapshot.WorldContext is not null)
                {
                    errors.Add($"schemaVersion {snapshot.SchemaVersion} snapshots must not include a worldContext payload.");
                }
            }
            else if (snapshot.SchemaVersion == SnapshotConstants.SchemaVersionV6 ||
                     snapshot.SchemaVersion == SnapshotConstants.SchemaVersionV7)
            {
                ValidateRoster(snapshot, errors);
                ValidatePrisonerRoster(snapshot.PrisonerRoster, snapshot.SchemaVersion, errors);
                ValidateWorldContext(snapshot.WorldContext, snapshot.SchemaVersion, errors);
                ValidateNoV8Payloads(snapshot, errors);
            }
            else if (snapshot.SchemaVersion == SnapshotConstants.SchemaVersionV8)
            {
                ValidateRoster(snapshot, errors);
                ValidatePrisonerRoster(snapshot.PrisonerRoster, snapshot.SchemaVersion, errors);
                ValidateWorldContext(snapshot.WorldContext, snapshot.SchemaVersion, errors);
                ValidatePartyUpgrades(snapshot.PartyUpgrades, errors);
                ValidatePrisonerRecruitment(snapshot.PrisonerRecruitment, errors);
                ValidateBattleContext(snapshot.BattleContext, utcNow, errors);
            }

            if (snapshot.SchemaVersion < SnapshotConstants.SchemaVersionV6 &&
                SnapshotConstants.IsSupportedSchemaVersion(snapshot.SchemaVersion))
            {
                ValidateNoV8Payloads(snapshot, errors);
            }

            return new SnapshotValidationResult(errors);
        }

        private static void ValidateRoster(CampaignSnapshot snapshot, List<string> errors)
        {
            var roster = snapshot.Roster;
            if (roster is null)
            {
                errors.Add($"schemaVersion {snapshot.SchemaVersion} snapshots require a roster object.");
                return;
            }

            if (!PartyRosterCaptureStatuses.IsDefined(roster.CaptureStatus))
            {
                errors.Add($"roster.captureStatus has an invalid value: {(int)roster.CaptureStatus}.");
            }

            if (roster.CapturedTotalCount < 0 || roster.CapturedTotalCount > SnapshotConstants.MaxTroopCount)
            {
                errors.Add($"roster.capturedTotalCount must be between 0 and {SnapshotConstants.MaxTroopCount}.");
            }

            if (roster.CapturedWoundedCount < 0 || roster.CapturedWoundedCount > SnapshotConstants.MaxTroopCount)
            {
                errors.Add($"roster.capturedWoundedCount must be between 0 and {SnapshotConstants.MaxTroopCount}.");
            }
            else if (roster.CapturedWoundedCount > roster.CapturedTotalCount)
            {
                errors.Add("roster.capturedWoundedCount cannot exceed roster.capturedTotalCount.");
            }

            ValidateDiagnosticCodes(roster.DiagnosticCodes, errors);

            var entries = roster.Entries;
            if (entries is null)
            {
                errors.Add("roster.entries cannot be null.");
                return;
            }

            if (entries.Count > SnapshotConstants.MaxRosterEntries)
            {
                errors.Add($"roster.entries cannot contain more than {SnapshotConstants.MaxRosterEntries} entries.");
                return;
            }

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var sumCount = 0;
            var sumWounded = 0;
            var overflowDetected = false;

            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry is null)
                {
                    errors.Add($"roster.entries[{i}] cannot be null.");
                    continue;
                }

                ValidateTroopStringId(entry.TroopStringId, i, seenIds, errors);

                if (entry.Count <= 0 || entry.Count > SnapshotConstants.MaxTroopCount)
                {
                    errors.Add($"roster.entries[{i}].count must be between 1 and {SnapshotConstants.MaxTroopCount}.");
                }

                if (entry.WoundedCount < 0 || entry.WoundedCount > SnapshotConstants.MaxTroopCount)
                {
                    errors.Add($"roster.entries[{i}].woundedCount must be between 0 and {SnapshotConstants.MaxTroopCount}.");
                }
                else if (entry.Count > 0 && entry.WoundedCount > entry.Count)
                {
                    errors.Add($"roster.entries[{i}].woundedCount ({entry.WoundedCount}) cannot exceed count ({entry.Count}).");
                }

                ValidateRuntimeHeroIdentity(
                    entry.IsHero,
                    entry.RuntimeDisplayName,
                    entry.RuntimeCultureId,
                    $"roster.entries[{i}]",
                    snapshot.SchemaVersion,
                    errors);

                if (entry.Count > 0 && !overflowDetected)
                {
                    try
                    {
                        sumCount = checked(sumCount + entry.Count);
                    }
                    catch (OverflowException)
                    {
                        overflowDetected = true;
                        errors.Add("Sum of roster entry counts overflowed Int32.");
                    }
                }

                if (entry.WoundedCount > 0 && !overflowDetected)
                {
                    try
                    {
                        sumWounded = checked(sumWounded + entry.WoundedCount);
                    }
                    catch (OverflowException)
                    {
                        overflowDetected = true;
                        errors.Add("Sum of roster entry wounded counts overflowed Int32.");
                    }
                }
            }

            if (!overflowDetected)
            {
                if (sumCount > SnapshotConstants.MaxTroopCount)
                {
                    errors.Add($"Sum of roster entry counts ({sumCount}) exceeds maximum allowed troop count ({SnapshotConstants.MaxTroopCount}).");
                }

                if (roster.CapturedTotalCount != sumCount)
                {
                    errors.Add($"roster.capturedTotalCount ({roster.CapturedTotalCount}) must equal the sum of entry counts ({sumCount}).");
                }

                if (roster.CapturedWoundedCount != sumWounded)
                {
                    errors.Add($"roster.capturedWoundedCount ({roster.CapturedWoundedCount}) must equal the sum of entry wounded counts ({sumWounded}).");
                }
            }

            var diagnosticCount = roster.DiagnosticCodes?.Count ?? 0;

            if (roster.CaptureStatus == PartyRosterCaptureStatus.Complete)
            {
                if (!snapshot.TroopCount.HasValue)
                {
                    errors.Add("A Complete roster requires parent snapshot troopCount to be non-null.");
                }
                else if (roster.CapturedTotalCount != snapshot.TroopCount.Value)
                {
                    errors.Add($"For Complete captureStatus, roster.capturedTotalCount ({roster.CapturedTotalCount}) must equal snapshot.troopCount ({snapshot.TroopCount.Value}).");
                }
            }
            else if (roster.CaptureStatus == PartyRosterCaptureStatus.Partial)
            {
                if (diagnosticCount == 0)
                {
                    errors.Add("A Partial roster must include at least one diagnosticCode explaining why capture is partial.");
                }

                if (!snapshot.TroopCount.HasValue)
                {
                    errors.Add("A Partial roster requires parent snapshot troopCount to be non-null.");
                }
                else if (roster.CapturedTotalCount > snapshot.TroopCount.Value)
                {
                    errors.Add($"For Partial captureStatus, roster.capturedTotalCount ({roster.CapturedTotalCount}) cannot exceed snapshot.troopCount ({snapshot.TroopCount.Value}).");
                }
            }
            else if (roster.CaptureStatus == PartyRosterCaptureStatus.Unavailable)
            {
                if (entries.Count != 0)
                {
                    errors.Add("An Unavailable roster must have empty entries.");
                }

                if (roster.CapturedTotalCount != 0)
                {
                    errors.Add("An Unavailable roster must have capturedTotalCount equal to 0.");
                }

                if (roster.CapturedWoundedCount != 0)
                {
                    errors.Add("An Unavailable roster must have capturedWoundedCount equal to 0.");
                }

                if (diagnosticCount == 0)
                {
                    errors.Add("An Unavailable roster must include at least one diagnosticCode explaining why capture is unavailable.");
                }
            }
        }

        private static void ValidatePrisonerRoster(PrisonerRosterSnapshot? prisonerRoster, int schemaVersion, List<string> errors)
        {
            if (prisonerRoster is null)
            {
                errors.Add($"schemaVersion {schemaVersion} snapshots require a prisonerRoster object.");
                return;
            }

            if (!PrisonerRosterCaptureStatuses.IsDefined(prisonerRoster.CaptureStatus))
            {
                errors.Add($"prisonerRoster.captureStatus has an invalid value: {(int)prisonerRoster.CaptureStatus}.");
            }

            if (prisonerRoster.CapturedTotalCount < 0 || prisonerRoster.CapturedTotalCount > SnapshotConstants.MaxPrisonerCount)
            {
                errors.Add($"prisonerRoster.capturedTotalCount must be between 0 and {SnapshotConstants.MaxPrisonerCount}.");
            }

            ValidateDiagnosticCodes(
                prisonerRoster.DiagnosticCodes,
                "prisonerRoster.diagnosticCodes",
                SnapshotConstants.MaxPrisonerDiagnosticCodes,
                errors);

            var entries = prisonerRoster.Entries;
            if (entries is null)
            {
                errors.Add("prisonerRoster.entries cannot be null.");
                return;
            }

            if (entries.Count > SnapshotConstants.MaxPrisonerRosterEntries)
            {
                errors.Add($"prisonerRoster.entries cannot contain more than {SnapshotConstants.MaxPrisonerRosterEntries} entries.");
                return;
            }

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var sumCount = 0;
            var overflowDetected = false;

            for (var i = 0; i < entries.Count; i++)
            {
                var entry = entries[i];
                if (entry is null)
                {
                    errors.Add($"prisonerRoster.entries[{i}] cannot be null.");
                    continue;
                }

                ValidateTroopStringId(entry.TroopStringId, $"prisonerRoster.entries[{i}]", seenIds, errors);

                if (entry.Count <= 0 || entry.Count > SnapshotConstants.MaxPrisonerCount)
                {
                    errors.Add($"prisonerRoster.entries[{i}].count must be between 1 and {SnapshotConstants.MaxPrisonerCount}.");
                }

                ValidateRuntimeHeroIdentity(
                    entry.IsHero,
                    entry.RuntimeDisplayName,
                    entry.RuntimeCultureId,
                    $"prisonerRoster.entries[{i}]",
                    schemaVersion,
                    errors);

                if (entry.Count > 0 && !overflowDetected)
                {
                    try
                    {
                        sumCount = checked(sumCount + entry.Count);
                    }
                    catch (OverflowException)
                    {
                        overflowDetected = true;
                        errors.Add("Sum of prisonerRoster entry counts overflowed Int32.");
                    }
                }
            }

            if (!overflowDetected)
            {
                if (sumCount > SnapshotConstants.MaxPrisonerCount)
                {
                    errors.Add($"Sum of prisonerRoster entry counts ({sumCount}) exceeds maximum allowed prisoner count ({SnapshotConstants.MaxPrisonerCount}).");
                }

                if (prisonerRoster.CapturedTotalCount != sumCount)
                {
                    errors.Add($"prisonerRoster.capturedTotalCount ({prisonerRoster.CapturedTotalCount}) must equal the sum of prisoner entry counts ({sumCount}).");
                }
            }

            var diagnosticCount = prisonerRoster.DiagnosticCodes?.Count ?? 0;

            if (prisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Partial)
            {
                if (diagnosticCount == 0)
                {
                    errors.Add("A Partial prisonerRoster must include at least one diagnosticCode explaining why capture is partial.");
                }
            }
            else if (prisonerRoster.CaptureStatus == PrisonerRosterCaptureStatus.Unavailable)
            {
                if (entries.Count != 0)
                {
                    errors.Add("An Unavailable prisonerRoster must have empty entries.");
                }

                if (prisonerRoster.CapturedTotalCount != 0)
                {
                    errors.Add("An Unavailable prisonerRoster must have capturedTotalCount equal to 0.");
                }

                if (diagnosticCount == 0)
                {
                    errors.Add("An Unavailable prisonerRoster must include at least one diagnosticCode explaining why capture is unavailable.");
                }
            }
        }

        private static void ValidateRuntimeHeroIdentity(
            bool isHero,
            string? runtimeDisplayName,
            string? runtimeCultureId,
            string entryPath,
            int schemaVersion,
            List<string> errors)
        {
            if (schemaVersion < SnapshotConstants.SchemaVersionV4)
            {
                if (isHero)
                {
                    errors.Add($"{entryPath}.isHero is only supported starting in schemaVersion {SnapshotConstants.SchemaVersionV4}.");
                }

                if (runtimeDisplayName is not null)
                {
                    errors.Add($"{entryPath}.runtimeDisplayName is only supported starting in schemaVersion {SnapshotConstants.SchemaVersionV4}.");
                }

                if (runtimeCultureId is not null)
                {
                    errors.Add($"{entryPath}.runtimeCultureId is only supported starting in schemaVersion {SnapshotConstants.SchemaVersionV5}.");
                }

                return;
            }

            if (schemaVersion < SnapshotConstants.SchemaVersionV5 && runtimeCultureId is not null)
            {
                errors.Add($"{entryPath}.runtimeCultureId is only supported starting in schemaVersion {SnapshotConstants.SchemaVersionV5}.");
            }

            if (!isHero)
            {
                if (runtimeDisplayName is not null)
                {
                    errors.Add($"{entryPath}.runtimeDisplayName must be null when isHero is false.");
                }

                if (runtimeCultureId is not null)
                {
                    errors.Add($"{entryPath}.runtimeCultureId must be null when isHero is false.");
                }

                return;
            }

            if (runtimeDisplayName is not null)
            {
                if (string.IsNullOrWhiteSpace(runtimeDisplayName))
                {
                    errors.Add($"{entryPath}.runtimeDisplayName cannot be empty or whitespace; send null when unavailable.");
                }
                else if (runtimeDisplayName.Length > SnapshotConstants.MaxRuntimeDisplayNameLength)
                {
                    errors.Add($"{entryPath}.runtimeDisplayName cannot exceed {SnapshotConstants.MaxRuntimeDisplayNameLength} characters.");
                }
                else
                {
                    for (var i = 0; i < runtimeDisplayName.Length; i++)
                    {
                        if (char.IsControl(runtimeDisplayName[i]))
                        {
                            errors.Add($"{entryPath}.runtimeDisplayName cannot contain control characters.");
                            break;
                        }
                    }
                }
            }

            if (schemaVersion >= SnapshotConstants.SchemaVersionV5 && runtimeCultureId is not null)
            {
                if (string.IsNullOrWhiteSpace(runtimeCultureId))
                {
                    errors.Add($"{entryPath}.runtimeCultureId cannot be empty or whitespace; send null when unavailable.");
                }
                else if (runtimeCultureId.Length > SnapshotConstants.MaxRuntimeCultureIdLength)
                {
                    errors.Add($"{entryPath}.runtimeCultureId cannot exceed {SnapshotConstants.MaxRuntimeCultureIdLength} characters.");
                }
                else
                {
                    for (var i = 0; i < runtimeCultureId.Length; i++)
                    {
                        var c = runtimeCultureId[i];
                        var allowed = (c >= 'a' && c <= 'z') ||
                                      (c >= 'A' && c <= 'Z') ||
                                      (c >= '0' && c <= '9') ||
                                      c == '_' || c == '-' || c == '.';
                        if (!allowed)
                        {
                            errors.Add($"{entryPath}.runtimeCultureId contains invalid character '{c}'. Only ASCII letters, digits, '_', '-', and '.' are permitted.");
                            break;
                        }
                    }
                }
            }
        }

        private static void ValidateTroopStringId(
            string? troopStringId,
            int index,
            HashSet<string> seenIds,
            List<string> errors) =>
            ValidateTroopStringId(troopStringId, $"roster.entries[{index}]", seenIds, errors);

        private static void ValidateTroopStringId(
            string? troopStringId,
            string entryPath,
            HashSet<string> seenIds,
            List<string> errors)
        {
            if (string.IsNullOrWhiteSpace(troopStringId))
            {
                errors.Add($"{entryPath}.troopStringId is required and cannot be empty or whitespace.");
                return;
            }

            if (troopStringId!.Length > SnapshotConstants.MaxTroopStringIdLength)
            {
                errors.Add($"{entryPath}.troopStringId cannot exceed {SnapshotConstants.MaxTroopStringIdLength} characters.");
                return;
            }

            for (var i = 0; i < troopStringId.Length; i++)
            {
                var c = troopStringId[i];
                var allowed = (c >= 'a' && c <= 'z') ||
                              (c >= 'A' && c <= 'Z') ||
                              (c >= '0' && c <= '9') ||
                              c == '_' || c == '-' || c == '.';
                if (!allowed)
                {
                    errors.Add($"{entryPath}.troopStringId contains invalid character '{c}'. Only ASCII letters, digits, '_', '-', and '.' are permitted.");
                    return;
                }
            }

            if (!seenIds.Add(troopStringId))
            {
                errors.Add($"Duplicate troopStringId '{troopStringId}' in {entryPath}.");
            }
        }

        private static void ValidateDiagnosticCodes(IReadOnlyList<string>? codes, List<string> errors) =>
            ValidateDiagnosticCodes(codes, "roster.diagnosticCodes", SnapshotConstants.MaxRosterDiagnosticCodes, errors);

        private static void ValidateDiagnosticCodes(
            IReadOnlyList<string>? codes,
            string fieldPath,
            int maxCodes,
            List<string> errors)
        {
            if (codes is null)
            {
                errors.Add($"{fieldPath} cannot be null.");
                return;
            }

            if (codes.Count > maxCodes)
            {
                errors.Add($"{fieldPath} cannot contain more than {maxCodes} codes.");
                return;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < codes.Count; i++)
            {
                var code = codes[i];
                if (string.IsNullOrWhiteSpace(code))
                {
                    errors.Add($"{fieldPath}[{i}] cannot be null or whitespace.");
                    continue;
                }

                if (code.Length > SnapshotConstants.MaxDiagnosticCodeLength)
                {
                    errors.Add($"{fieldPath}[{i}] cannot exceed {SnapshotConstants.MaxDiagnosticCodeLength} characters.");
                    continue;
                }

                var validChars = true;
                for (var j = 0; j < code.Length; j++)
                {
                    var c = code[j];
                    var allowed = (c >= 'a' && c <= 'z') ||
                                  (c >= 'A' && c <= 'Z') ||
                                  (c >= '0' && c <= '9') ||
                                  c == '_' || c == '-';
                    if (!allowed)
                    {
                        validChars = false;
                        break;
                    }
                }

                if (!validChars)
                {
                    errors.Add($"{fieldPath}[{i}] must be a machine-readable identifier containing only ASCII letters, digits, '_' or '-'.");
                    continue;
                }

                if (!seen.Add(code))
                {
                    errors.Add($"Duplicate diagnosticCode '{code}' in {fieldPath}.");
                }
            }
        }

        private static void ValidateSessionId(string? sessionId, List<string> errors)
        {
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                errors.Add("sessionId is required.");
                return;
            }

            if (sessionId!.Length > SnapshotConstants.MaxSessionIdLength)
            {
                errors.Add($"sessionId cannot exceed {SnapshotConstants.MaxSessionIdLength} characters.");
                return;
            }

            for (var i = 0; i < sessionId.Length; i++)
            {
                var c = sessionId[i];
                var allowed = (c >= 'a' && c <= 'z') ||
                              (c >= 'A' && c <= 'Z') ||
                              (c >= '0' && c <= '9') ||
                              c == '-' || c == '_' || c == '.';
                if (!allowed)
                {
                    errors.Add("sessionId may only contain ASCII letters, digits, '-', '_', and '.'.");
                    return;
                }
            }
        }

        private static void ValidateTimestamp(DateTimeOffset capturedAtUtc, DateTimeOffset utcNow, List<string> errors)
        {
            if (capturedAtUtc == default)
            {
                errors.Add("capturedAtUtc is required and must be a valid UTC timestamp.");
                return;
            }

            if (capturedAtUtc < SnapshotConstants.MinimumValidTimestampUtc)
            {
                errors.Add("capturedAtUtc cannot precede the minimum valid timestamp.");
                return;
            }

            if (capturedAtUtc > utcNow.Add(SnapshotConstants.MaxFutureClockSkew))
            {
                errors.Add("capturedAtUtc cannot be in the future.");
                return;
            }

            if (utcNow - capturedAtUtc > SnapshotConstants.MaxPastTimestampAge)
            {
                errors.Add("capturedAtUtc is too old (timestamps older than 24 hours are rejected).");
            }
        }

        private static void ValidateWorldContext(WorldContextSnapshot? worldContext, int schemaVersion, List<string> errors)
        {
            if (worldContext is null)
            {
                errors.Add($"schemaVersion {schemaVersion} snapshots require a worldContext object.");
                return;
            }

            if (!WorldContextCaptureStatuses.IsDefined(worldContext.CaptureStatus))
            {
                errors.Add($"worldContext.captureStatus has an invalid value: {(int)worldContext.CaptureStatus}.");
            }

            ValidateOptionalIdentifier(worldContext.PlayerFactionId, "worldContext.playerFactionId", SnapshotConstants.MaxSettlementIdLength, errors);
            ValidateOptionalText(worldContext.PlayerFactionName, "worldContext.playerFactionName", SnapshotConstants.MaxFactionNameLength, errors);
            ValidateOptionalNonNegativeFloat(worldContext.PlayerPartyStrength, "worldContext.playerPartyStrength", errors);
            ValidateOptionalIntRange(worldContext.PlayerHealthyTroopCount, "worldContext.playerHealthyTroopCount", 0, SnapshotConstants.MaxTroopCount, errors);
            ValidateOptionalIdentifier(worldContext.CurrentSettlementId, "worldContext.currentSettlementId", SnapshotConstants.MaxSettlementIdLength, errors);
            ValidateOptionalText(worldContext.CurrentSettlementName, "worldContext.currentSettlementName", SnapshotConstants.MaxSettlementNameLength, errors);

            if (worldContext.AttachedArmy is not null)
            {
                var army = worldContext.AttachedArmy;
                ValidateOptionalText(army.ArmyName, "worldContext.attachedArmy.armyName", SnapshotConstants.MaxFactionNameLength, errors);
                ValidateOptionalText(army.LeaderName, "worldContext.attachedArmy.leaderName", SnapshotConstants.MaxFactionNameLength, errors);
                if (army.PartyCount < 0 || army.PartyCount > 1000)
                {
                    errors.Add("worldContext.attachedArmy.partyCount must be between 0 and 1000.");
                }
                if (army.TotalManCount < 0 || army.TotalManCount > SnapshotConstants.MaxTroopCount)
                {
                    errors.Add($"worldContext.attachedArmy.totalManCount must be between 0 and {SnapshotConstants.MaxTroopCount}.");
                }
                if (army.TotalHealthyMembers < 0 || army.TotalHealthyMembers > army.TotalManCount)
                {
                    errors.Add("worldContext.attachedArmy.totalHealthyMembers must be between 0 and totalManCount.");
                }
                ValidateOptionalNonNegativeFloat(army.TotalStrength, "worldContext.attachedArmy.totalStrength", errors);
            }

            ValidateDiagnosticCodes(
                worldContext.DiagnosticCodes,
                "worldContext.diagnosticCodes",
                SnapshotConstants.MaxWorldContextDiagnosticCodes,
                errors);

            var settlements = worldContext.Settlements;
            if (settlements is null)
            {
                errors.Add("worldContext.settlements cannot be null.");
                return;
            }

            if (settlements.Count > SnapshotConstants.MaxSettlementEntries)
            {
                errors.Add($"worldContext.settlements cannot contain more than {SnapshotConstants.MaxSettlementEntries} entries.");
                return;
            }

            var seenSettlementIds = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < settlements.Count; i++)
            {
                var s = settlements[i];
                if (s is null)
                {
                    errors.Add($"worldContext.settlements[{i}] cannot be null.");
                    continue;
                }

                var prefix = $"worldContext.settlements[{i}]";
                ValidateTroopStringId(s.SettlementId, prefix, seenSettlementIds, errors);

                if (string.IsNullOrWhiteSpace(s.Name) || s.Name.Length > SnapshotConstants.MaxSettlementNameLength)
                {
                    errors.Add($"{prefix}.name is required and cannot exceed {SnapshotConstants.MaxSettlementNameLength} characters.");
                }

                if (!SettlementTypes.IsValid(s.SettlementType))
                {
                    errors.Add($"{prefix}.settlementType must be 'town', 'castle', or 'village'.");
                }

                ValidateOptionalIdentifier(s.CultureId, $"{prefix}.cultureId", SnapshotConstants.MaxRuntimeCultureIdLength, errors);
                ValidateOptionalText(s.OwnerClanName, $"{prefix}.ownerClanName", SnapshotConstants.MaxFactionNameLength, errors);
                ValidateOptionalIdentifier(s.OwnerFactionId, $"{prefix}.ownerFactionId", SnapshotConstants.MaxSettlementIdLength, errors);
                ValidateOptionalText(s.OwnerFactionName, $"{prefix}.ownerFactionName", SnapshotConstants.MaxFactionNameLength, errors);
                ValidateOptionalIntRange(s.GarrisonCount, $"{prefix}.garrisonCount", 0, SnapshotConstants.MaxTroopCount, errors);
                ValidateOptionalIntRange(s.GarrisonWoundedCount, $"{prefix}.garrisonWoundedCount", 0, SnapshotConstants.MaxTroopCount, errors);
                if (s.GarrisonCount.HasValue && s.GarrisonWoundedCount.HasValue && s.GarrisonWoundedCount.Value > s.GarrisonCount.Value)
                {
                    errors.Add($"{prefix}.garrisonWoundedCount cannot exceed garrisonCount.");
                }
                ValidateOptionalNonNegativeFloat(s.GarrisonStrength, $"{prefix}.garrisonStrength", errors);
                ValidateOptionalIntRange(s.MilitiaCount, $"{prefix}.militiaCount", 0, SnapshotConstants.MaxTroopCount, errors);
                ValidateOptionalNonNegativeFloat(s.MilitiaStrength, $"{prefix}.militiaStrength", errors);
                ValidateOptionalIntRange(s.StationedLordPartyCount, $"{prefix}.stationedLordPartyCount", 0, 500, errors);
                ValidateOptionalIntRange(s.StationedLordTroopCount, $"{prefix}.stationedLordTroopCount", 0, SnapshotConstants.MaxTroopCount, errors);
                ValidateOptionalNonNegativeFloat(s.StationedLordStrength, $"{prefix}.stationedLordStrength", errors);
                ValidateOptionalIntRange(s.WallLevel, $"{prefix}.wallLevel", 0, SnapshotConstants.MaxWallLevel, errors);
                ValidateOptionalNonNegativeFloat(s.FoodStocks, $"{prefix}.foodStocks", errors);
                ValidateOptionalIntRange(s.SiegeAttackerCount, $"{prefix}.siegeAttackerCount", 0, SnapshotConstants.MaxTroopCount, errors);
                ValidateOptionalIntRange(s.SiegeDefenderCount, $"{prefix}.siegeDefenderCount", 0, SnapshotConstants.MaxTroopCount, errors);
                ValidateOptionalNonNegativeFloat(s.SiegeAttackerStrength, $"{prefix}.siegeAttackerStrength", errors);
                ValidateOptionalNonNegativeFloat(s.SiegeDefenderStrength, $"{prefix}.siegeDefenderStrength", errors);
                ValidateOptionalIntRange(s.AttackerSiegeEnginesCount, $"{prefix}.attackerSiegeEnginesCount", 0, 32, errors);
                ValidateOptionalIntRange(s.DefenderSiegeEnginesCount, $"{prefix}.defenderSiegeEnginesCount", 0, 32, errors);
            }

            if (worldContext.CaptureStatus == WorldContextCaptureStatus.Unavailable)
            {
                if (settlements.Count != 0)
                {
                    errors.Add("An Unavailable worldContext must have empty settlements.");
                }

                if ((worldContext.DiagnosticCodes?.Count ?? 0) == 0)
                {
                    errors.Add("An Unavailable worldContext must include at least one diagnosticCode.");
                }
            }

            if (schemaVersion < SnapshotConstants.SchemaVersionV7)
            {
                if (worldContext.PlayerKingdomId is not null ||
                    worldContext.PlayerKingdomName is not null ||
                    worldContext.IsPlayerMercenary.HasValue ||
                    worldContext.IsPlayerKingdomRuler.HasValue ||
                    worldContext.PlayerClanStrength.HasValue ||
                    worldContext.KingdomCaptureStatus.HasValue ||
                    worldContext.Kingdoms is not null)
                {
                    errors.Add($"schemaVersion {schemaVersion} worldContext must not include V7 kingdom intelligence fields.");
                }

                return;
            }

            ValidateV7KingdomContext(worldContext, errors);
        }

        private static void ValidateV7KingdomContext(WorldContextSnapshot worldContext, List<string> errors)
        {
            ValidateOptionalIdentifier(worldContext.PlayerKingdomId, "worldContext.playerKingdomId", SnapshotConstants.MaxKingdomIdLength, errors);
            ValidateOptionalText(worldContext.PlayerKingdomName, "worldContext.playerKingdomName", SnapshotConstants.MaxKingdomNameLength, errors);
            ValidateOptionalNonNegativeFloat(worldContext.PlayerClanStrength, "worldContext.playerClanStrength", errors);

            if (worldContext.KingdomCaptureStatus.HasValue &&
                !WorldContextCaptureStatuses.IsDefined(worldContext.KingdomCaptureStatus.Value))
            {
                errors.Add($"worldContext.kingdomCaptureStatus has an invalid value: {(int)worldContext.KingdomCaptureStatus.Value}.");
            }

            var kingdoms = worldContext.Kingdoms;
            if (kingdoms is null)
            {
                if (worldContext.CaptureStatus != WorldContextCaptureStatus.Unavailable)
                {
                    errors.Add("schemaVersion 7 worldContext requires a kingdoms array (use empty array when unavailable).");
                }
                return;
            }

            if (kingdoms.Count > SnapshotConstants.MaxKingdomEntries)
            {
                errors.Add($"worldContext.kingdoms cannot contain more than {SnapshotConstants.MaxKingdomEntries} entries.");
                return;
            }

            if (worldContext.KingdomCaptureStatus == WorldContextCaptureStatus.Unavailable && kingdoms.Count != 0)
            {
                errors.Add("An Unavailable kingdomCaptureStatus must have empty kingdoms.");
            }

            var seenKingdomIds = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < kingdoms.Count; i++)
            {
                var k = kingdoms[i];
                if (k is null)
                {
                    errors.Add($"worldContext.kingdoms[{i}] cannot be null.");
                    continue;
                }

                var prefix = $"worldContext.kingdoms[{i}]";
                ValidateTroopStringId(k.KingdomId, prefix, seenKingdomIds, errors);

                if (string.IsNullOrWhiteSpace(k.Name) || k.Name.Length > SnapshotConstants.MaxKingdomNameLength)
                {
                    errors.Add($"{prefix}.name is required and cannot exceed {SnapshotConstants.MaxKingdomNameLength} characters.");
                }

                ValidateOptionalText(k.InformalName, $"{prefix}.informalName", SnapshotConstants.MaxKingdomNameLength, errors);
                ValidateOptionalIdentifier(k.CultureId, $"{prefix}.cultureId", SnapshotConstants.MaxRuntimeCultureIdLength, errors);
                ValidateOptionalText(k.LeaderName, $"{prefix}.leaderName", SnapshotConstants.MaxFactionNameLength, errors);
                ValidateOptionalText(k.RulingClanName, $"{prefix}.rulingClanName", SnapshotConstants.MaxFactionNameLength, errors);
                ValidateOptionalNonNegativeFloat(k.CurrentTotalStrength, $"{prefix}.currentTotalStrength", errors);
                ValidateOptionalIntRange(k.ClanCount, $"{prefix}.clanCount", 0, 500, errors);
                ValidateOptionalIntRange(k.ActiveLordPartyCount, $"{prefix}.activeLordPartyCount", 0, 1000, errors);
                ValidateOptionalIntRange(k.ActiveLordPartyTroopCount, $"{prefix}.activeLordPartyTroopCount", 0, SnapshotConstants.MaxTroopCount * 10, errors);
                ValidateOptionalIntRange(k.ActiveArmyCount, $"{prefix}.activeArmyCount", 0, 500, errors);
                ValidateOptionalIntRange(k.ActiveArmyTotalTroopCount, $"{prefix}.activeArmyTotalTroopCount", 0, SnapshotConstants.MaxTroopCount * 10, errors);
                ValidateOptionalIntRange(k.ActiveArmyTotalHealthyCount, $"{prefix}.activeArmyTotalHealthyCount", 0, SnapshotConstants.MaxTroopCount * 10, errors);
                if (k.ActiveArmyTotalTroopCount.HasValue && k.ActiveArmyTotalHealthyCount.HasValue &&
                    k.ActiveArmyTotalHealthyCount.Value > k.ActiveArmyTotalTroopCount.Value)
                {
                    errors.Add($"{prefix}.activeArmyTotalHealthyCount cannot exceed activeArmyTotalTroopCount.");
                }
                ValidateOptionalNonNegativeFloat(k.ActiveArmyTotalStrength, $"{prefix}.activeArmyTotalStrength", errors);
                ValidateOptionalIntRange(k.TownCount, $"{prefix}.townCount", 0, 500, errors);
                ValidateOptionalIntRange(k.CastleCount, $"{prefix}.castleCount", 0, 500, errors);
                ValidateOptionalIntRange(k.AtWarWithMinorFactionCount, $"{prefix}.atWarWithMinorFactionCount", 0, 500, errors);

                if (k.Armies is null)
                {
                    errors.Add($"{prefix}.armies cannot be null.");
                }
                else if (k.Armies.Count > SnapshotConstants.MaxKingdomArmiesPerKingdom)
                {
                    errors.Add($"{prefix}.armies cannot exceed {SnapshotConstants.MaxKingdomArmiesPerKingdom} entries.");
                }
                else
                {
                    for (var a = 0; a < k.Armies.Count; a++)
                    {
                        var army = k.Armies[a];
                        if (army is null)
                        {
                            errors.Add($"{prefix}.armies[{a}] cannot be null.");
                            continue;
                        }

                        var ap = $"{prefix}.armies[{a}]";
                        ValidateOptionalText(army.ArmyName, $"{ap}.armyName", SnapshotConstants.MaxFactionNameLength, errors);
                        ValidateOptionalText(army.LeaderName, $"{ap}.leaderName", SnapshotConstants.MaxFactionNameLength, errors);
                        if (army.PartyCount < 0 || army.PartyCount > 1000)
                        {
                            errors.Add($"{ap}.partyCount must be between 0 and 1000.");
                        }
                        if (army.TotalManCount < 0 || army.TotalManCount > SnapshotConstants.MaxTroopCount)
                        {
                            errors.Add($"{ap}.totalManCount must be between 0 and {SnapshotConstants.MaxTroopCount}.");
                        }
                        if (army.TotalHealthyMembers < 0 || army.TotalHealthyMembers > army.TotalManCount)
                        {
                            errors.Add($"{ap}.totalHealthyMembers must be between 0 and totalManCount.");
                        }
                        ValidateOptionalNonNegativeFloat(army.TotalStrength, $"{ap}.totalStrength", errors);
                        ValidateOptionalNonNegativeFloat(army.Cohesion, $"{ap}.cohesion", errors);
                        ValidateOptionalText(army.TargetName, $"{ap}.targetName", SnapshotConstants.MaxSettlementNameLength, errors);
                    }
                }

                ValidateTextList(k.SettlementNamesSample, $"{prefix}.settlementNamesSample", SnapshotConstants.MaxKingdomSettlementSample, SnapshotConstants.MaxSettlementNameLength, errors);
                ValidateIdentifierList(k.AtWarWithKingdomIds, $"{prefix}.atWarWithKingdomIds", SnapshotConstants.MaxKingdomRelationEntries, SnapshotConstants.MaxKingdomIdLength, errors);
                ValidateTextList(k.AtWarWithKingdomNames, $"{prefix}.atWarWithKingdomNames", SnapshotConstants.MaxKingdomRelationEntries, SnapshotConstants.MaxKingdomNameLength, errors);
                ValidateIdentifierList(k.AlliedKingdomIds, $"{prefix}.alliedKingdomIds", SnapshotConstants.MaxKingdomRelationEntries, SnapshotConstants.MaxKingdomIdLength, errors);
                ValidateTextList(k.AlliedKingdomNames, $"{prefix}.alliedKingdomNames", SnapshotConstants.MaxKingdomRelationEntries, SnapshotConstants.MaxKingdomNameLength, errors);
                ValidateTextList(k.MissingFields, $"{prefix}.missingFields", SnapshotConstants.MaxKingdomMissingFields, SnapshotConstants.MaxDiagnosticCodeLength, errors);

                if (k.PlayerStance is not null)
                {
                    var sp = $"{prefix}.playerStance";
                    ValidateOptionalIntRange(k.PlayerStance.PlayerSideCasualties, $"{sp}.playerSideCasualties", 0, 10_000_000, errors);
                    ValidateOptionalIntRange(k.PlayerStance.TargetSideCasualties, $"{sp}.targetSideCasualties", 0, 10_000_000, errors);
                    ValidateOptionalIntRange(k.PlayerStance.PlayerSideSuccessfulSieges, $"{sp}.playerSideSuccessfulSieges", 0, 10_000, errors);
                    ValidateOptionalIntRange(k.PlayerStance.TargetSideSuccessfulSieges, $"{sp}.targetSideSuccessfulSieges", 0, 10_000, errors);
                    ValidateOptionalIntRange(k.PlayerStance.DailyTributePaidByPlayer, $"{sp}.dailyTributePaidByPlayer", -10_000_000, 10_000_000, errors);
                }
            }
        }

        private static void ValidateIdentifierList(IReadOnlyList<string>? values, string fieldPath, int maxItems, int maxLength, List<string> errors)
        {
            if (values is null)
            {
                errors.Add($"{fieldPath} cannot be null.");
                return;
            }

            if (values.Count > maxItems)
            {
                errors.Add($"{fieldPath} cannot contain more than {maxItems} items.");
                return;
            }

            for (var i = 0; i < values.Count; i++)
            {
                if (values[i] is null)
                {
                    errors.Add($"{fieldPath}[{i}] cannot be null.");
                    continue;
                }

                ValidateOptionalIdentifier(values[i], $"{fieldPath}[{i}]", maxLength, errors);
            }
        }

        private static void ValidateTextList(IReadOnlyList<string>? values, string fieldPath, int maxItems, int maxLength, List<string> errors)
        {
            if (values is null)
            {
                errors.Add($"{fieldPath} cannot be null.");
                return;
            }

            if (values.Count > maxItems)
            {
                errors.Add($"{fieldPath} cannot contain more than {maxItems} items.");
                return;
            }

            for (var i = 0; i < values.Count; i++)
            {
                if (values[i] is null)
                {
                    errors.Add($"{fieldPath}[{i}] cannot be null.");
                    continue;
                }

                ValidateOptionalText(values[i], $"{fieldPath}[{i}]", maxLength, errors);
            }
        }

        private static void ValidateOptionalIdentifier(string? value, string fieldName, int maxLength, List<string> errors)
        {
            if (value is null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength)
            {
                errors.Add($"{fieldName} cannot be empty or exceed {maxLength} characters.");
                return;
            }

            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                var allowed = (c >= 'a' && c <= 'z') ||
                              (c >= 'A' && c <= 'Z') ||
                              (c >= '0' && c <= '9') ||
                              c == '_' || c == '-' || c == '.';
                if (!allowed)
                {
                    errors.Add($"{fieldName} contains invalid character '{c}'.");
                    return;
                }
            }
        }

        private static void ValidateOptionalIntRange(int? value, string fieldName, int min, int max, List<string> errors)
        {
            if (value.HasValue && (value.Value < min || value.Value > max))
            {
                errors.Add($"{fieldName} must be between {min} and {max}.");
            }
        }

        private static void ValidateOptionalNonNegativeFloat(float? value, string fieldName, List<string> errors)
        {
            if (value.HasValue && (float.IsNaN(value.Value) || float.IsInfinity(value.Value) || value.Value < 0f))
            {
                errors.Add($"{fieldName} must be a finite non-negative number.");
            }
        }

        private static void ValidateOptionalText(string? value, string fieldName, int maxLength, List<string> errors)
        {
            if (value is null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(value))
            {
                errors.Add($"{fieldName} cannot be empty or whitespace; send null when unavailable.");
                return;
            }

            if (value.Length > maxLength)
            {
                errors.Add($"{fieldName} cannot exceed {maxLength} characters.");
                return;
            }

            for (var i = 0; i < value.Length; i++)
            {
                if (char.IsControl(value[i]))
                {
                    errors.Add($"{fieldName} cannot contain control characters.");
                    return;
                }
            }
        }

        private static void ValidateNoV8Payloads(CampaignSnapshot snapshot, List<string> errors)
        {
            if (snapshot.PartyUpgrades is not null)
            {
                errors.Add($"schemaVersion {snapshot.SchemaVersion} snapshots must not include a partyUpgrades payload.");
            }

            if (snapshot.PrisonerRecruitment is not null)
            {
                errors.Add($"schemaVersion {snapshot.SchemaVersion} snapshots must not include a prisonerRecruitment payload.");
            }

            if (snapshot.BattleContext is not null)
            {
                errors.Add($"schemaVersion {snapshot.SchemaVersion} snapshots must not include a battleContext payload.");
            }
        }

        private static void ValidatePartyUpgrades(PartyUpgradeSnapshot? upgrades, List<string> errors)
        {
            if (upgrades is null)
            {
                return;
            }

            if (!WorldContextCaptureStatuses.IsDefined(upgrades.CaptureStatus))
            {
                errors.Add($"partyUpgrades.captureStatus has an invalid value: {(int)upgrades.CaptureStatus}.");
            }

            ValidateOptionalIntRange(upgrades.PlayerGold, "partyUpgrades.playerGold", 0, SnapshotConstants.MaxGold, errors);
            if (upgrades.TotalUpgradeReadyCount < 0 || upgrades.TotalUpgradeReadyCount > SnapshotConstants.MaxTroopCount)
            {
                errors.Add($"partyUpgrades.totalUpgradeReadyCount must be between 0 and {SnapshotConstants.MaxTroopCount}.");
            }

            ValidateDiagnosticCodes(upgrades.DiagnosticCodes, "partyUpgrades.diagnosticCodes", SnapshotConstants.MaxRosterDiagnosticCodes, errors);

            if (upgrades.Entries is null)
            {
                errors.Add("partyUpgrades.entries cannot be null.");
                return;
            }

            if (upgrades.Entries.Count > SnapshotConstants.MaxUpgradeEntries)
            {
                errors.Add($"partyUpgrades.entries cannot contain more than {SnapshotConstants.MaxUpgradeEntries} entries.");
                return;
            }

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < upgrades.Entries.Count; i++)
            {
                var e = upgrades.Entries[i];
                if (e is null)
                {
                    errors.Add($"partyUpgrades.entries[{i}] cannot be null.");
                    continue;
                }

                var ep = $"partyUpgrades.entries[{i}]";
                ValidateTroopStringId(e.TroopStringId, ep, seenIds, errors);
                if (e.Count <= 0 || e.Count > SnapshotConstants.MaxTroopCount)
                {
                    errors.Add($"{ep}.count must be between 1 and {SnapshotConstants.MaxTroopCount}.");
                }
                if (e.WoundedCount < 0 || e.WoundedCount > e.Count)
                {
                    errors.Add($"{ep}.woundedCount must be between 0 and count.");
                }
                ValidateOptionalIntRange(e.CurrentXp, $"{ep}.currentXp", 0, int.MaxValue, errors);
                ValidateOptionalIntRange(e.TotalEligibleCount, $"{ep}.totalEligibleCount", 0, e.Count, errors);
                if (!PartyUpgradeEligibilityStates.IsValid(e.EligibilityState))
                {
                    errors.Add($"{ep}.eligibilityState has an invalid value '{e.EligibilityState}'.");
                }

                if (e.Targets is null)
                {
                    errors.Add($"{ep}.targets cannot be null.");
                    continue;
                }

                if (e.Targets.Count > SnapshotConstants.MaxUpgradeTargetsPerTroop)
                {
                    errors.Add($"{ep}.targets cannot exceed {SnapshotConstants.MaxUpgradeTargetsPerTroop} entries.");
                    continue;
                }

                var seenTargets = new HashSet<string>(StringComparer.Ordinal);
                for (var t = 0; t < e.Targets.Count; t++)
                {
                    var tgt = e.Targets[t];
                    if (tgt is null)
                    {
                        errors.Add($"{ep}.targets[{t}] cannot be null.");
                        continue;
                    }

                    var tp = $"{ep}.targets[{t}]";
                    ValidateTroopStringId(tgt.TargetStringId, tp, seenTargets, errors);
                    ValidateOptionalText(tgt.TargetDisplayName, $"{tp}.targetDisplayName", SnapshotConstants.MaxRuntimeDisplayNameLength, errors);
                    ValidateOptionalIntRange(tgt.RequiredXpPerTroop, $"{tp}.requiredXpPerTroop", 0, int.MaxValue, errors);
                    ValidateOptionalIntRange(tgt.RequiredGoldPerTroop, $"{tp}.requiredGoldPerTroop", 0, SnapshotConstants.MaxGold, errors);
                    ValidateOptionalIdentifier(tgt.RequiredItemCategoryId, $"{tp}.requiredItemCategoryId", SnapshotConstants.MaxTroopStringIdLength, errors);
                    ValidateOptionalText(tgt.RequiredItemCategoryName, $"{tp}.requiredItemCategoryName", SnapshotConstants.MaxNameLength, errors);
                    ValidateOptionalIntRange(tgt.AvailableRequiredItemCount, $"{tp}.availableRequiredItemCount", 0, SnapshotConstants.MaxTroopCount, errors);
                    ValidateOptionalText(tgt.RequiredPerkName, $"{tp}.requiredPerkName", SnapshotConstants.MaxNameLength, errors);
                    ValidateOptionalIntRange(tgt.XpReadyCount, $"{tp}.xpReadyCount", 0, e.Count, errors);
                    ValidateOptionalIntRange(tgt.EligibleCount, $"{tp}.eligibleCount", 0, e.Count, errors);
                    if (!PartyUpgradeEligibilityStates.IsValid(tgt.EligibilityState))
                    {
                        errors.Add($"{tp}.eligibilityState has an invalid value '{tgt.EligibilityState}'.");
                    }
                }
            }
        }

        private static void ValidatePrisonerRecruitment(PrisonerRecruitmentSnapshot? recruitment, List<string> errors)
        {
            if (recruitment is null)
            {
                return;
            }

            if (!WorldContextCaptureStatuses.IsDefined(recruitment.CaptureStatus))
            {
                errors.Add($"prisonerRecruitment.captureStatus has an invalid value: {(int)recruitment.CaptureStatus}.");
            }

            if (recruitment.TotalRecruitableNowCount < 0 || recruitment.TotalRecruitableNowCount > SnapshotConstants.MaxPrisonerCount)
            {
                errors.Add($"prisonerRecruitment.totalRecruitableNowCount must be between 0 and {SnapshotConstants.MaxPrisonerCount}.");
            }

            ValidateDiagnosticCodes(recruitment.DiagnosticCodes, "prisonerRecruitment.diagnosticCodes", SnapshotConstants.MaxPrisonerDiagnosticCodes, errors);

            if (recruitment.Entries is null)
            {
                errors.Add("prisonerRecruitment.entries cannot be null.");
                return;
            }

            if (recruitment.Entries.Count > SnapshotConstants.MaxPrisonerRecruitmentEntries)
            {
                errors.Add($"prisonerRecruitment.entries cannot contain more than {SnapshotConstants.MaxPrisonerRecruitmentEntries} entries.");
                return;
            }

            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < recruitment.Entries.Count; i++)
            {
                var e = recruitment.Entries[i];
                if (e is null)
                {
                    errors.Add($"prisonerRecruitment.entries[{i}] cannot be null.");
                    continue;
                }

                var ep = $"prisonerRecruitment.entries[{i}]";
                ValidateTroopStringId(e.TroopStringId, ep, seenIds, errors);
                if (e.Count <= 0 || e.Count > SnapshotConstants.MaxPrisonerCount)
                {
                    errors.Add($"{ep}.count must be between 1 and {SnapshotConstants.MaxPrisonerCount}.");
                }

                ValidateRuntimeHeroIdentity(e.IsHero, e.RuntimeDisplayName, e.RuntimeCultureId, ep, SnapshotConstants.SchemaVersionV8, errors);

                if (!PrisonerRecruitmentStates.IsValid(e.RecruitmentState))
                {
                    errors.Add($"{ep}.recruitmentState has an invalid value '{e.RecruitmentState}'.");
                }

                ValidateOptionalIntRange(e.RecruitableNowCount, $"{ep}.recruitableNowCount", 0, e.Count, errors);
                ValidateOptionalIntRange(e.CurrentConformity, $"{ep}.currentConformity", 0, int.MaxValue, errors);
                ValidateOptionalIntRange(e.ConformityNeededPerPrisoner, $"{ep}.conformityNeededPerPrisoner", 0, int.MaxValue, errors);
                ValidateOptionalNonNegativeFloat(e.ConformityGainPerHour, $"{ep}.conformityGainPerHour", errors);
                ValidateOptionalNonNegativeFloat(e.EstimatedHoursToNextRecruitable, $"{ep}.estimatedHoursToNextRecruitable", errors);
                ValidateOptionalIntRange(e.MoraleEffectPerRecruit, $"{ep}.moraleEffectPerRecruit", -1000, 1000, errors);
                ValidateOptionalText(e.RestrictionReason, $"{ep}.restrictionReason", SnapshotConstants.MaxRuntimeDisplayNameLength, errors);
            }
        }

        private static void ValidateBattleContext(LiveBattleSnapshot? battle, DateTimeOffset utcNow, List<string> errors)
        {
            if (battle is null)
            {
                return;
            }

            if (!WorldContextCaptureStatuses.IsDefined(battle.CaptureStatus))
            {
                errors.Add($"battleContext.captureStatus has an invalid value: {(int)battle.CaptureStatus}.");
            }

            ValidateOptionalIdentifier(battle.BattleId, "battleContext.battleId", SnapshotConstants.MaxSettlementIdLength, errors);
            if (battle.CapturedAtUtc != default)
            {
                ValidateTimestamp(battle.CapturedAtUtc, utcNow, errors);
            }

            ValidateOptionalText(battle.MissionMode, "battleContext.missionMode", 64, errors);
            ValidateOptionalText(battle.BattleType, "battleContext.battleType", 64, errors);
            ValidateOptionalText(battle.SceneName, "battleContext.sceneName", 128, errors);
            ValidateOptionalText(battle.TerrainType, "battleContext.terrainType", 64, errors);
            ValidateOptionalText(battle.SettlementName, "battleContext.settlementName", SnapshotConstants.MaxSettlementNameLength, errors);

            if (!BattleSides.IsValid(battle.PlayerSide))
            {
                errors.Add($"battleContext.playerSide has an invalid value '{battle.PlayerSide}'.");
            }

            ValidateOptionalIntRange(battle.BattleSize, "battleContext.battleSize", 0, SnapshotConstants.MaxTroopCount, errors);
            ValidateOptionalNonNegativeFloat(battle.MissionTimeSeconds, "battleContext.missionTimeSeconds", errors);
            ValidateDiagnosticCodes(battle.DiagnosticCodes, "battleContext.diagnosticCodes", SnapshotConstants.MaxBattleDiagnosticCodes, errors);

            ValidateBattleSide(battle.FriendlySide, "battleContext.friendlySide", errors);
            ValidateBattleSide(battle.EnemySide, "battleContext.enemySide", errors);
        }

        private static void ValidateBattleSide(BattleSideSnapshot? side, string prefix, List<string> errors)
        {
            if (side is null)
            {
                return;
            }

            if (!BattleSides.IsValid(side.SideRole))
            {
                errors.Add($"{prefix}.sideRole has an invalid value '{side.SideRole}'.");
            }

            ValidateOptionalText(side.CommanderName, $"{prefix}.commanderName", SnapshotConstants.MaxFactionNameLength, errors);
            ValidateOptionalText(side.FactionName, $"{prefix}.factionName", SnapshotConstants.MaxFactionNameLength, errors);
            ValidateOptionalIntRange(side.ParticipatingPartyCount, $"{prefix}.participatingPartyCount", 0, 1000, errors);
            ValidateOptionalIntRange(side.CampaignStartingHealthyCount, $"{prefix}.campaignStartingHealthyCount", 0, SnapshotConstants.MaxTroopCount, errors);
            ValidateOptionalIntRange(side.CampaignCurrentTroopCount, $"{prefix}.campaignCurrentTroopCount", 0, SnapshotConstants.MaxTroopCount, errors);
            ValidateOptionalNonNegativeFloat(side.CampaignStrengthRatio, $"{prefix}.campaignStrengthRatio", errors);
            ValidateOptionalIntRange(side.DeployedActiveCount, $"{prefix}.deployedActiveCount", 0, SnapshotConstants.MaxTroopCount, errors);
            ValidateOptionalIntRange(side.RemainingReinforcementsCount, $"{prefix}.remainingReinforcementsCount", 0, SnapshotConstants.MaxTroopCount, errors);
            ValidateOptionalIntRange(side.DeployedInfantryCount, $"{prefix}.deployedInfantryCount", 0, SnapshotConstants.MaxTroopCount, errors);
            ValidateOptionalIntRange(side.DeployedRangedCount, $"{prefix}.deployedRangedCount", 0, SnapshotConstants.MaxTroopCount, errors);
            ValidateOptionalIntRange(side.DeployedCavalryCount, $"{prefix}.deployedCavalryCount", 0, SnapshotConstants.MaxTroopCount, errors);
            ValidateOptionalIntRange(side.DeployedHorseArcherCount, $"{prefix}.deployedHorseArcherCount", 0, SnapshotConstants.MaxTroopCount, errors);
            ValidateOptionalIntRange(side.DeployedOtherCount, $"{prefix}.deployedOtherCount", 0, SnapshotConstants.MaxTroopCount, errors);
            ValidateOptionalIntRange(side.KilledCount, $"{prefix}.killedCount", 0, SnapshotConstants.MaxTroopCount, errors);
            ValidateOptionalIntRange(side.WoundedCount, $"{prefix}.woundedCount", 0, SnapshotConstants.MaxTroopCount, errors);
            ValidateOptionalIntRange(side.RoutedCount, $"{prefix}.routedCount", 0, SnapshotConstants.MaxTroopCount, errors);
            ValidateOptionalIntRange(side.TotalCasualtiesCount, $"{prefix}.totalCasualtiesCount", 0, SnapshotConstants.MaxTroopCount, errors);

            if (side.Formations is null)
            {
                errors.Add($"{prefix}.formations cannot be null.");
                return;
            }

            if (side.Formations.Count > SnapshotConstants.MaxBattleFormationsPerSide)
            {
                errors.Add($"{prefix}.formations cannot exceed {SnapshotConstants.MaxBattleFormationsPerSide} entries.");
                return;
            }

            for (var i = 0; i < side.Formations.Count; i++)
            {
                var f = side.Formations[i];
                if (f is null)
                {
                    errors.Add($"{prefix}.formations[{i}] cannot be null.");
                    continue;
                }

                var fp = $"{prefix}.formations[{i}]";
                if (string.IsNullOrWhiteSpace(f.FormationClass) || f.FormationClass.Length > 64)
                {
                    errors.Add($"{fp}.formationClass is required and cannot exceed 64 characters.");
                }
                if (f.UnitCount < 0 || f.UnitCount > SnapshotConstants.MaxTroopCount)
                {
                    errors.Add($"{fp}.unitCount must be between 0 and {SnapshotConstants.MaxTroopCount}.");
                }
                ValidateOptionalText(f.ArrangementOrder, $"{fp}.arrangementOrder", 64, errors);
                ValidateOptionalText(f.MovementOrder, $"{fp}.movementOrder", 64, errors);
                ValidateOptionalText(f.FiringOrder, $"{fp}.firingOrder", 64, errors);
                ValidateOptionalNonNegativeFloat(f.InfantryRatio, $"{fp}.infantryRatio", errors);
                ValidateOptionalNonNegativeFloat(f.RangedRatio, $"{fp}.rangedRatio", errors);
                ValidateOptionalNonNegativeFloat(f.CavalryRatio, $"{fp}.cavalryRatio", errors);
                ValidateOptionalNonNegativeFloat(f.HorseArcherRatio, $"{fp}.horseArcherRatio", errors);
                ValidateOptionalNonNegativeFloat(f.ShieldRatio, $"{fp}.shieldRatio", errors);
                ValidateOptionalNonNegativeFloat(f.FormationPower, $"{fp}.formationPower", errors);
                ValidateOptionalNonNegativeFloat(f.CasualtyRatio, $"{fp}.casualtyRatio", errors);
            }
        }
    }
}
