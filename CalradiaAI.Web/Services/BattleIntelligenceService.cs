using System.Globalization;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Contracts;
using CalradiaAI.GameData.Queries;
using CalradiaAI.Web.Models;

namespace CalradiaAI.Web.Services;

public interface IBattleIntelligenceService
{
    AdvisorBattleContext? AnalyzeForQuestion(
        string question,
        DashboardState state,
        DateTimeOffset utcNow);
}

/// <summary>
/// Deterministic live battle intelligence service.
/// Reads immutable V8 <see cref="LiveBattleSnapshot"/> telemetry from <see cref="SnapshotStore"/>,
/// strictly separates campaign-level total forces from currently deployed battlefield units for both
/// friendly and enemy sides, tracks snapshot freshness and missing fields, and formats a concise Turkish
/// evidence summary for F10. Never issues battle commands or fabricates enemy data.
/// </summary>
public sealed class BattleIntelligenceService : IBattleIntelligenceService
{
    private static readonly string[] BattleKeywords =
    [
        "icinde bulundugum savas", "bu savasi", "bu savasta", "savasi nasil kazan", "savas meydan",
        "muharebe", "dusman ordusu", "dusman tarafinda", "dusmanin suvari", "dusman suvari",
        "suvarilerini nasil durdur", "suvarisini nasil", "okcularimi nereye", "piyadelerimi nereye",
        "piyadelerimi hangi formasyon", "formasyonda tutmaliyim", "savastaki kayiplar", "kayiplarimiz",
        "dusman takviye", "takviyeleri ne durumda", "konuslanmis", "sahada kac"
    ];

    private static readonly string[] StrategicBattleKeywords =
    [
        "nasil kazan", "nasil durdur", "etkisiz hale", "nereye yerlestir", "hangi formasyon",
        "en guclu taraf", "en guclu birlik", "taktik", "strateji", "nasil yen", "kanat"
    ];

    public AdvisorBattleContext? AnalyzeForQuestion(
        string question,
        DashboardState state,
        DateTimeOffset utcNow)
    {
        if (string.IsNullOrWhiteSpace(question))
        {
            return null;
        }

        var folded = TurkishTextNormalizer.FoldDiacritics(question);
        var snapshot = state.HasSnapshot ? state.Snapshot : null;
        var battle = snapshot?.BattleContext;
        var hasExplicitBattleKeyword = ContainsAny(folded, BattleKeywords);
        var hasStrategicBattleKeyword = ContainsAny(folded, StrategicBattleKeywords);

        // Activate when the user asks a battle question OR when inside an active battle and asking tactical questions.
        if (!hasExplicitBattleKeyword && !(battle is not null && hasStrategicBattleKeyword))
        {
            return null;
        }

        var isStrategic = hasStrategicBattleKeyword ||
                          (!folded.Contains("kac", StringComparison.Ordinal) &&
                           !folded.Contains("kayip", StringComparison.Ordinal) &&
                           !folded.Contains("takviye", StringComparison.Ordinal));

        if (snapshot is null)
        {
            return new AdvisorBattleContext(
                HasBattleIntent: true,
                IsStrategicBattleQuestion: isStrategic,
                IsActiveBattle: false,
                CaptureStatus: "noActiveCampaign",
                BattleId: null,
                SnapshotCapturedAtUtc: null,
                SnapshotAgeSeconds: null,
                IsSnapshotStale: false,
                MissionMode: null,
                BattleType: null,
                SceneName: null,
                TerrainType: null,
                SettlementName: null,
                PlayerSide: BattleSides.Unknown,
                BattleSize: null,
                IsDeploymentOver: null,
                MissionTimeSeconds: null,
                FriendlySide: null,
                EnemySide: null,
                MissingFieldsTr: ["Aktif kampanya ve muharebe oturumu"],
                StatusMessageTr: "Aktif oyun veya muharebe bağlantısı yok.",
                TransparencySummaryTr: "Muharebe: Aktif bağlantı yok.");
        }

        if (battle is null)
        {
            return new AdvisorBattleContext(
                HasBattleIntent: true,
                IsStrategicBattleQuestion: isStrategic,
                IsActiveBattle: false,
                CaptureStatus: "unavailable",
                BattleId: null,
                SnapshotCapturedAtUtc: snapshot.CapturedAtUtc,
                SnapshotAgeSeconds: Math.Max(0.0, Math.Round((utcNow - snapshot.CapturedAtUtc).TotalSeconds, 1)),
                IsSnapshotStale: state.IsStale,
                MissionMode: null,
                BattleType: null,
                SceneName: null,
                TerrainType: null,
                SettlementName: null,
                PlayerSide: BattleSides.Unknown,
                BattleSize: null,
                IsDeploymentOver: null,
                MissionTimeSeconds: null,
                FriendlySide: null,
                EnemySide: null,
                MissingFieldsTr: [snapshot.SchemaVersion < SnapshotConstants.SchemaVersionV8
                    ? $"Canlı muharebe telemetrisi (GameBridge V8 gerekli; mevcut V{snapshot.SchemaVersion})"
                    : "Aktif muharebe sahnesi (oyuncu şu an sefer haritasında)"],
                StatusMessageTr: snapshot.SchemaVersion < SnapshotConstants.SchemaVersionV8
                    ? $"Canlı muharebe verisi bu snapshot sürümünde (V{snapshot.SchemaVersion}) bulunmuyor; GameBridge V8 gerekir."
                    : "Şu anda aktif bir muharebe tespit edilmedi (sefer haritasındasın).",
                TransparencySummaryTr: "Muharebe: Aktif savaş tespit edilmedi.");
        }

        var capturedAt = battle.CapturedAtUtc == default ? snapshot.CapturedAtUtc : battle.CapturedAtUtc;
        var ageSeconds = Math.Max(0.0, Math.Round((utcNow - capturedAt).TotalSeconds, 1));
        var isStale = state.IsStale || ageSeconds >= 10.0;

        var friendly = MapSide(battle.FriendlySide);
        var enemy = MapSide(battle.EnemySide);

        var missing = new List<string>();
        if (friendly is null) missing.Add("Dost taraf muharebe verisi");
        else
        {
            if (!friendly.CampaignStartingHealthyCount.HasValue && !friendly.CampaignCurrentTroopCount.HasValue) missing.Add("Dost sefer toplam gücü");
            if (!friendly.DeployedActiveCount.HasValue) missing.Add("Dost sahada konuşlu sayı");
            if (friendly.Formations.Count == 0) missing.Add("Dost formasyon dağılımı");
        }

        if (enemy is null) missing.Add("Düşman tarafı muharebe verisi");
        else
        {
            if (!enemy.CampaignStartingHealthyCount.HasValue && !enemy.CampaignCurrentTroopCount.HasValue) missing.Add("Düşman sefer toplam gücü");
            if (!enemy.DeployedActiveCount.HasValue) missing.Add("Düşman sahada konuşlu sayı");
            if (enemy.Formations.Count == 0) missing.Add("Düşman formasyon dağılımı");
        }

        if (string.IsNullOrWhiteSpace(battle.TerrainType)) missing.Add("Arazi türü");

        var fCamp = FormatOptInt(friendly?.CampaignStartingHealthyCount ?? friendly?.CampaignCurrentTroopCount);
        var eCamp = FormatOptInt(enemy?.CampaignStartingHealthyCount ?? enemy?.CampaignCurrentTroopCount);
        var fDep = FormatOptInt(friendly?.DeployedActiveCount);
        var eDep = FormatOptInt(enemy?.DeployedActiveCount);
        var fReinf = FormatOptInt(friendly?.RemainingReinforcementsCount);
        var eReinf = FormatOptInt(enemy?.RemainingReinforcementsCount);
        var fCas = FormatOptInt(friendly?.TotalCasualtiesCount);
        var eCas = FormatOptInt(enemy?.TotalCasualtiesCount);
        var staleTag = isStale ? " [güncel değil]" : string.Empty;
        var missingTag = missing.Count > 0 ? $" · Eksik: {string.Join(", ", missing.Take(3))}" : string.Empty;

        var transparency =
            $"Muharebe ({TranslateBattleTypeTr(battle.BattleType)} · {ageSeconds.ToString("F1", CultureInfo.InvariantCulture)} sn önce{staleTag}): " +
            $"Sefer Toplam Dost {fCamp} vs Düşman {eCamp} · Sahada Dost {fDep} vs Düşman {eDep} · Takviye {fReinf}/{eReinf} · Kayıp {fCas}/{eCas}{missingTag}";

        var statusMsg = $"Aktif muharebe yakalandı ({TranslateBattleTypeTr(battle.BattleType)}, Oyuncu={TranslateSideTr(battle.PlayerSide)}, veri {ageSeconds.ToString("F1", CultureInfo.InvariantCulture)} sn önce).";

        return new AdvisorBattleContext(
            HasBattleIntent: true,
            IsStrategicBattleQuestion: isStrategic,
            IsActiveBattle: true,
            CaptureStatus: WorldContextCaptureStatuses.ToWireString(battle.CaptureStatus),
            BattleId: battle.BattleId,
            SnapshotCapturedAtUtc: capturedAt,
            SnapshotAgeSeconds: ageSeconds,
            IsSnapshotStale: isStale,
            MissionMode: battle.MissionMode,
            BattleType: battle.BattleType,
            SceneName: battle.SceneName,
            TerrainType: battle.TerrainType,
            SettlementName: battle.SettlementName,
            PlayerSide: battle.PlayerSide,
            BattleSize: battle.BattleSize,
            IsDeploymentOver: battle.IsDeploymentOver,
            MissionTimeSeconds: battle.MissionTimeSeconds,
            FriendlySide: friendly,
            EnemySide: enemy,
            MissingFieldsTr: Array.AsReadOnly(missing.ToArray()),
            StatusMessageTr: statusMsg,
            TransparencySummaryTr: transparency);
    }

    private static AdvisorBattleSideSummary? MapSide(BattleSideSnapshot? side)
    {
        if (side is null) return null;

        var formations = side.Formations
            .Select(f => new AdvisorBattleFormationSummary(
                FormationClass: f.FormationClass,
                FormationClassTr: TranslateFormationClassTr(f.FormationClass),
                UnitCount: f.UnitCount,
                ArrangementOrder: f.ArrangementOrder,
                MovementOrder: f.MovementOrder,
                FiringOrder: f.FiringOrder,
                ShieldRatio: f.ShieldRatio,
                FormationPower: f.FormationPower,
                CasualtyRatio: f.CasualtyRatio,
                IsUnderRangedAttack: f.IsUnderRangedAttack,
                IsUnderCavalryCharge: f.IsUnderCavalryCharge))
            .ToArray();

        return new AdvisorBattleSideSummary(
            SideRole: side.SideRole,
            CommanderName: side.CommanderName,
            FactionName: side.FactionName,
            ParticipatingPartyCount: side.ParticipatingPartyCount,
            CampaignStartingHealthyCount: side.CampaignStartingHealthyCount,
            CampaignCurrentTroopCount: side.CampaignCurrentTroopCount,
            CampaignStrengthRatio: side.CampaignStrengthRatio,
            DeployedActiveCount: side.DeployedActiveCount,
            RemainingReinforcementsCount: side.RemainingReinforcementsCount,
            IsReinforcementEnabled: side.IsReinforcementEnabled,
            IsSideDepleted: side.IsSideDepleted,
            DeployedInfantryCount: side.DeployedInfantryCount,
            DeployedRangedCount: side.DeployedRangedCount,
            DeployedCavalryCount: side.DeployedCavalryCount,
            DeployedHorseArcherCount: side.DeployedHorseArcherCount,
            DeployedOtherCount: side.DeployedOtherCount,
            KilledCount: side.KilledCount,
            WoundedCount: side.WoundedCount,
            RoutedCount: side.RoutedCount,
            TotalCasualtiesCount: side.TotalCasualtiesCount,
            Formations: Array.AsReadOnly(formations));
    }

    private static string TranslateFormationClassTr(string? cls) => cls switch
    {
        "Infantry" or "HeavyInfantry" => "Piyade",
        "Ranged" or "Skirmisher" => "Okçu",
        "Cavalry" or "LightCavalry" or "HeavyCavalry" => "Süvari",
        "HorseArcher" => "Atlı Okçu",
        "General" or "Bodyguard" => "Komutan / Muhafız",
        _ => cls ?? "Bilinmiyor"
    };

    private static string TranslateBattleTypeTr(string? type) => type switch
    {
        "FieldBattle" => "Meydan Muharebesi",
        "Siege" => "Kuşatma",
        "SallyOut" => "Huruc / Çıkış",
        "Raid" => "Köy Baskını",
        "Hideout" => "Sığınak Baskını",
        _ => type ?? "Muharebe"
    };

    private static string TranslateSideTr(string? side) => side switch
    {
        BattleSides.Attacker => "Saldıran",
        BattleSides.Defender => "Savunan",
        _ => "Bilinmiyor"
    };

    private static string FormatOptInt(int? val) =>
        val.HasValue ? val.Value.ToString(CultureInfo.InvariantCulture) : "yok";

    private static bool ContainsAny(string haystack, string[] needles)
    {
        for (var i = 0; i < needles.Length; i++)
        {
            if (haystack.Contains(needles[i], StringComparison.Ordinal)) return true;
        }
        return false;
    }
}
