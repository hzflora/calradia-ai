using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaAI.Contracts;

namespace CalradiaAI.GameBridge
{
    internal sealed class RawPrisonerRecruitmentElement
    {
        public string TroopStringId { get; }
        public int Count { get; }
        public bool IsHero { get; }
        public string RuntimeDisplayName { get; }
        public string RuntimeCultureId { get; }
        public bool? IsRecruitable { get; }
        public int? RecruitableNowCount { get; }
        public int? CurrentConformity { get; }
        public int? ConformityNeededPerPrisoner { get; }
        public float? ConformityGainPerHour { get; }
        public int? MoraleEffectPerRecruit { get; }
        public string RestrictionReason { get; }

        public RawPrisonerRecruitmentElement(
            string troopStringId,
            int count,
            bool isHero,
            string runtimeDisplayName,
            string runtimeCultureId,
            bool? isRecruitable,
            int? recruitableNowCount,
            int? currentConformity,
            int? conformityNeededPerPrisoner,
            float? conformityGainPerHour,
            int? moraleEffectPerRecruit,
            string restrictionReason)
        {
            TroopStringId = troopStringId;
            Count = count;
            IsHero = isHero;
            RuntimeDisplayName = runtimeDisplayName;
            RuntimeCultureId = runtimeCultureId;
            IsRecruitable = isRecruitable;
            RecruitableNowCount = recruitableNowCount;
            CurrentConformity = currentConformity;
            ConformityNeededPerPrisoner = conformityNeededPerPrisoner;
            ConformityGainPerHour = conformityGainPerHour;
            MoraleEffectPerRecruit = moraleEffectPerRecruit;
            RestrictionReason = restrictionReason;
        }
    }

    internal static class PrisonerRecruitmentCollector
    {
        public static PrisonerRecruitmentSnapshot BuildPrisonerRecruitmentSnapshot(
            RawPrisonerRecruitmentElement[] rawElements,
            bool sourceAvailable,
            string unavailableDiagnosticCode = null)
        {
            if (!sourceAvailable || rawElements == null)
            {
                return new PrisonerRecruitmentSnapshot
                {
                    CaptureStatus = WorldContextCaptureStatus.Unavailable,
                    TotalRecruitableNowCount = 0,
                    Entries = Array.Empty<PrisonerRecruitmentEntrySnapshot>(),
                    DiagnosticCodes = new[] { unavailableDiagnosticCode ?? PrisonerRecruitmentDiagnosticCodes.RecruitmentModelUnavailable }
                };
            }

            var diagnostics = new List<string>();
            var entriesById = new Dictionary<string, PrisonerRecruitmentEntrySnapshot>(StringComparer.Ordinal);
            var truncated = false;

            for (var i = 0; i < rawElements.Length; i++)
            {
                var raw = rawElements[i];
                if (raw == null || raw.Count <= 0)
                {
                    continue;
                }

                var id = SanitizeIdentifier(raw.TroopStringId);
                if (id == null)
                {
                    AddDiagnosticOnce(diagnostics, PrisonerRecruitmentDiagnosticCodes.RecruitmentReadPartial);
                    continue;
                }

                if (entriesById.ContainsKey(id))
                {
                    continue;
                }

                if (entriesById.Count >= SnapshotConstants.MaxPrisonerRecruitmentEntries)
                {
                    truncated = true;
                    AddDiagnosticOnce(diagnostics, PrisonerRecruitmentDiagnosticCodes.RecruitmentEntriesTruncated);
                    break;
                }

                var count = Math.Min(raw.Count, SnapshotConstants.MaxPrisonerCount);
                var recruitableNow = raw.RecruitableNowCount.HasValue
                    ? Math.Max(0, Math.Min(count, raw.RecruitableNowCount.Value))
                    : (int?)null;
                var conformity = raw.CurrentConformity.HasValue && raw.CurrentConformity.Value >= 0
                    ? raw.CurrentConformity
                    : (int?)null;
                var needed = raw.ConformityNeededPerPrisoner.HasValue && raw.ConformityNeededPerPrisoner.Value >= 0
                    ? raw.ConformityNeededPerPrisoner
                    : (int?)null;
                var gainPerHour = raw.ConformityGainPerHour.HasValue &&
                                  !float.IsNaN(raw.ConformityGainPerHour.Value) &&
                                  !float.IsInfinity(raw.ConformityGainPerHour.Value) &&
                                  raw.ConformityGainPerHour.Value >= 0f
                    ? (float?)Math.Round(raw.ConformityGainPerHour.Value, 2)
                    : null;

                string state;
                string restrictionReason = SanitizeText(raw.RestrictionReason, SnapshotConstants.MaxRuntimeDisplayNameLength);
                if (raw.IsHero)
                {
                    state = PrisonerRecruitmentStates.Restricted;
                    recruitableNow = 0;
                    restrictionReason = restrictionReason ?? "Esir kahramanlar/lordlar normal esir alımıyla birliğe katılamaz.";
                }
                else if (raw.IsRecruitable.HasValue && !raw.IsRecruitable.Value)
                {
                    state = PrisonerRecruitmentStates.Restricted;
                    recruitableNow = 0;
                    restrictionReason = restrictionReason ?? "Bu esir türü mevcut oyun kurallarına göre birliğe alınamıyor (ör. seviye veya yetenek kısıtı).";
                }
                else if (recruitableNow.HasValue && recruitableNow.Value > 0)
                {
                    state = PrisonerRecruitmentStates.RecruitableNow;
                }
                else if (raw.IsRecruitable == true && recruitableNow.HasValue && recruitableNow.Value == 0)
                {
                    state = PrisonerRecruitmentStates.NotYetRecruitable;
                }
                else
                {
                    state = PrisonerRecruitmentStates.Unknown;
                }

                // Compute estimated hours ONLY from Bannerlord's verified conformity gap and hourly rate (never invented!).
                float? estimatedHours = null;
                if (state == PrisonerRecruitmentStates.NotYetRecruitable &&
                    conformity.HasValue &&
                    needed.HasValue &&
                    needed.Value > 0 &&
                    gainPerHour.HasValue &&
                    gainPerHour.Value > 0.001f)
                {
                    var remaining = Math.Max(0, needed.Value - conformity.Value);
                    if (remaining > 0)
                    {
                        estimatedHours = (float)Math.Round(remaining / gainPerHour.Value, 1);
                    }
                }

                entriesById[id] = new PrisonerRecruitmentEntrySnapshot
                {
                    TroopStringId = id,
                    Count = count,
                    IsHero = raw.IsHero,
                    RuntimeDisplayName = raw.IsHero ? SanitizeText(raw.RuntimeDisplayName, SnapshotConstants.MaxRuntimeDisplayNameLength) : null,
                    RuntimeCultureId = raw.IsHero ? SanitizeIdentifier(raw.RuntimeCultureId) : null,
                    RecruitmentState = state,
                    RecruitableNowCount = recruitableNow,
                    CurrentConformity = conformity,
                    ConformityNeededPerPrisoner = needed,
                    ConformityGainPerHour = gainPerHour,
                    EstimatedHoursToNextRecruitable = estimatedHours,
                    MoraleEffectPerRecruit = raw.MoraleEffectPerRecruit,
                    RestrictionReason = restrictionReason
                };
            }

            var orderedEntries = entriesById.Values
                .OrderByDescending(e => e.RecruitmentState == PrisonerRecruitmentStates.RecruitableNow ? 3 :
                                        e.RecruitmentState == PrisonerRecruitmentStates.NotYetRecruitable ? 2 :
                                        e.RecruitmentState == PrisonerRecruitmentStates.Restricted ? 1 : 0)
                .ThenByDescending(e => e.RecruitableNowCount ?? 0)
                .ThenByDescending(e => e.Count)
                .ThenBy(e => e.TroopStringId, StringComparer.Ordinal)
                .ToArray();

            var totalRecruitable = 0;
            for (var i = 0; i < orderedEntries.Length; i++)
            {
                if (orderedEntries[i].RecruitmentState == PrisonerRecruitmentStates.RecruitableNow &&
                    orderedEntries[i].RecruitableNowCount.HasValue)
                {
                    totalRecruitable = Math.Min(SnapshotConstants.MaxPrisonerCount, totalRecruitable + orderedEntries[i].RecruitableNowCount.Value);
                }
            }

            var captureStatus = truncated || diagnostics.Count > 0
                ? WorldContextCaptureStatus.Partial
                : WorldContextCaptureStatus.Complete;

            return new PrisonerRecruitmentSnapshot
            {
                CaptureStatus = captureStatus,
                TotalRecruitableNowCount = totalRecruitable,
                Entries = Array.AsReadOnly(orderedEntries),
                DiagnosticCodes = Array.AsReadOnly(diagnostics.ToArray())
            };
        }

        private static void AddDiagnosticOnce(List<string> list, string code)
        {
            if (list.Count < SnapshotConstants.MaxPrisonerDiagnosticCodes && !list.Contains(code))
            {
                list.Add(code);
            }
        }

        private static string SanitizeIdentifier(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var trimmed = raw.Trim();
            if (trimmed.Length > SnapshotConstants.MaxTroopStringIdLength) return null;
            for (var i = 0; i < trimmed.Length; i++)
            {
                var c = trimmed[i];
                var ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-' || c == '.';
                if (!ok) return null;
            }
            return trimmed;
        }

        private static string SanitizeText(string raw, int maxLen)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            var clean = raw.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ').Trim();
            if (clean.Length == 0) return null;
            return clean.Length <= maxLen ? clean : clean.Substring(0, maxLen).Trim();
        }
    }
}
