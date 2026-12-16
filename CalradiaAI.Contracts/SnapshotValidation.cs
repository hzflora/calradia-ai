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

        /// <summary>
        /// Preserved at 1 for backward compatibility with existing GameBridge-4.1 V1 publishers.
        /// </summary>
        public const int SupportedSchemaVersion = SchemaVersionV1;

        /// <summary>
        /// Latest campaign snapshot schema version supported by Contracts and Web ingestion.
        /// </summary>
        public const int LatestSchemaVersion = SchemaVersionV5;

        public static readonly IReadOnlyList<int> SupportedSchemaVersions =
            Array.AsReadOnly(new[] { SchemaVersionV1, SchemaVersionV2, SchemaVersionV3, SchemaVersionV4, SchemaVersionV5 });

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
            schemaVersion == SchemaVersionV5;

        public static int GetMaxPayloadBytesForVersion(int schemaVersion)
        {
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
                    $"Unsupported schemaVersion value: {snapshot.SchemaVersion}. Supported versions: {SnapshotConstants.SchemaVersionV1}, {SnapshotConstants.SchemaVersionV2}, {SnapshotConstants.SchemaVersionV3}, {SnapshotConstants.SchemaVersionV4}, {SnapshotConstants.SchemaVersionV5}.");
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
            }
            else if (snapshot.SchemaVersion == SnapshotConstants.SchemaVersionV2)
            {
                ValidateRoster(snapshot, errors);

                if (snapshot.PrisonerRoster is not null)
                {
                    errors.Add("schemaVersion 2 snapshots must not include a prisonerRoster payload.");
                }
            }
            else if (snapshot.SchemaVersion == SnapshotConstants.SchemaVersionV3 ||
                     snapshot.SchemaVersion == SnapshotConstants.SchemaVersionV4 ||
                     snapshot.SchemaVersion == SnapshotConstants.SchemaVersionV5)
            {
                ValidateRoster(snapshot, errors);
                ValidatePrisonerRoster(snapshot.PrisonerRoster, snapshot.SchemaVersion, errors);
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
    }
}
