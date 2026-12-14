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
    }
}
