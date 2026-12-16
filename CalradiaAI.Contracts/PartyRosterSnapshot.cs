using System;
using System.Collections.Generic;

namespace CalradiaAI.Contracts
{
    /// <summary>
    /// Indicates how completely the party member roster was captured for a V2 campaign snapshot.
    /// </summary>
    public enum PartyRosterCaptureStatus
    {
        Complete = 0,
        Partial = 1,
        Unavailable = 2
    }

    public static class PartyRosterCaptureStatuses
    {
        public const string Complete = "Complete";
        public const string Partial = "Partial";
        public const string Unavailable = "Unavailable";

        public static bool TryParse(string? value, out PartyRosterCaptureStatus status)
        {
            if (string.Equals(value, Complete, StringComparison.Ordinal))
            {
                status = PartyRosterCaptureStatus.Complete;
                return true;
            }

            if (string.Equals(value, Partial, StringComparison.Ordinal))
            {
                status = PartyRosterCaptureStatus.Partial;
                return true;
            }

            if (string.Equals(value, Unavailable, StringComparison.Ordinal))
            {
                status = PartyRosterCaptureStatus.Unavailable;
                return true;
            }

            status = default;
            return false;
        }

        public static string ToWireString(PartyRosterCaptureStatus status)
        {
            switch (status)
            {
                case PartyRosterCaptureStatus.Complete:
                    return Complete;
                case PartyRosterCaptureStatus.Partial:
                    return Partial;
                case PartyRosterCaptureStatus.Unavailable:
                    return Unavailable;
                default:
                    throw new ArgumentOutOfRangeException(nameof(status), status, "Unsupported PartyRosterCaptureStatus value.");
            }
        }

        public static bool IsDefined(PartyRosterCaptureStatus status) =>
            status == PartyRosterCaptureStatus.Complete ||
            status == PartyRosterCaptureStatus.Partial ||
            status == PartyRosterCaptureStatus.Unavailable;
    }

    /// <summary>
    /// Standard machine-readable diagnostic codes for V2 roster capture conditions.
    /// </summary>
    public static class PartyRosterDiagnosticCodes
    {
        public const string RosterEntryStringIdMissing = "RosterEntryStringIdMissing";
        public const string RosterEntryCountInvalid = "RosterEntryCountInvalid";
        public const string RosterEntryAggregationOverflow = "RosterEntryAggregationOverflow";
        public const string RosterEntrySkipped = "RosterEntrySkipped";
        public const string RosterCaptureIncomplete = "RosterCaptureIncomplete";
        public const string RosterCaptureUnavailable = "RosterCaptureUnavailable";
        public const string RosterHeroIdentityConflict = "RosterHeroIdentityConflict";
    }

    /// <summary>
    /// Represents one aggregated troop stack in the player's main party member roster.
    /// Prisoners are excluded; display names are intentionally omitted and resolved via GameData.
    /// </summary>
    public sealed class PartyRosterEntry
    {
        /// <summary>
        /// Canonical Bannerlord CharacterObject StringId (ordinal, case-sensitive).
        /// </summary>
        public string TroopStringId { get; set; } = string.Empty;

        /// <summary>
        /// Total members of this troop type in the main party, including wounded members.
        /// </summary>
        public int Count { get; set; }

        /// <summary>
        /// Wounded subset of <see cref="Count"/> (0 &lt;= WoundedCount &lt;= Count).
        /// </summary>
        public int WoundedCount { get; set; }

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

        /// <summary>
        /// Derives healthy member count without adding a redundant serialized property.
        /// </summary>
        public int GetHealthyCount() => Count - WoundedCount;
    }

    /// <summary>
    /// Detailed party member roster payload carried by V2 <see cref="CampaignSnapshot"/> instances.
    /// </summary>
    public sealed class PartyRosterSnapshot
    {
        public PartyRosterCaptureStatus CaptureStatus { get; set; } = PartyRosterCaptureStatus.Unavailable;
        public IReadOnlyList<PartyRosterEntry> Entries { get; set; } = Array.Empty<PartyRosterEntry>();
        public int CapturedTotalCount { get; set; }
        public int CapturedWoundedCount { get; set; }
        public IReadOnlyList<string> DiagnosticCodes { get; set; } = Array.Empty<string>();
    }
}
