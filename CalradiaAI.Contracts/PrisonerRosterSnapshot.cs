using System;
using System.Collections.Generic;

namespace CalradiaAI.Contracts
{
    /// <summary>
    /// Indicates how completely the main party's prisoner roster was captured for a V3 campaign snapshot.
    /// </summary>
    public enum PrisonerRosterCaptureStatus
    {
        Complete = 0,
        Partial = 1,
        Unavailable = 2
    }

    public static class PrisonerRosterCaptureStatuses
    {
        public const string Complete = "Complete";
        public const string Partial = "Partial";
        public const string Unavailable = "Unavailable";

        public static bool TryParse(string? value, out PrisonerRosterCaptureStatus status)
        {
            if (string.Equals(value, Complete, StringComparison.Ordinal))
            {
                status = PrisonerRosterCaptureStatus.Complete;
                return true;
            }

            if (string.Equals(value, Partial, StringComparison.Ordinal))
            {
                status = PrisonerRosterCaptureStatus.Partial;
                return true;
            }

            if (string.Equals(value, Unavailable, StringComparison.Ordinal))
            {
                status = PrisonerRosterCaptureStatus.Unavailable;
                return true;
            }

            status = default;
            return false;
        }

        public static string ToWireString(PrisonerRosterCaptureStatus status)
        {
            switch (status)
            {
                case PrisonerRosterCaptureStatus.Complete:
                    return Complete;
                case PrisonerRosterCaptureStatus.Partial:
                    return Partial;
                case PrisonerRosterCaptureStatus.Unavailable:
                    return Unavailable;
                default:
                    throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported PrisonerRosterCaptureStatus value.");
            }
        }

        public static bool IsDefined(PrisonerRosterCaptureStatus status) =>
            status == PrisonerRosterCaptureStatus.Complete ||
            status == PrisonerRosterCaptureStatus.Partial ||
            status == PrisonerRosterCaptureStatus.Unavailable;
    }

    /// <summary>
    /// Standard machine-readable diagnostic codes for V3 prisoner roster capture conditions.
    /// </summary>
    public static class PrisonerRosterDiagnosticCodes
    {
        public const string PrisonerEntryStringIdMissing = "PrisonerEntryStringIdMissing";
        public const string PrisonerEntryCountInvalid = "PrisonerEntryCountInvalid";
        public const string PrisonerEntryAggregationOverflow = "PrisonerEntryAggregationOverflow";
        public const string PrisonerEntrySkipped = "PrisonerEntrySkipped";
        public const string PrisonerCaptureIncomplete = "PrisonerCaptureIncomplete";
        public const string PrisonerCaptureUnavailable = "PrisonerCaptureUnavailable";
        public const string PrisonerHeroIdentityConflict = "PrisonerHeroIdentityConflict";
    }

    /// <summary>
    /// Represents one aggregated prisoner stack held by the player's main party.
    /// Kept strictly separate from regular party members; display names are omitted and resolved via GameData.
    /// </summary>
    public sealed class PrisonerRosterEntry
    {
        /// <summary>
        /// Canonical Bannerlord CharacterObject StringId (ordinal, case-sensitive).
        /// </summary>
        public string TroopStringId { get; set; } = string.Empty;

        /// <summary>
        /// Total prisoners of this troop type held in the player's main party (must be >= 1 when emitted).
        /// </summary>
        public int Count { get; set; }

        /// <summary>
        /// Runtime Hero identity flag captured from Bannerlord CharacterObject.IsHero (present in schemaVersion 4 only).
        /// </summary>
        public bool IsHero { get; set; }

        /// <summary>
        /// Optional runtime Hero display name captured from Bannerlord Hero.Name (present in schemaVersion 4 and 5; null for non-Hero entries).
        /// </summary>
        public string? RuntimeDisplayName { get; set; }

        /// <summary>
        /// Optional runtime Hero culture StringId captured from Bannerlord Hero.Culture.StringId (present in schemaVersion 5 only; null for non-Hero entries).
        /// </summary>
        public string? RuntimeCultureId { get; set; }
    }

    /// <summary>
    /// Detailed prisoner roster payload carried independently on V3 <see cref="CampaignSnapshot"/> instances.
    /// </summary>
    public sealed class PrisonerRosterSnapshot
    {
        public PrisonerRosterCaptureStatus CaptureStatus { get; set; } = PrisonerRosterCaptureStatus.Unavailable;
        public IReadOnlyList<PrisonerRosterEntry> Entries { get; set; } = Array.Empty<PrisonerRosterEntry>();
        public int CapturedTotalCount { get; set; }
        public IReadOnlyList<string> DiagnosticCodes { get; set; } = Array.Empty<string>();
    }
}
