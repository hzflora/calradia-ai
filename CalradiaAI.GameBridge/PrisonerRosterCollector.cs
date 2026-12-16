using System;
using System.Collections.Generic;
using System.Globalization;
using CalradiaAI.Contracts;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Detached, TaleWorlds-free snapshot of a single Bannerlord prisoner TroopRosterElement read on the main thread.
    /// </summary>
    internal readonly struct RawPrisonerElement
    {
        public string TroopStringId { get; }
        public int Count { get; }
        public bool HasCharacter { get; }
        public bool IsHero { get; }
        public string RuntimeDisplayName { get; }
        public string RuntimeCultureId { get; }

        public RawPrisonerElement(
            string troopStringId,
            int count,
            bool hasCharacter = true,
            bool isHero = false,
            string runtimeDisplayName = null,
            string runtimeCultureId = null)
        {
            TroopStringId = troopStringId;
            Count = count;
            HasCharacter = hasCharacter;
            IsHero = isHero;
            RuntimeDisplayName = runtimeDisplayName;
            RuntimeCultureId = runtimeCultureId;
        }
    }

    /// <summary>
    /// Result of building a Contracts V3 <see cref="PrisonerRosterSnapshot"/> from detached raw prisoner elements.
    /// </summary>
    internal sealed class PrisonerRosterCollectionResult
    {
        public PrisonerRosterSnapshot PrisonerRoster { get; }
        public IReadOnlyList<string> DetailLogs { get; }
        public string WarningSignature { get; }

        public PrisonerRosterCollectionResult(
            PrisonerRosterSnapshot prisonerRoster,
            IReadOnlyList<string> detailLogs,
            string warningSignature)
        {
            PrisonerRoster = prisonerRoster;
            DetailLogs = detailLogs;
            WarningSignature = warningSignature;
        }
    }

    /// <summary>
    /// Pure, deterministic, TaleWorlds-free prisoner roster aggregator that transforms detached
    /// Bannerlord prisoner roster elements into a Contracts V3 <see cref="PrisonerRosterSnapshot"/>.
    /// </summary>
    internal static class PrisonerRosterCollector
    {
        private struct AggregatedPrisoner
        {
            public int Count;
            public bool IsHero;
            public string RuntimeDisplayName;
            public string RuntimeCultureId;
            public bool HasNameConflict;
            public bool HasCultureConflict;
        }

        public static PrisonerRosterCollectionResult BuildPrisonerRosterSnapshot(
            IReadOnlyList<RawPrisonerElement> rawElements,
            int? expectedTotalPrisoners,
            bool sourceRosterAvailable = true,
            string unavailableReason = null)
        {
            var detailLogs = new List<string>();

            if (!sourceRosterAvailable || rawElements == null)
            {
                var reason = string.IsNullOrWhiteSpace(unavailableReason)
                    ? "Source prisoner roster was unavailable."
                    : unavailableReason;
                detailLogs.Add(reason);
                return CreateUnavailable(
                    new[] { PrisonerRosterDiagnosticCodes.PrisonerCaptureUnavailable },
                    detailLogs);
            }

            if (!expectedTotalPrisoners.HasValue ||
                expectedTotalPrisoners.Value < 0 ||
                expectedTotalPrisoners.Value > SnapshotConstants.MaxPrisonerCount)
            {
                detailLogs.Add(FormattableString.Invariant(
                    $"Expected prisoner total ({expectedTotalPrisoners?.ToString(CultureInfo.InvariantCulture) ?? "null"}) is missing or outside 0..{SnapshotConstants.MaxPrisonerCount}; marking prisoner roster Unavailable."));
                return CreateUnavailable(
                    new[] { PrisonerRosterDiagnosticCodes.PrisonerCaptureUnavailable },
                    detailLogs);
            }

            var diagnostics = new List<string>();
            var diagnosticSet = new HashSet<string>(StringComparer.Ordinal);
            var aggregated = new Dictionary<string, AggregatedPrisoner>(StringComparer.Ordinal);
            var hadSkippedOrInvalidEntry = false;

            for (var i = 0; i < rawElements.Count; i++)
            {
                var element = rawElements[i];

                if (!element.HasCharacter || string.IsNullOrWhiteSpace(element.TroopStringId))
                {
                    hadSkippedOrInvalidEntry = true;
                    AddDiagnostic(diagnostics, diagnosticSet, PrisonerRosterDiagnosticCodes.PrisonerEntryStringIdMissing);
                    detailLogs.Add(FormattableString.Invariant(
                        $"Skipped prisoner slot [{i}]: missing character or empty StringId (Number={element.Count})."));
                    continue;
                }

                if (!IsValidTroopStringIdFormat(element.TroopStringId))
                {
                    hadSkippedOrInvalidEntry = true;
                    AddDiagnostic(diagnostics, diagnosticSet, PrisonerRosterDiagnosticCodes.PrisonerEntrySkipped);
                    detailLogs.Add(FormattableString.Invariant(
                        $"Skipped prisoner slot [{i}]: TroopStringId '{SanitizeForLog(element.TroopStringId)}' violates Contracts format/length rules."));
                    continue;
                }

                if (element.Count < 0 || element.Count > SnapshotConstants.MaxPrisonerCount)
                {
                    hadSkippedOrInvalidEntry = true;
                    AddDiagnostic(diagnostics, diagnosticSet, PrisonerRosterDiagnosticCodes.PrisonerEntryCountInvalid);
                    detailLogs.Add(FormattableString.Invariant(
                        $"Skipped prisoner slot [{i}] ('{element.TroopStringId}'): invalid count (Number={element.Count})."));
                    continue;
                }

                if (element.Count == 0)
                {
                    // Zero-count source entries represent empty/depleted slots and must not be emitted.
                    detailLogs.Add(FormattableString.Invariant(
                        $"Ignored zero-count prisoner slot [{i}] ('{element.TroopStringId}')."));
                    continue;
                }

                var normalizedRuntimeName = element.IsHero
                    ? PartyRosterCollector.NormalizeRuntimeDisplayName(element.RuntimeDisplayName)
                    : null;

                var normalizedRuntimeCultureId = element.IsHero
                    ? PartyRosterCollector.NormalizeRuntimeCultureId(element.RuntimeCultureId)
                    : null;

                if (element.IsHero && normalizedRuntimeName == null)
                {
                    detailLogs.Add(FormattableString.Invariant(
                        $"Prisoner Hero entry '{element.TroopStringId}' had no readable runtime display name; preserving IsHero=true with null name."));
                }

                if (element.IsHero && normalizedRuntimeCultureId == null)
                {
                    if (!string.IsNullOrWhiteSpace(element.RuntimeCultureId))
                    {
                        detailLogs.Add(FormattableString.Invariant(
                            $"Prisoner Hero entry '{element.TroopStringId}' had invalid runtime culture ID '{SanitizeForLog(element.RuntimeCultureId)}'; preserving IsHero=true with null runtimeCultureId."));
                    }
                    else
                    {
                        detailLogs.Add(FormattableString.Invariant(
                            $"Prisoner Hero entry '{element.TroopStringId}' had no readable runtime culture ID; preserving IsHero=true with null runtimeCultureId."));
                    }
                }

                if (aggregated.TryGetValue(element.TroopStringId, out var existing))
                {
                    int mergedCount;
                    try
                    {
                        mergedCount = checked(existing.Count + element.Count);
                    }
                    catch (OverflowException)
                    {
                        detailLogs.Add(FormattableString.Invariant(
                            $"Int32 overflow while aggregating duplicate prisoner troopStringId '{element.TroopStringId}' ({existing.Count} + {element.Count})."));
                        return CreateUnavailable(
                            new[]
                            {
                                PrisonerRosterDiagnosticCodes.PrisonerEntryAggregationOverflow,
                                PrisonerRosterDiagnosticCodes.PrisonerCaptureUnavailable
                            },
                            detailLogs);
                    }

                    if (mergedCount > SnapshotConstants.MaxPrisonerCount)
                    {
                        detailLogs.Add(FormattableString.Invariant(
                            $"Aggregated prisoner count ({mergedCount}) for troopStringId '{element.TroopStringId}' exceeded maximum allowed prisoner count ({SnapshotConstants.MaxPrisonerCount})."));
                        return CreateUnavailable(
                            new[]
                            {
                                PrisonerRosterDiagnosticCodes.PrisonerEntryAggregationOverflow,
                                PrisonerRosterDiagnosticCodes.PrisonerCaptureUnavailable
                            },
                            detailLogs);
                    }

                    var mergedIsHero = existing.IsHero;
                    var mergedName = existing.RuntimeDisplayName;
                    var mergedCultureId = existing.RuntimeCultureId;
                    var mergedNameConflict = existing.HasNameConflict;
                    var mergedCultureConflict = existing.HasCultureConflict;

                    if (existing.IsHero != element.IsHero)
                    {
                        mergedNameConflict = true;
                        mergedCultureConflict = true;
                        mergedIsHero = false;
                        mergedName = null;
                        mergedCultureId = null;
                        hadSkippedOrInvalidEntry = true;
                        AddDiagnostic(diagnostics, diagnosticSet, PrisonerRosterDiagnosticCodes.PrisonerHeroIdentityConflict);
                        detailLogs.Add(FormattableString.Invariant(
                            $"Duplicate prisoner troopStringId '{element.TroopStringId}' had inconsistent IsHero flags; cleared runtimeDisplayName and runtimeCultureId and marked Partial."));
                    }
                    else if (existing.IsHero)
                    {
                        if (!mergedNameConflict)
                        {
                            if (existing.RuntimeDisplayName != null &&
                                normalizedRuntimeName != null &&
                                !string.Equals(existing.RuntimeDisplayName, normalizedRuntimeName, StringComparison.Ordinal))
                            {
                                mergedNameConflict = true;
                                mergedName = null;
                                hadSkippedOrInvalidEntry = true;
                                AddDiagnostic(diagnostics, diagnosticSet, PrisonerRosterDiagnosticCodes.PrisonerHeroIdentityConflict);
                                detailLogs.Add(FormattableString.Invariant(
                                    $"Duplicate prisoner Hero troopStringId '{element.TroopStringId}' had conflicting runtime display names; cleared runtimeDisplayName and marked Partial."));
                            }
                            else if (existing.RuntimeDisplayName == null && normalizedRuntimeName != null)
                            {
                                mergedName = normalizedRuntimeName;
                            }
                        }

                        if (!mergedCultureConflict)
                        {
                            if (existing.RuntimeCultureId != null &&
                                normalizedRuntimeCultureId != null &&
                                !string.Equals(existing.RuntimeCultureId, normalizedRuntimeCultureId, StringComparison.Ordinal))
                            {
                                mergedCultureConflict = true;
                                mergedCultureId = null;
                                hadSkippedOrInvalidEntry = true;
                                AddDiagnostic(diagnostics, diagnosticSet, PrisonerRosterDiagnosticCodes.PrisonerHeroIdentityConflict);
                                detailLogs.Add(FormattableString.Invariant(
                                    $"Duplicate prisoner Hero troopStringId '{element.TroopStringId}' had conflicting runtime culture IDs; cleared runtimeCultureId and marked Partial."));
                            }
                            else if (existing.RuntimeCultureId == null && normalizedRuntimeCultureId != null)
                            {
                                mergedCultureId = normalizedRuntimeCultureId;
                            }
                        }
                    }

                    aggregated[element.TroopStringId] = new AggregatedPrisoner
                    {
                        Count = mergedCount,
                        IsHero = mergedIsHero,
                        RuntimeDisplayName = mergedName,
                        RuntimeCultureId = mergedCultureId,
                        HasNameConflict = mergedNameConflict,
                        HasCultureConflict = mergedCultureConflict
                    };
                }
                else
                {
                    aggregated.Add(element.TroopStringId, new AggregatedPrisoner
                    {
                        Count = element.Count,
                        IsHero = element.IsHero,
                        RuntimeDisplayName = normalizedRuntimeName,
                        RuntimeCultureId = normalizedRuntimeCultureId,
                        HasNameConflict = false,
                        HasCultureConflict = false
                    });
                }
            }

            var sortedKeys = new List<string>(aggregated.Count);
            foreach (var key in aggregated.Keys)
            {
                sortedKeys.Add(key);
            }
            sortedKeys.Sort(StringComparer.Ordinal);

            var includedCount = sortedKeys.Count;
            if (includedCount > SnapshotConstants.MaxPrisonerRosterEntries)
            {
                var dropped = includedCount - SnapshotConstants.MaxPrisonerRosterEntries;
                includedCount = SnapshotConstants.MaxPrisonerRosterEntries;
                hadSkippedOrInvalidEntry = true;
                AddDiagnostic(diagnostics, diagnosticSet, PrisonerRosterDiagnosticCodes.PrisonerEntrySkipped);
                AddDiagnostic(diagnostics, diagnosticSet, PrisonerRosterDiagnosticCodes.PrisonerCaptureIncomplete);
                detailLogs.Add(FormattableString.Invariant(
                    $"Distinct prisoner troop types ({sortedKeys.Count}) exceeded limit ({SnapshotConstants.MaxPrisonerRosterEntries}); deterministically truncated {dropped} trailing ordinal entries."));
            }

            var entries = new PrisonerRosterEntry[includedCount];
            var capturedTotal = 0;

            for (var i = 0; i < includedCount; i++)
            {
                var troopId = sortedKeys[i];
                var item = aggregated[troopId];

                try
                {
                    capturedTotal = checked(capturedTotal + item.Count);
                }
                catch (OverflowException)
                {
                    detailLogs.Add(FormattableString.Invariant(
                        $"Int32 overflow while summing prisoner totals at entry '{troopId}'."));
                    return CreateUnavailable(
                        new[]
                        {
                            PrisonerRosterDiagnosticCodes.PrisonerEntryAggregationOverflow,
                            PrisonerRosterDiagnosticCodes.PrisonerCaptureUnavailable
                        },
                        detailLogs);
                }

                if (capturedTotal > SnapshotConstants.MaxPrisonerCount)
                {
                    detailLogs.Add(FormattableString.Invariant(
                        $"Sum of captured prisoner counts ({capturedTotal}) exceeded maximum allowed prisoner count ({SnapshotConstants.MaxPrisonerCount})."));
                    return CreateUnavailable(
                        new[]
                        {
                            PrisonerRosterDiagnosticCodes.PrisonerEntryAggregationOverflow,
                            PrisonerRosterDiagnosticCodes.PrisonerCaptureUnavailable
                        },
                        detailLogs);
                }

                entries[i] = new PrisonerRosterEntry
                {
                    TroopStringId = troopId,
                    Count = item.Count,
                    IsHero = item.IsHero,
                    RuntimeDisplayName = item.IsHero ? item.RuntimeDisplayName : null,
                    RuntimeCultureId = item.IsHero ? item.RuntimeCultureId : null
                };
            }

            var expectedTotal = expectedTotalPrisoners.Value;
            if (capturedTotal > expectedTotal)
            {
                detailLogs.Add(FormattableString.Invariant(
                    $"Captured prisoner total ({capturedTotal}) exceeded expected PrisonRoster.TotalManCount ({expectedTotal}); marking prisoner roster Unavailable to avoid contradictory counts."));
                return CreateUnavailable(
                    new[] { PrisonerRosterDiagnosticCodes.PrisonerCaptureUnavailable },
                    detailLogs);
            }

            PrisonerRosterCaptureStatus status;
            if (capturedTotal < expectedTotal)
            {
                status = PrisonerRosterCaptureStatus.Partial;
                AddDiagnostic(diagnostics, diagnosticSet, PrisonerRosterDiagnosticCodes.PrisonerCaptureIncomplete);
                detailLogs.Add(FormattableString.Invariant(
                    $"Captured prisoner total ({capturedTotal}) is lower than expected PrisonRoster.TotalManCount ({expectedTotal}); marking prisoner roster Partial."));
            }
            else if (hadSkippedOrInvalidEntry || diagnostics.Count > 0)
            {
                status = PrisonerRosterCaptureStatus.Partial;
            }
            else
            {
                status = PrisonerRosterCaptureStatus.Complete;
            }

            var finalDiagnostics = status == PrisonerRosterCaptureStatus.Complete
                ? Array.Empty<string>()
                : diagnostics.ToArray();

            var prisonerRoster = new PrisonerRosterSnapshot
            {
                CaptureStatus = status,
                Entries = entries,
                CapturedTotalCount = capturedTotal,
                DiagnosticCodes = finalDiagnostics
            };

            var warningSignature = status == PrisonerRosterCaptureStatus.Complete
                ? null
                : BuildWarningSignature(status, finalDiagnostics);

            return new PrisonerRosterCollectionResult(prisonerRoster, detailLogs.AsReadOnly(), warningSignature);
        }

        private static PrisonerRosterCollectionResult CreateUnavailable(
            string[] diagnosticCodes,
            List<string> detailLogs)
        {
            var prisonerRoster = new PrisonerRosterSnapshot
            {
                CaptureStatus = PrisonerRosterCaptureStatus.Unavailable,
                Entries = Array.Empty<PrisonerRosterEntry>(),
                CapturedTotalCount = 0,
                DiagnosticCodes = diagnosticCodes
            };

            return new PrisonerRosterCollectionResult(
                prisonerRoster,
                detailLogs.AsReadOnly(),
                BuildWarningSignature(PrisonerRosterCaptureStatus.Unavailable, diagnosticCodes));
        }

        private static void AddDiagnostic(List<string> diagnostics, HashSet<string> diagnosticSet, string code)
        {
            if (diagnostics.Count >= SnapshotConstants.MaxPrisonerDiagnosticCodes)
            {
                return;
            }

            if (diagnosticSet.Add(code))
            {
                diagnostics.Add(code);
            }
        }

        private static bool IsValidTroopStringIdFormat(string troopStringId)
        {
            if (string.IsNullOrEmpty(troopStringId) || troopStringId.Length > SnapshotConstants.MaxTroopStringIdLength)
            {
                return false;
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
                    return false;
                }
            }

            return true;
        }

        private static string BuildWarningSignature(PrisonerRosterCaptureStatus status, IReadOnlyList<string> codes)
        {
            return PrisonerRosterCaptureStatuses.ToWireString(status) + ":" + string.Join(",", codes);
        }

        private static string SanitizeForLog(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return "-";
            }

            var trimmed = value.Length > 48 ? value.Substring(0, 48) + "..." : value;
            return trimmed.Replace('\r', ' ').Replace('\n', ' ');
        }
    }
}
