using System;
using System.Collections.Generic;
using System.Linq;
using CalradiaAI.Contracts;

namespace CalradiaAI.GameBridge
{
    internal sealed class RawPartyUpgradeTarget
    {
        public string TargetStringId { get; }
        public string TargetDisplayName { get; }
        public int? RequiredXpPerTroop { get; }
        public int? RequiredGoldPerTroop { get; }
        public string RequiredItemCategoryId { get; }
        public string RequiredItemCategoryName { get; }
        public int? AvailableRequiredItemCount { get; }
        public bool? HasRequiredItems { get; }
        public bool? HasRequiredPerks { get; }
        public string RequiredPerkName { get; }
        public bool? CanPartyUpgradeToTarget { get; }

        public RawPartyUpgradeTarget(
            string targetStringId,
            string targetDisplayName,
            int? requiredXpPerTroop,
            int? requiredGoldPerTroop,
            string requiredItemCategoryId,
            string requiredItemCategoryName,
            int? availableRequiredItemCount,
            bool? hasRequiredItems,
            bool? hasRequiredPerks,
            string requiredPerkName,
            bool? canPartyUpgradeToTarget)
        {
            TargetStringId = targetStringId;
            TargetDisplayName = targetDisplayName;
            RequiredXpPerTroop = requiredXpPerTroop;
            RequiredGoldPerTroop = requiredGoldPerTroop;
            RequiredItemCategoryId = requiredItemCategoryId;
            RequiredItemCategoryName = requiredItemCategoryName;
            AvailableRequiredItemCount = availableRequiredItemCount;
            HasRequiredItems = hasRequiredItems;
            HasRequiredPerks = hasRequiredPerks;
            RequiredPerkName = requiredPerkName;
            CanPartyUpgradeToTarget = canPartyUpgradeToTarget;
        }
    }

    internal sealed class RawPartyUpgradeElement
    {
        public string TroopStringId { get; }
        public bool IsHero { get; }
        public int Count { get; }
        public int WoundedCount { get; }
        public int? CurrentXp { get; }
        public bool? IsTroopUpgradeable { get; }
        public RawPartyUpgradeTarget[] Targets { get; }

        public RawPartyUpgradeElement(
            string troopStringId,
            bool isHero,
            int count,
            int woundedCount,
            int? currentXp,
            bool? isTroopUpgradeable,
            RawPartyUpgradeTarget[] targets)
        {
            TroopStringId = troopStringId;
            IsHero = isHero;
            Count = count;
            WoundedCount = woundedCount;
            CurrentXp = currentXp;
            IsTroopUpgradeable = isTroopUpgradeable;
            Targets = targets ?? Array.Empty<RawPartyUpgradeTarget>();
        }
    }

    internal static class PartyUpgradeCollector
    {
        public static PartyUpgradeSnapshot BuildPartyUpgradeSnapshot(
            RawPartyUpgradeElement[] rawElements,
            int? playerGold,
            bool sourceAvailable,
            string unavailableDiagnosticCode = null)
        {
            if (!sourceAvailable || rawElements == null)
            {
                return new PartyUpgradeSnapshot
                {
                    CaptureStatus = WorldContextCaptureStatus.Unavailable,
                    PlayerGold = NormalizeGold(playerGold),
                    TotalUpgradeReadyCount = 0,
                    Entries = Array.Empty<PartyTroopUpgradeEntrySnapshot>(),
                    DiagnosticCodes = new[] { unavailableDiagnosticCode ?? PartyUpgradeDiagnosticCodes.UpgradeModelUnavailable }
                };
            }

            var diagnostics = new List<string>();
            var entriesById = new Dictionary<string, PartyTroopUpgradeEntrySnapshot>(StringComparer.Ordinal);
            var normalizedGold = NormalizeGold(playerGold);
            var truncated = false;

            for (var i = 0; i < rawElements.Length; i++)
            {
                var raw = rawElements[i];
                if (raw == null || raw.IsHero || raw.Count <= 0)
                {
                    continue;
                }

                var id = SanitizeIdentifier(raw.TroopStringId);
                if (id == null)
                {
                    AddDiagnosticOnce(diagnostics, PartyUpgradeDiagnosticCodes.UpgradeReadPartial);
                    continue;
                }

                if (entriesById.ContainsKey(id))
                {
                    continue;
                }

                if (entriesById.Count >= SnapshotConstants.MaxUpgradeEntries)
                {
                    truncated = true;
                    AddDiagnosticOnce(diagnostics, PartyUpgradeDiagnosticCodes.UpgradeEntriesTruncated);
                    break;
                }

                var count = Math.Min(raw.Count, SnapshotConstants.MaxTroopCount);
                var wounded = Math.Max(0, Math.Min(raw.WoundedCount, count));
                var currentXp = raw.CurrentXp.HasValue && raw.CurrentXp.Value >= 0 ? raw.CurrentXp : (int?)null;

                if (raw.Targets == null || raw.Targets.Length == 0)
                {
                    entriesById[id] = new PartyTroopUpgradeEntrySnapshot
                    {
                        TroopStringId = id,
                        Count = count,
                        WoundedCount = wounded,
                        CurrentXp = currentXp,
                        EligibilityState = PartyUpgradeEligibilityStates.NoUpgradeTargets,
                        TotalEligibleCount = 0,
                        Targets = Array.Empty<PartyTroopUpgradeTargetSnapshot>()
                    };
                    continue;
                }

                var evaluatedTargets = new List<PartyTroopUpgradeTargetSnapshot>(Math.Min(raw.Targets.Length, SnapshotConstants.MaxUpgradeTargetsPerTroop));
                var seenTargetIds = new HashSet<string>(StringComparer.Ordinal);
                var maxEligibleForStack = 0;
                var hasEligible = false;
                var hasMissingResource = false;
                var hasInsufficientXp = false;
                var hasUnknown = false;

                for (var t = 0; t < raw.Targets.Length && evaluatedTargets.Count < SnapshotConstants.MaxUpgradeTargetsPerTroop; t++)
                {
                    var rawTarget = raw.Targets[t];
                    if (rawTarget == null) continue;
                    var targetId = SanitizeIdentifier(rawTarget.TargetStringId);
                    if (targetId == null || !seenTargetIds.Add(targetId)) continue;

                    var reqXp = rawTarget.RequiredXpPerTroop.HasValue && rawTarget.RequiredXpPerTroop.Value >= 0
                        ? rawTarget.RequiredXpPerTroop
                        : (int?)null;
                    var reqGold = rawTarget.RequiredGoldPerTroop.HasValue && rawTarget.RequiredGoldPerTroop.Value >= 0
                        ? rawTarget.RequiredGoldPerTroop
                        : (int?)null;

                    int? xpReadyCount = null;
                    if (currentXp.HasValue && reqXp.HasValue)
                    {
                        xpReadyCount = reqXp.Value == 0
                            ? count
                            : Math.Min(count, currentXp.Value / reqXp.Value);
                    }

                    var targetState = EvaluateTargetEligibility(
                        rawTarget,
                        xpReadyCount,
                        reqGold,
                        normalizedGold,
                        count,
                        out var eligibleCount);

                    if (targetState == PartyUpgradeEligibilityStates.EligibleNow)
                    {
                        hasEligible = true;
                        if (eligibleCount.HasValue && eligibleCount.Value > maxEligibleForStack)
                        {
                            maxEligibleForStack = eligibleCount.Value;
                        }
                    }
                    else if (targetState == PartyUpgradeEligibilityStates.MissingResources)
                    {
                        hasMissingResource = true;
                    }
                    else if (targetState == PartyUpgradeEligibilityStates.InsufficientExperience)
                    {
                        hasInsufficientXp = true;
                    }
                    else
                    {
                        hasUnknown = true;
                    }

                    evaluatedTargets.Add(new PartyTroopUpgradeTargetSnapshot
                    {
                        TargetStringId = targetId,
                        TargetDisplayName = SanitizeText(rawTarget.TargetDisplayName, SnapshotConstants.MaxRuntimeDisplayNameLength),
                        RequiredXpPerTroop = reqXp,
                        RequiredGoldPerTroop = reqGold,
                        RequiredItemCategoryId = SanitizeIdentifier(rawTarget.RequiredItemCategoryId),
                        RequiredItemCategoryName = SanitizeText(rawTarget.RequiredItemCategoryName, SnapshotConstants.MaxNameLength),
                        AvailableRequiredItemCount = rawTarget.AvailableRequiredItemCount.HasValue && rawTarget.AvailableRequiredItemCount.Value >= 0
                            ? Math.Min(rawTarget.AvailableRequiredItemCount.Value, SnapshotConstants.MaxTroopCount)
                            : (int?)null,
                        HasRequiredItems = rawTarget.HasRequiredItems,
                        HasRequiredPerks = rawTarget.HasRequiredPerks,
                        RequiredPerkName = SanitizeText(rawTarget.RequiredPerkName, SnapshotConstants.MaxNameLength),
                        XpReadyCount = xpReadyCount,
                        EligibleCount = eligibleCount,
                        EligibilityState = targetState
                    });
                }

                string stackState;
                int? stackEligibleCount;
                if (evaluatedTargets.Count == 0)
                {
                    stackState = PartyUpgradeEligibilityStates.NoUpgradeTargets;
                    stackEligibleCount = 0;
                }
                else if (hasEligible)
                {
                    stackState = PartyUpgradeEligibilityStates.EligibleNow;
                    stackEligibleCount = maxEligibleForStack;
                }
                else if (hasMissingResource)
                {
                    stackState = PartyUpgradeEligibilityStates.MissingResources;
                    stackEligibleCount = 0;
                }
                else if (hasInsufficientXp && !hasUnknown)
                {
                    stackState = PartyUpgradeEligibilityStates.InsufficientExperience;
                    stackEligibleCount = 0;
                }
                else if (hasInsufficientXp)
                {
                    stackState = PartyUpgradeEligibilityStates.InsufficientExperience;
                    stackEligibleCount = 0;
                }
                else
                {
                    stackState = PartyUpgradeEligibilityStates.UnknownEligibility;
                    stackEligibleCount = null;
                }

                entriesById[id] = new PartyTroopUpgradeEntrySnapshot
                {
                    TroopStringId = id,
                    Count = count,
                    WoundedCount = wounded,
                    CurrentXp = currentXp,
                    EligibilityState = stackState,
                    TotalEligibleCount = stackEligibleCount,
                    Targets = Array.AsReadOnly(evaluatedTargets.ToArray())
                };
            }

            var orderedEntries = entriesById.Values
                .OrderByDescending(e => e.EligibilityState == PartyUpgradeEligibilityStates.EligibleNow ? 3 :
                                        e.EligibilityState == PartyUpgradeEligibilityStates.MissingResources ? 2 :
                                        e.EligibilityState == PartyUpgradeEligibilityStates.InsufficientExperience ? 1 : 0)
                .ThenByDescending(e => e.TotalEligibleCount ?? 0)
                .ThenBy(e => e.TroopStringId, StringComparer.Ordinal)
                .ToArray();

            var totalReady = 0;
            for (var i = 0; i < orderedEntries.Length; i++)
            {
                if (orderedEntries[i].EligibilityState == PartyUpgradeEligibilityStates.EligibleNow &&
                    orderedEntries[i].TotalEligibleCount.HasValue)
                {
                    totalReady = Math.Min(SnapshotConstants.MaxTroopCount, totalReady + orderedEntries[i].TotalEligibleCount.Value);
                }
            }

            var captureStatus = truncated || diagnostics.Count > 0
                ? WorldContextCaptureStatus.Partial
                : WorldContextCaptureStatus.Complete;

            return new PartyUpgradeSnapshot
            {
                CaptureStatus = captureStatus,
                PlayerGold = normalizedGold,
                TotalUpgradeReadyCount = totalReady,
                Entries = Array.AsReadOnly(orderedEntries),
                DiagnosticCodes = Array.AsReadOnly(diagnostics.ToArray())
            };
        }

        private static string EvaluateTargetEligibility(
            RawPartyUpgradeTarget target,
            int? xpReadyCount,
            int? reqGold,
            int? playerGold,
            int stackCount,
            out int? eligibleCount)
        {
            eligibleCount = null;

            // Missing XP visibility means we cannot fabricate eligibility unless the game explicitly tells us false.
            if (!xpReadyCount.HasValue && !target.CanPartyUpgradeToTarget.HasValue)
            {
                return PartyUpgradeEligibilityStates.UnknownEligibility;
            }

            // Explicit insufficient XP check (takes priority when XP is known to be 0 ready).
            if (xpReadyCount.HasValue && xpReadyCount.Value <= 0)
            {
                eligibleCount = 0;
                return PartyUpgradeEligibilityStates.InsufficientExperience;
            }

            // If we have XP ready (or unknown XP with explicit CanPartyUpgradeToTarget), verify perks, items, and gold.
            var missingPerk = target.HasRequiredPerks.HasValue && !target.HasRequiredPerks.Value;
            var missingItems = target.HasRequiredItems.HasValue && !target.HasRequiredItems.Value;
            var goldAffordable = (int?)null;
            if (reqGold.HasValue && playerGold.HasValue)
            {
                goldAffordable = reqGold.Value == 0 ? stackCount : Math.Min(stackCount, playerGold.Value / reqGold.Value);
            }
            var missingGold = goldAffordable.HasValue && goldAffordable.Value <= 0;

            if (missingPerk || missingItems || missingGold)
            {
                eligibleCount = 0;
                return PartyUpgradeEligibilityStates.MissingResources;
            }

            if (target.CanPartyUpgradeToTarget.HasValue && !target.CanPartyUpgradeToTarget.Value)
            {
                eligibleCount = 0;
                return xpReadyCount.HasValue && xpReadyCount.Value > 0
                    ? PartyUpgradeEligibilityStates.MissingResources
                    : PartyUpgradeEligibilityStates.InsufficientExperience;
            }

            if (!xpReadyCount.HasValue)
            {
                return PartyUpgradeEligibilityStates.UnknownEligibility;
            }

            var limit = xpReadyCount.Value;
            if (goldAffordable.HasValue)
            {
                limit = Math.Min(limit, goldAffordable.Value);
            }
            if (!string.IsNullOrWhiteSpace(target.RequiredItemCategoryId) && target.AvailableRequiredItemCount.HasValue)
            {
                limit = Math.Min(limit, target.AvailableRequiredItemCount.Value);
            }

            limit = Math.Max(0, Math.Min(stackCount, limit));
            eligibleCount = limit;
            return limit > 0
                ? PartyUpgradeEligibilityStates.EligibleNow
                : PartyUpgradeEligibilityStates.MissingResources;
        }

        private static int? NormalizeGold(int? gold) =>
            gold.HasValue && gold.Value >= 0 ? gold : null;

        private static void AddDiagnosticOnce(List<string> list, string code)
        {
            if (list.Count < SnapshotConstants.MaxRosterDiagnosticCodes && !list.Contains(code))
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
