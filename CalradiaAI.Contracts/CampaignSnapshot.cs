using System;

namespace CalradiaAI.Contracts
{
    public sealed class CampaignSnapshot
    {
        public int SchemaVersion { get; set; }
        public string SessionId { get; set; } = string.Empty;
        public DateTimeOffset CapturedAtUtc { get; set; }
        public string Source { get; set; } = string.Empty;
        public string GameState { get; set; } = string.Empty;
        public string? PlayerName { get; set; }
        public string? ClanName { get; set; }
        public string? Culture { get; set; }
        public int? Gold { get; set; }
        public int? TroopCount { get; set; }

        /// <summary>
        /// Detailed party member roster (present for schemaVersion 2 and 3; must remain null and omitted from JSON for schemaVersion 1).
        /// </summary>
        public PartyRosterSnapshot? Roster { get; set; }

        /// <summary>
        /// Separate prisoner roster held by the player's main party (present for schemaVersion 3+; must remain null and omitted from JSON for schemaVersion 1 and 2).
        /// </summary>
        public PrisonerRosterSnapshot? PrisonerRoster { get; set; }

        /// <summary>
        /// Live campaign world, diplomacy, player/allied army strength, and global fortified settlement snapshot
        /// (present for schemaVersion 6+; must remain null and omitted from JSON for schemaVersion 1-5).
        /// </summary>
        public WorldContextSnapshot? WorldContext { get; set; }

        /// <summary>
        /// Live player party troop upgrade eligibility and resource readiness (present for schemaVersion 8+;
        /// must remain null and omitted from JSON for schemaVersion 1-7).
        /// </summary>
        public PartyUpgradeSnapshot? PartyUpgrades { get; set; }

        /// <summary>
        /// Live prisoner recruitment readiness and verified hourly conformity rate (present for schemaVersion 8+;
        /// must remain null and omitted from JSON for schemaVersion 1-7).
        /// </summary>
        public PrisonerRecruitmentSnapshot? PrisonerRecruitment { get; set; }

        /// <summary>
        /// Immutable active battlefield telemetry separating campaign force totals from currently deployed agents
        /// for both friendly and enemy sides (present for schemaVersion 8+ when in an active combat battle;
        /// null on the campaign map and must remain null/omitted for schemaVersion 1-7).
        /// </summary>
        public LiveBattleSnapshot? BattleContext { get; set; }
    }
}
