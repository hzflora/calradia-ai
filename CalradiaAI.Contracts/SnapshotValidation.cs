using System;
using System.Collections.Generic;

namespace CalradiaAI.Contracts
{
    public static class SnapshotConstants
    {
        public const int SupportedSchemaVersion = 1;
        public const int MaxPayloadBytes = 16 * 1024;
        public const int MaxSessionIdLength = 64;
        public const int MaxNameLength = 80;
        public const int MaxCultureLength = 64;
        // Bannerlord Hero.Gold is System.Int32; allow the full non-negative Int32 range without artificial capping.
        public const int MaxGold = int.MaxValue;
        public const int MaxTroopCount = 100_000;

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
                errors.Add("Snapshot gövdesi boş olamaz.");
                return new SnapshotValidationResult(errors);
            }

            if (snapshot.SchemaVersion != SnapshotConstants.SupportedSchemaVersion)
            {
                errors.Add($"Desteklenmeyen schemaVersion değeri: {snapshot.SchemaVersion}. Desteklenen sürüm: {SnapshotConstants.SupportedSchemaVersion}.");
            }

            ValidateSessionId(snapshot.SessionId, errors);
            ValidateTimestamp(snapshot.CapturedAtUtc, utcNow, errors);

            if (!SnapshotConstants.IsValidSource(snapshot.Source))
            {
                errors.Add("source alanı yalnızca 'demo' veya 'gameBridge' olabilir.");
            }

            if (!SnapshotConstants.IsValidGameState(snapshot.GameState))
            {
                errors.Add("gameState alanı geçerli bir oyun durumu değil.");
            }

            ValidateOptionalText(snapshot.PlayerName, "playerName", SnapshotConstants.MaxNameLength, errors);
            ValidateOptionalText(snapshot.ClanName, "clanName", SnapshotConstants.MaxNameLength, errors);
            ValidateOptionalText(snapshot.Culture, "culture", SnapshotConstants.MaxCultureLength, errors);

            if (snapshot.Gold.HasValue && (snapshot.Gold.Value < 0 || snapshot.Gold.Value > SnapshotConstants.MaxGold))
            {
                errors.Add($"gold alanı 0 ile {SnapshotConstants.MaxGold} arasında olmalıdır.");
            }

            if (snapshot.TroopCount.HasValue && (snapshot.TroopCount.Value < 0 || snapshot.TroopCount.Value > SnapshotConstants.MaxTroopCount))
            {
                errors.Add($"troopCount alanı 0 ile {SnapshotConstants.MaxTroopCount} arasında olmalıdır.");
            }

            return new SnapshotValidationResult(errors);
        }

        private static void ValidateSessionId(string? sessionId, List<string> errors)
        {
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                errors.Add("sessionId alanı zorunludur.");
                return;
            }

            if (sessionId!.Length > SnapshotConstants.MaxSessionIdLength)
            {
                errors.Add($"sessionId en fazla {SnapshotConstants.MaxSessionIdLength} karakter olabilir.");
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
                    errors.Add("sessionId yalnızca harf, rakam ve '-', '_', '.' karakterlerini içerebilir.");
                    return;
                }
            }
        }

        private static void ValidateTimestamp(DateTimeOffset capturedAtUtc, DateTimeOffset utcNow, List<string> errors)
        {
            if (capturedAtUtc == default)
            {
                errors.Add("capturedAtUtc alanı zorunludur ve geçerli bir UTC zaman damgası olmalıdır.");
                return;
            }

            if (capturedAtUtc < SnapshotConstants.MinimumValidTimestampUtc)
            {
                errors.Add("capturedAtUtc geçersiz bir geçmiş tarih içeriyor.");
                return;
            }

            if (capturedAtUtc > utcNow.Add(SnapshotConstants.MaxFutureClockSkew))
            {
                errors.Add("capturedAtUtc gelecekte bir zaman damgası olamaz.");
                return;
            }

            if (utcNow - capturedAtUtc > SnapshotConstants.MaxPastTimestampAge)
            {
                errors.Add("capturedAtUtc çok eski (24 saatten daha eski zaman damgası reddedildi).");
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
                errors.Add($"{fieldName} boş metin olamaz; değer yoksa null gönderilmelidir.");
                return;
            }

            if (value.Length > maxLength)
            {
                errors.Add($"{fieldName} en fazla {maxLength} karakter olabilir.");
                return;
            }

            for (var i = 0; i < value.Length; i++)
            {
                if (char.IsControl(value[i]))
                {
                    errors.Add($"{fieldName} kontrol karakteri içeremez.");
                    return;
                }
            }
        }
    }
}
