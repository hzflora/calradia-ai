using System;
using System.Collections.Generic;
using System.Globalization;
using CalradiaAI.Contracts;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Detached, TaleWorlds-free snapshot of a single Bannerlord TroopRosterElement read on the main thread.
    /// </summary>
    internal readonly struct RawRosterElement
    {
        public string TroopStringId { get; }
        public int TotalCount { get; }
        public int WoundedCount { get; }
        public bool HasCharacter { get; }

        public RawRosterElement(string troopStringId, int totalCount, int woundedCount, bool hasCharacter = true)
        {
            TroopStringId = troopStringId;
            TotalCount = totalCount;
            WoundedCount = woundedCount;
            HasCharacter = hasCharacter;
        }
    }

    /// <summary>
    /// Result of building a Contracts V2 <see cref="PartyRosterSnapshot"/> from detached raw roster elements.
    /// </summary>
    internal sealed class PartyRosterCollectionResult
    {
        public PartyRosterSnapshot Roster { get; }
        public IReadOnlyList<string> DetailLogs { get; }
        public string WarningSignature { get; }

        public PartyRosterCollectionResult(
            PartyRosterSnapshot roster,
            IReadOnlyList<string> detailLogs,
            string warningSignature)
        {
            Roster = roster;
            DetailLogs = detailLogs;
            WarningSignature = warningSignature;
        }
    }

    /// <summary>
    /// Pure, deterministic, TaleWorlds-free party roster aggregator that transforms detached
    /// Bannerlord roster elements into a Contracts V2 <see cref="PartyRosterSnapshot"/>.
    /// </summary>
    internal static class PartyRosterCollector
    {
        private struct AggregatedCounts
        {
            public int Count;
            public int WoundedCount;
        }

        public static PartyRosterCollectionResult BuildRosterSnapshot(
            IReadOnlyList<RawRosterElement> rawElements,
            int? expectedParentTroopCount,
            bool sourceRosterAvailable = true,
            string unavailableReason = null)
        {
            var detailLogs = new List<string>();

            if (!sourceRosterAvailable || rawElements == null)
            {
                var reason = string.IsNullOrWhiteSpace(unavailableReason)
                    ? "Source member roster was unavailable."
                    : unavailableReason;
                detailLogs.Add(reason);
                return CreateUnavailable(
                    new[] { PartyRosterDiagnosticCodes.RosterCaptureUnavailable },
                    detailLogs);
            }

            if (!expectedParentTroopCount.HasValue ||
                expectedParentTroopCount.Value < 0 ||
                expectedParentTroopCount.Value > SnapshotConstants.MaxTroopCount)
            {
                detailLogs.Add(FormattableString.Invariant(
                    $"Parent troopCount ({expectedParentTroopCount?.ToString(CultureInfo.InvariantCulture) ?? "null"}) is missing or outside 0..{SnapshotConstants.MaxTroopCount}; marking roster Unavailable."));
                return CreateUnavailable(
                    new[] { PartyRosterDiagnosticCodes.RosterCaptureUnavailable },
                    detailLogs);
            }

            var diagnostics = new List<string>();
            var diagnosticSet = new HashSet<string>(StringComparer.Ordinal);
            var aggregated = new Dictionary<string, AggregatedCounts>(StringComparer.Ordinal);
            var hadSkippedOrInvalidEntry = false;

            for (var i = 0; i < rawElements.Count; i++)
            {
                var element = rawElements[i];

                if (!element.HasCharacter || string.IsNullOrWhiteSpace(element.TroopStringId))
                {
                    hadSkippedOrInvalidEntry = true;
                    AddDiagnostic(diagnostics, diagnosticSet, PartyRosterDiagnosticCodes.RosterEntryStringIdMissing);
                    detailLogs.Add(FormattableString.Invariant(
                        $"Skipped roster slot [{i}]: missing character or empty StringId (Number={element.TotalCount}, Wounded={element.WoundedCount})."));
                    continue;
                }

                if (!IsValidTroopStringIdFormat(element.TroopStringId))
                {
                    hadSkippedOrInvalidEntry = true;
                    AddDiagnostic(diagnostics, diagnosticSet, PartyRosterDiagnosticCodes.RosterEntrySkipped);
                    detailLogs.Add(FormattableString.Invariant(
                        $"Skipped roster slot [{i}]: TroopStringId '{SanitizeForLog(element.TroopStringId)}' violates Contracts format/length rules."));
                    continue;
                }

                if (element.TotalCount < 0 ||
                    element.WoundedCount < 0 ||
                    element.WoundedCount > element.TotalCount ||
                    element.TotalCount > SnapshotConstants.MaxTroopCount)
                {
                    hadSkippedOrInvalidEntry = true;
                    AddDiagnostic(diagnostics, diagnosticSet, PartyRosterDiagnosticCodes.RosterEntryCountInvalid);
                    detailLogs.Add(FormattableString.Invariant(
                        $"Skipped roster slot [{i}] ('{element.TroopStringId}'): invalid counts (Number={element.TotalCount}, Wounded={element.WoundedCount})."));
                    continue;
                }

                if (element.TotalCount == 0)
                {
                    // Zero-count source entries represent empty/depleted stacks and must not be emitted.
                    detailLogs.Add(FormattableString.Invariant(
                        $"Ignored zero-count roster slot [{i}] ('{element.TroopStringId}')."));
                    continue;
                }

                if (aggregated.TryGetValue(element.TroopStringId, out var existing))
                {
                    int mergedCount;
                    int mergedWounded;
                    try
                    {
                        mergedCount = checked(existing.Count + element.TotalCount);
                        mergedWounded = checked(existing.WoundedCount + element.WoundedCount);
                    }
                    catch (OverflowException)
                    {
                        detailLogs.Add(FormattableString.Invariant(
                            $"Int32 overflow while aggregating duplicate troopStringId '{element.TroopStringId}' ({existing.Count} + {element.TotalCount}, wounded {existing.WoundedCount} + {element.WoundedCount})."));
                        return CreateUnavailable(
                            new[]
                            {
                                PartyRosterDiagnosticCodes.RosterEntryAggregationOverflow,
                                PartyRosterDiagnosticCodes.RosterCaptureUnavailable
                            },
                            detailLogs);
                    }

                    if (mergedCount > SnapshotConstants.MaxTroopCount || mergedWounded > mergedCount)
                    {
                        detailLogs.Add(FormattableString.Invariant(
                            $"Aggregated count ({mergedCount}) for troopStringId '{element.TroopStringId}' exceeded maximum allowed troop count ({SnapshotConstants.MaxTroopCount})."));
                        return CreateUnavailable(
                            new[]
                            {
                                PartyRosterDiagnosticCodes.RosterEntryAggregationOverflow,
                                PartyRosterDiagnosticCodes.RosterCaptureUnavailable
                            },
                            detailLogs);
                    }

                    aggregated[element.TroopStringId] = new AggregatedCounts
                    {
                        Count = mergedCount,
                        WoundedCount = mergedWounded
                    };
                }
                else
                {
                    aggregated.Add(element.TroopStringId, new AggregatedCounts
                    {
                        Count = element.TotalCount,
                        WoundedCount = element.WoundedCount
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
            if (includedCount > SnapshotConstants.MaxRosterEntries)
            {
                var dropped = includedCount - SnapshotConstants.MaxRosterEntries;
                includedCount = SnapshotConstants.MaxRosterEntries;
                hadSkippedOrInvalidEntry = true;
                AddDiagnostic(diagnostics, diagnosticSet, PartyRosterDiagnosticCodes.RosterEntrySkipped);
                AddDiagnostic(diagnostics, diagnosticSet, PartyRosterDiagnosticCodes.RosterCaptureIncomplete);
                detailLogs.Add(FormattableString.Invariant(
                    $"Distinct troop types ({sortedKeys.Count}) exceeded limit ({SnapshotConstants.MaxRosterEntries}); deterministically truncated {dropped} trailing ordinal entries."));
            }

            var entries = new PartyRosterEntry[includedCount];
            var capturedTotal = 0;
            var capturedWounded = 0;

            for (var i = 0; i < includedCount; i++)
            {
                var troopId = sortedKeys[i];
                var counts = aggregated[troopId];

                try
                {
                    capturedTotal = checked(capturedTotal + counts.Count);
                    capturedWounded = checked(capturedWounded + counts.WoundedCount);
                }
                catch (OverflowException)
                {
                    detailLogs.Add(FormattableString.Invariant(
                        $"Int32 overflow while summing roster totals at entry '{troopId}'."));
                    return CreateUnavailable(
                        new[]
                        {
                            PartyRosterDiagnosticCodes.RosterEntryAggregationOverflow,
                            PartyRosterDiagnosticCodes.RosterCaptureUnavailable
                        },
                        detailLogs);
                }

                if (capturedTotal > SnapshotConstants.MaxTroopCount)
                {
                    detailLogs.Add(FormattableString.Invariant(
                        $"Sum of captured roster counts ({capturedTotal}) exceeded maximum allowed troop count ({SnapshotConstants.MaxTroopCount})."));
                    return CreateUnavailable(
                        new[]
                        {
                            PartyRosterDiagnosticCodes.RosterEntryAggregationOverflow,
                            PartyRosterDiagnosticCodes.RosterCaptureUnavailable
                        },
                        detailLogs);
                }

                entries[i] = new PartyRosterEntry
                {
                    TroopStringId = troopId,
                    Count = counts.Count,
                    WoundedCount = counts.WoundedCount
                };
            }

            var parentTotal = expectedParentTroopCount.Value;
            if (capturedTotal > parentTotal)
            {
                detailLogs.Add(FormattableString.Invariant(
                    $"Captured roster total ({capturedTotal}) exceeded parent troopCount ({parentTotal}); marking roster Unavailable to avoid contradictory counts."));
                return CreateUnavailable(
                    new[] { PartyRosterDiagnosticCodes.RosterCaptureUnavailable },
                    detailLogs);
            }

            PartyRosterCaptureStatus status;
            if (capturedTotal < parentTotal)
            {
                status = PartyRosterCaptureStatus.Partial;
                AddDiagnostic(diagnostics, diagnosticSet, PartyRosterDiagnosticCodes.RosterCaptureIncomplete);
                detailLogs.Add(FormattableString.Invariant(
                    $"Captured roster total ({capturedTotal}) is lower than parent troopCount ({parentTotal}); marking roster Partial."));
            }
            else if (hadSkippedOrInvalidEntry || diagnostics.Count > 0)
            {
                status = PartyRosterCaptureStatus.Partial;
            }
            else
            {
                status = PartyRosterCaptureStatus.Complete;
            }

            var finalDiagnostics = status == PartyRosterCaptureStatus.Complete
                ? Array.Empty<string>()
                : diagnostics.ToArray();

            var roster = new PartyRosterSnapshot
            {
                CaptureStatus = status,
                Entries = entries,
                CapturedTotalCount = capturedTotal,
                CapturedWoundedCount = capturedWounded,
                DiagnosticCodes = finalDiagnostics
            };

            var warningSignature = status == PartyRosterCaptureStatus.Complete
                ? null
                : BuildWarningSignature(status, finalDiagnostics);

            return new PartyRosterCollectionResult(roster, detailLogs.AsReadOnly(), warningSignature);
        }

        private static PartyRosterCollectionResult CreateUnavailable(
            string[] diagnosticCodes,
            List<string> detailLogs)
        {
            var roster = new PartyRosterSnapshot
            {
                CaptureStatus = PartyRosterCaptureStatus.Unavailable,
                Entries = Array.Empty<PartyRosterEntry>(),
                CapturedTotalCount = 0,
                CapturedWoundedCount = 0,
                DiagnosticCodes = diagnosticCodes
            };

            return new PartyRosterCollectionResult(
                roster,
                detailLogs.AsReadOnly(),
                BuildWarningSignature(PartyRosterCaptureStatus.Unavailable, diagnosticCodes));
        }

        private static void AddDiagnostic(List<string> diagnostics, HashSet<string> diagnosticSet, string code)
        {
            if (diagnostics.Count >= SnapshotConstants.MaxRosterDiagnosticCodes)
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

        private static string BuildWarningSignature(PartyRosterCaptureStatus status, IReadOnlyList<string> codes)
        {
            return PartyRosterCaptureStatuses.ToWireString(status) + ":" + string.Join(",", codes);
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
