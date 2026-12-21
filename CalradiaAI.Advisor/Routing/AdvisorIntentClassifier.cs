using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Providers;

namespace CalradiaAI.Advisor.Routing;

/// <summary>
/// Pure, deterministic, zero-LLM structured intent classifier for CalradiaAI.
/// Inspects the Turkish user question, already-retrieved deterministic campaign/GameData/settlement
/// context, and optional previous-turn intent metadata so <see cref="AdvisorModelRouter"/> can route
/// between Gemma 4 26B A4B (primary strategic advisor) and Gemini 3.5 Flash-Lite (fast advisor)
/// with full transparency and zero extra latency.
/// </summary>
public static class AdvisorIntentClassifier
{
    public const double StrategicConfidenceThreshold = 0.60;

    private static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");

    private static readonly Regex MultiEntitySeparatorRegex = new(
        @"(?:/|\\|\bveya\b|\bya da\b|\bvs\.?\b|\bile\b.*\bkarşılaştır|\bve\b.*\bkarşılaştır)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly string[] PartyUpgradeAvailabilityPhrases =
    [
        "yükseltmeye hazır",
        "yukseltmeye hazir",
        "terfiye hazır",
        "terfiye hazir",
        "yükseltebilirim",
        "yukseltebilirim",
        "yükseltebileceğim",
        "yukseltebilecegim",
        "terfi ettirebilirim",
        "yükseltme seçeneklerim",
        "yukseltme seceneklerim",
        "yükseltme önceli",
        "yukseltme onceli",
        "yükseltmeye öncelik",
        "yukseltmeye oncelik"
    ];

    private static readonly string[] PrisonerRecruitmentPhrases =
    [
        "esirlerim",
        "esirlerden",
        "esirleri",
        "esirler",
        "esir ",
        "tutsağım",
        "tutsaklar",
        "tutsak "
    ];

    private static readonly string[] PrisonerRecruitActionPhrases =
    [
        "katabilirim",
        "katılabilir",
        "katilabilir",
        "katılmaya hazır",
        "katilmaya hazir",
        "alabilirim",
        "alınabilir",
        "alinabilir",
        "almalıyım",
        "almaliyim",
        "katmalıyım",
        "katmaliyim",
        "bekletmeliyim",
        "hangi askerler var",
        "hangileri hazır",
        "hangileri hazir"
    ];

    private static readonly string[] BattleContextPhrases =
    [
        "içinde bulunduğum savaş",
        "icinde bulundugum savas",
        "bu savaşı",
        "bu savasi",
        "bu savaşta",
        "bu savasta",
        "savaşı nasıl kazan",
        "savasi nasil kazan",
        "savaş meydan",
        "savas meydan",
        "muharebe",
        "düşman ordusu",
        "dusman ordusu",
        "düşman tarafında",
        "dusman tarafinda",
        "düşmanın süvari",
        "dusmanin suvari",
        "düşman süvari",
        "dusman suvari",
        "süvarilerini nasıl durdur",
        "suvarilerini nasil durdur",
        "süvarisini nasıl",
        "suvarisini nasil",
        "okçularımı nereye",
        "okcularimi nereye",
        "piyadelerimi nereye",
        "piyadelerimi hangi formasyon",
        "formasyonda tutmalıyım",
        "formasyonda tutmaliyim",
        "savaştaki kayıplar",
        "savastaki kayiplar",
        "kayıplarımız",
        "kayiplarimiz",
        "düşman takviye",
        "dusman takviye",
        "takviyeleri ne durumda",
        "konuşlanmış",
        "konuslanmis",
        "sahada kaç",
        "sahada kac",
        "kaç askeri kaldı",
        "kac askeri kaldi",
        "düşman atlı",
        "dusman atli",
        "hücum mu",
        "hucum mu",
        "savunmada mı",
        "savunmada mi"
    ];

    private static readonly string[] BattleStrategicPhrases =
    [
        "nasıl kazanırım",
        "nasil kazanirim",
        "nasıl kazanabiliriz",
        "nasil kazanabiliriz",
        "savaşı nasıl kazan",
        "savasi nasil kazan",
        "nasıl durdur",
        "nasil durdur",
        "etkisiz hale",
        "nereye yerleştir",
        "nereye yerlestir",
        "pozisyon almalıyım",
        "pozisyon almaliyim",
        "hücum mu",
        "hucum mu",
        "savunmada mı",
        "savunmada mi",
        "hangi formasyon",
        "en güçlü taraf",
        "en guclu taraf",
        "en güçlü birlik",
        "en guclu birlik",
        "taktik",
        "strateji",
        "nasıl yen",
        "nasil yen",
        "kanat",
        "saldırı planı",
        "savunma planı"
    ];

    private static readonly string[] StrategicPrioritizationPhrases =
    [
        "öncelik",
        "oncelik",
        "önceliğ",
        "oncelig",
        "güçlendirmek için",
        "guclendirmek icin",
        "güçlendir",
        "guclendir",
        "daha dengeli",
        "dengeli olur",
        "dengelemek için",
        "dengelemek icin",
        "kompozisyonumu",
        "kompozisyonunu",
        "nasıl geliştirmeliyim",
        "nasil gelistirmeliyim",
        "bekletmeliyim",
        "tercih etmeliyim",
        "seçmeliyim",
        "secmeliyim",
        "almalıyım",
        "almaliyim",
        "yükseltmeliyim",
        "yukseltmeliyim"
    ];

    private static readonly string[] KingdomWarDecisionPhrases =
    [
        "savaş açmalı",
        "savas acmali",
        "savaş açayım",
        "savas acayim",
        "savaş ilan etmeli",
        "savas ilan etmeli",
        "savaşa girersek",
        "savasa girersek",
        "savaşa girmeli",
        "savasa girmeli",
        "savaşmak mantıklı",
        "savasmak mantikli",
        "savaşmak daha mantıklı",
        "savasmak daha mantikli",
        "hangi krallıkla savaş",
        "hangi krallikla savas",
        "düşmanlarımızla savaşmaya devam",
        "dusmanlarimizla savasmaya devam",
        "barış yapmalı",
        "baris yapmali",
        "barış imzalamalı",
        "baris imzalamali",
        "ateşkes",
        "ateskes",
        "ikinci cephe",
        "yeni cephe",
        "krallığımızın toplam askeri gücü",
        "kralligimizin toplam askeri gucu",
        "krallığımızın askeri gücü",
        "kralligimizin askeri gucu",
        "krallık gücü",
        "krallik gucu",
        "diplomatik durum",
        "savaşı sürdürmeli",
        "savasi surdurmeli"
    ];

    private static readonly string[] KingdomTerms =
    [
        "imparatorlu",
        "batı imparator",
        "bati imparator",
        "kuzey imparator",
        "güney imparator",
        "guney imparator",
        "vlandiya",
        "vlandia",
        "batanya",
        "battania",
        "sturgiya",
        "sturgia",
        "kuzait",
        "khuzait",
        "aseray",
        "aserai",
        "krallık",
        "krallik",
        "krallığ",
        "krallig",
        "düşmanlarımız",
        "dusmanlarimiz",
        "müttefik",
        "muttefik",
        "diplomasi"
    ];

    private static readonly string[] SiegeFeasibilityPhrases =
    [
        "saldırsam",
        "saldirsam",
        "saldırabilir",
        "saldirabilir",
        "alabilir miyim",
        "ele geçirebilir",
        "ele gecirebilir",
        "düşürebilir miyim",
        "dusurebilir miyim",
        "kuşatsam",
        "kusatsam",
        "kuşatmalı",
        "kusatmali",
        "kuşatabilir",
        "kusatabilir",
        "kuşatma yapabilir",
        "kusatma yapabilir",
        "saldırmalı",
        "saldirmali",
        "fetih edebilir",
        "fethedebilir",
        "kazanabilir miyim",
        "kazanır mıyım",
        "kazanir miyim",
        "yeterli mi",
        "yeter mi"
    ];

    private static readonly string[] StrategicRecommendationPhrases =
    [
        "zayıflık",
        "zayiflik",
        "eksiklik",
        "güçlü yön",
        "guclu yon",
        "strateji",
        "taktik",
        "tavsiye",
        " öneri",
        " oneri",
        "önerin",
        "onerin",
        "önerir",
        "onerir",
        "ne yapmalıyım",
        "ne yapmaliyim",
        "nasıl geliştirebilirim",
        "nasil gelistirebilirim",
        "nasıl güçlendirebilirim",
        "nasil guclendirebilirim",
        "nasıl dengelemeliyim",
        "nasil dengelemeliyim",
        "hangi askerleri",
        "hangi birlikleri",
        "hangi birliği",
        "hangi birligi",
        "orduma kat",
        "orduma al",
        "almalıyım",
        "almaliyim",
        "katmalıyım",
        "katmaliyim",
        "tercih etmeliyim",
        "seçmeliyim",
        "secmeliyim",
        "karşılaştır",
        "karsilastir",
        "kıyasla",
        "kiyasla",
        "hangisi daha iyi",
        "hangisini",
        "incele",
        "değerlendir",
        "degerlendir",
        "analiz et",
        "plan yap",
        "hazırlık",
        "hazirlik",
        "risk",
        "mantıklı mı",
        "mantikli mi",
        "doğru mu",
        "dogru mu",
        "geliştirmeliyim",
        "gelistirmeliyim",
        "yükseltmeliyim",
        "yukseltmeliyim"
    ];

    private static readonly string[] ArmyContextPhrases =
    [
        "ordum",
        "ordumu",
        "ordumun",
        "ordumda",
        "orduma",
        "birliğim",
        "birligim",
        "birliğimin",
        "birligimin",
        "birliğimde",
        "birligimde",
        "askerlerim",
        "askerlerimin",
        "kompozisyon",
        "rol dağılımı",
        "rol dagilimi",
        "seviye dağılımı",
        "seviye dagilimi",
        "kültür dağılımı",
        "kultur dagilimi",
        "kahramanlarım",
        "kahramanlarim",
        "yoldaşlarım",
        "yoldaslarim",
        "esirlerim",
        "esirlerimin",
        "yaralılarım",
        "yaralilarim"
    ];

    private static readonly string[] UpgradeIntentPhrases =
    [
        "yüksel",
        "yuksel",
        "terfi",
        "birlik ağac",
        "birlik agac",
        "upgrade",
        "hangi birliğe",
        "hangi birlige",
        "hangi birliklere",
        "neye dönüş",
        "neye donus",
        "gelişim yolu",
        "gelisim yolu"
    ];

    private static readonly string[] DirectLiveFactPhrases =
    [
        "kaç ",
        "kac ",
        "ne kadar",
        "sayısı",
        "sayisi",
        "kim ",
        "kimin",
        "hangi klan",
        "hangi krallık",
        "hangi krallik",
        "altınım",
        "altinim",
        "param",
        "sur seviyesi",
        "erzağı",
        "erzagi",
        "garnizonu",
        "milisi",
        "kuşatma altında mı",
        "kusatma altinda mi",
        "savaşta mıyım",
        "savasta miyim",
        "savaşta mı",
        "savasta mi",
        "neredeyim",
        "hangi şehirde",
        "hangi sehirde",
        "hangi kalede"
    ];

    private static readonly string[] SettlementTerms =
    [
        "garnizon",
        "milis",
        "sur ",
        "surları",
        "surlari",
        "kale",
        "kalesi",
        "şehir",
        "sehir",
        "şehri",
        "sehri",
        "yerleşim",
        "yerlesim",
        "erzak",
        "kuşatma",
        "kusatma"
    ];

    private static readonly string[] GameMechanicPhrases =
    [
        "nasıl yapılır",
        "nasil yapilir",
        "nasıl çalışır",
        "nasil calisir",
        "nasıl kurulur",
        "nasil kurulur",
        "nasıl kazanılır",
        "nasil kazanilir",
        "nasıl artırılır",
        "nasil artirilir",
        "nasıl alınır",
        "nasil alinir",
        "nasıl açılır",
        "nasil acilir",
        "ne işe yarar",
        "ne ise yarar",
        "nedir",
        "ne demek",
        "ne anlama gelir",
        "hangi tuş",
        "hangi tus",
        "mekaniği",
        "mekanigi",
        "kuralı",
        "kurali",
        "kalkan duvarı",
        "kalkan duvari",
        "kuşatma kulesi",
        "kusatma kulesi",
        "koçbaşı",
        "kocbasi",
        "mancınık",
        "mancinik",
        "trebuchet",
        "demircilik",
        "ticaret",
        "kervan",
        "atölye",
        "atolye",
        "nüfuz",
        "nufuz",
        "nam",
        "klan seviyesi",
        "krallık kurma",
        "krallik kurma"
    ];

    private static readonly string[] SimpleFollowUpPhrases =
    [
        "özetle",
        "ozetle",
        "kısaca",
        "kisaca",
        "kısalt",
        "kisalt",
        "madde madde",
        "tekrar et",
        "tekrar söyle",
        "tekrar soyle",
        "daha kısa",
        "daha kisa",
        "tek cümle",
        "tek cumle"
    ];

    private static readonly string[] ContextualFollowUpPrefixes =
    [
        "peki",
        "ya ",
        "veya ",
        "bunun yerine",
        "onun yerine",
        "o zaman",
        "neden",
        "niye",
        "niçin",
        "nicin",
        "devam et",
        "daha detaylı",
        "daha detayli",
        "açıklar mısın",
        "aciklar misin",
        "bunu ",
        "bunlar",
        "onlar",
        "oraya",
        "orayı",
        "orayi"
    ];

    public static AdvisorIntentClassification Classify(
        string question,
        AdvisorContextEnvelope? context = null,
        AdvisorIntentClassification? previousTurnIntent = null,
        bool hasScreenshot = false)
    {
        var raw = question?.Trim() ?? string.Empty;
        if (raw.Length == 0)
        {
            return new AdvisorIntentClassification(
                IntentType: AdvisorIntentType.Unknown,
                RequiresStaticGameData: false,
                RequiresLiveCampaignData: false,
                RequiresMultiSourceReasoning: hasScreenshot,
                ContainsMultipleEntities: false,
                ContainsAmbiguousEntities: false,
                RequiresStrategicRecommendation: false,
                ConversationComplexity: hasScreenshot ? AdvisorConversationComplexity.High : AdvisorConversationComplexity.Low,
                ClassificationConfidence: 0.25,
                RoutingReason: "Empty or unrecognized question; defaulting to fast advisor unless visual context exists.",
                EntityCount: 0,
                IsContextualFollowUp: false,
                RequiredDataSources: hasScreenshot ? "Screenshot" : "None");
        }

        var normalized = NormalizeForMatch(raw);
        var wordCount = CountWords(normalized);

        // Inspect deterministic context signals already retrieved by CalradiaAI.Web / GameData / Settlement / Kingdom / V8 services.
        var gameData = context?.GameData;
        var settlement = context?.Settlement;
        var kingdom = context?.Kingdom;
        var partyUpgrades = context?.PartyUpgrades;
        var prisonerRecruitment = context?.PrisonerRecruitment;
        var battle = context?.Battle;
        var hasActiveCampaign = context?.Campaign?.HasActiveCampaign == true;

        var hasMatchedTroops = gameData is { MatchedTroops.Count: > 0 };
        var hasUpgradeTrees = gameData is { UpgradeTrees.Count: > 0 };
        var hasMatchedCultures = gameData?.MatchedCultures is { Count: > 0 };
        var hasAmbiguousTroop = gameData is { HasAmbiguousMatches: true } ||
                                gameData is { AmbiguousMatches.Count: > 0 } ||
                                (gameData?.EntityResolutions?.Any(r =>
                                    string.Equals(r.MatchKind, "Ambiguous", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(r.MatchKind, "NotFound", StringComparison.OrdinalIgnoreCase)) ?? false);
        var hasAmbiguousSettlement = settlement is not null &&
                                     (string.Equals(settlement.ResolutionStatus, "Ambiguous", StringComparison.OrdinalIgnoreCase) ||
                                      settlement.AmbiguousCandidateNamesTr.Count > 0);
        var hasAmbiguousKingdom = kingdom is not null &&
                                  (string.Equals(kingdom.ResolutionStatus, "Ambiguous", StringComparison.OrdinalIgnoreCase) ||
                                   kingdom.AmbiguousCandidateNamesTr.Count > 0);
        var containsAmbiguousEntities = hasAmbiguousTroop || hasAmbiguousSettlement || hasAmbiguousKingdom;

        var distinctResolvedTroopCount = gameData?.MatchedTroops.Count ?? 0;
        var entityResolutionCount = gameData?.EntityResolutions?.Count ?? 0;
        var entityCount = Math.Max(distinctResolvedTroopCount, entityResolutionCount) +
                          (settlement is { CanonicalSettlementId: not null } ? 1 : 0) +
                          (kingdom is { TargetKingdom: not null } ? 1 : 0);
        var hasTreeWideKeyword = normalized.Contains("birlik ağac", StringComparison.Ordinal) ||
                                 normalized.Contains("birlik agac", StringComparison.Ordinal) ||
                                 normalized.Contains("tüm birlik", StringComparison.Ordinal) ||
                                 normalized.Contains("tum birlik", StringComparison.Ordinal);
        var containsMultipleEntities =
            distinctResolvedTroopCount > 1 ||
            entityResolutionCount > 1 ||
            hasMatchedCultures ||
            hasTreeWideKeyword ||
            MultiEntitySeparatorRegex.IsMatch(raw);

        var mentionsKingdomWarDecision = ContainsAny(normalized, KingdomWarDecisionPhrases) ||
                                         (kingdom?.IsStrategicWarDecision == true);
        var mentionsKingdom = (kingdom?.HasKingdomIntent == true) || ContainsAny(normalized, KingdomTerms);
        var mentionsSiegeFeasibility = ContainsAny(normalized, SiegeFeasibilityPhrases);
        var mentionsStrategicRecommendation = ContainsAny(normalized, StrategicRecommendationPhrases);
        var mentionsStrategicPrioritization = ContainsAny(normalized, StrategicPrioritizationPhrases);
        var mentionsArmyContext = ContainsAny(normalized, ArmyContextPhrases);
        var mentionsUpgradeIntent = ContainsAny(normalized, UpgradeIntentPhrases) || (gameData?.HasUpgradeIntent == true);
        var mentionsPartyUpgradeAvailability = ContainsAny(normalized, PartyUpgradeAvailabilityPhrases) ||
                                               (partyUpgrades?.HasPartyUpgradeIntent == true) ||
                                               (mentionsArmyContext && mentionsUpgradeIntent && !hasTreeWideKeyword);
        var mentionsPrisoner = ContainsAny(normalized, PrisonerRecruitmentPhrases) ||
                               (prisonerRecruitment?.HasPrisonerRecruitmentIntent == true);
        var mentionsPrisonerRecruitAction = ContainsAny(normalized, PrisonerRecruitActionPhrases);
        var mentionsBattle = ContainsAny(normalized, BattleContextPhrases) ||
                             (battle?.HasBattleIntent == true);
        var mentionsBattleStrategy = ContainsAny(normalized, BattleStrategicPhrases) ||
                                     (battle?.IsStrategicBattleQuestion == true);
        var mentionsDirectLiveFact = ContainsAny(normalized, DirectLiveFactPhrases);
        var mentionsSettlement = (settlement?.HasSettlementIntent == true) || ContainsAny(normalized, SettlementTerms);
        var mentionsGameMechanic = ContainsAny(normalized, GameMechanicPhrases);
        var mentionsSimpleFollowUp = ContainsAny(normalized, SimpleFollowUpPhrases);
        var startsWithContextualFollowUp = StartsWithAny(normalized, ContextualFollowUpPrefixes);
        var isShortFollowUp = previousTurnIntent is not null &&
                              (mentionsSimpleFollowUp || (startsWithContextualFollowUp && wordCount <= 8));

        // 0. Pure simple definition / terminology / mechanic question ALWAYS overrides prior strategic turn
        // and any passive background telemetry sections (e.g., asking "Kalkan Duvarı nedir?" during an active battle -> Flash-Lite!).
        var questionMentionsPartyUpgrade = ContainsAny(normalized, PartyUpgradeAvailabilityPhrases);
        var questionMentionsPrisoner = ContainsAny(normalized, PrisonerRecruitmentPhrases);
        var questionMentionsBattleStrategy = ContainsAny(normalized, BattleStrategicPhrases);
        var questionMentionsKingdomWar = ContainsAny(normalized, KingdomWarDecisionPhrases);
        if (mentionsGameMechanic &&
            !questionMentionsKingdomWar &&
            !mentionsSiegeFeasibility &&
            !questionMentionsBattleStrategy &&
            !mentionsArmyContext &&
            !mentionsStrategicRecommendation &&
            !mentionsStrategicPrioritization &&
            !questionMentionsPartyUpgrade &&
            !questionMentionsPrisoner &&
            !mentionsUpgradeIntent &&
            !hasScreenshot)
        {
            return new AdvisorIntentClassification(
                IntentType: AdvisorIntentType.GameMechanic,
                RequiresStaticGameData: false,
                RequiresLiveCampaignData: false,
                RequiresMultiSourceReasoning: false,
                ContainsMultipleEntities: false,
                ContainsAmbiguousEntities: false,
                RequiresStrategicRecommendation: false,
                ConversationComplexity: AdvisorConversationComplexity.Low,
                ClassificationConfidence: 0.94,
                RoutingReason: "Direct Bannerlord terminology or game-mechanic explanation routed to Flash-Lite.",
                EntityCount: 0,
                IsContextualFollowUp: false,
                RequiredDataSources: "None");
        }

        // 1. Simple formatting/summary follow-up stays fast even after a strategic turn.
        if (previousTurnIntent is not null && mentionsSimpleFollowUp && wordCount <= 10 && !mentionsSiegeFeasibility && !mentionsStrategicRecommendation && !mentionsBattleStrategy)
        {
            return new AdvisorIntentClassification(
                IntentType: AdvisorIntentType.FollowUp,
                RequiresStaticGameData: previousTurnIntent.RequiresStaticGameData,
                RequiresLiveCampaignData: previousTurnIntent.RequiresLiveCampaignData,
                RequiresMultiSourceReasoning: false,
                ContainsMultipleEntities: false,
                ContainsAmbiguousEntities: false,
                RequiresStrategicRecommendation: false,
                ConversationComplexity: AdvisorConversationComplexity.Low,
                ClassificationConfidence: 0.91,
                RoutingReason: "Concise summary or reformat follow-up routed to Flash-Lite.",
                EntityCount: entityCount,
                IsContextualFollowUp: true,
                RequiredDataSources: "History");
        }

        // 2a. Live Battle Tactical Analysis vs Simple Battle Fact.
        if (mentionsBattle || (battle is { IsActiveBattle: true } && mentionsBattleStrategy))
        {
            var isBattleFactOnly = !mentionsBattleStrategy &&
                                   !mentionsStrategicRecommendation &&
                                   !mentionsStrategicPrioritization &&
                                   !hasScreenshot &&
                                   (mentionsDirectLiveFact ||
                                    normalized.Contains("kayıp", StringComparison.Ordinal) ||
                                    normalized.Contains("kayip", StringComparison.Ordinal) ||
                                    normalized.Contains("takviye", StringComparison.Ordinal) ||
                                    normalized.Contains("konuşlan", StringComparison.Ordinal) ||
                                    normalized.Contains("konuslan", StringComparison.Ordinal));

            if (isBattleFactOnly)
            {
                return new AdvisorIntentClassification(
                    IntentType: AdvisorIntentType.BattleTacticalAnalysis,
                    RequiresStaticGameData: false,
                    RequiresLiveCampaignData: true,
                    RequiresMultiSourceReasoning: false,
                    ContainsMultipleEntities: false,
                    ContainsAmbiguousEntities: false,
                    RequiresStrategicRecommendation: false,
                    ConversationComplexity: AdvisorConversationComplexity.Low,
                    ClassificationConfidence: 0.92,
                    RoutingReason: "Direct live battle count, casualty, or reinforcement lookup routed to Flash-Lite.",
                    EntityCount: entityCount,
                    IsContextualFollowUp: startsWithContextualFollowUp && previousTurnIntent is not null,
                    RequiredDataSources: "LiveBattle");
            }

            return new AdvisorIntentClassification(
                IntentType: AdvisorIntentType.BattleTacticalAnalysis,
                RequiresStaticGameData: false,
                RequiresLiveCampaignData: true,
                RequiresMultiSourceReasoning: true,
                ContainsMultipleEntities: containsMultipleEntities,
                ContainsAmbiguousEntities: containsAmbiguousEntities,
                RequiresStrategicRecommendation: true,
                ConversationComplexity: AdvisorConversationComplexity.High,
                ClassificationConfidence: 0.96,
                RoutingReason: "Active battle tactical strategy routed to Gemma 4 26B (HIGH thinking).",
                EntityCount: entityCount,
                IsContextualFollowUp: startsWithContextualFollowUp && previousTurnIntent is not null,
                RequiredDataSources: "LiveBattle+LiveCampaign");
        }

        // 2b. Current Party Upgrade Availability (factual list -> Flash-Lite; composition prioritization -> Gemma).
        if (mentionsPartyUpgradeAvailability)
        {
            var isStrategicUpgrade = mentionsStrategicPrioritization ||
                                     (partyUpgrades?.IsStrategicUpgradeRecommendation == true) ||
                                     normalized.Contains("kompozisyon", StringComparison.Ordinal) ||
                                     normalized.Contains("piyade hatt", StringComparison.Ordinal) ||
                                     normalized.Contains("okçu deste", StringComparison.Ordinal) ||
                                     normalized.Contains("okcu deste", StringComparison.Ordinal) ||
                                     normalized.Contains("zayıflık", StringComparison.Ordinal) ||
                                     normalized.Contains("zayiflik", StringComparison.Ordinal) ||
                                     hasScreenshot;

            if (!isStrategicUpgrade)
            {
                return new AdvisorIntentClassification(
                    IntentType: AdvisorIntentType.PartyUpgradeAvailability,
                    RequiresStaticGameData: true,
                    RequiresLiveCampaignData: true,
                    RequiresMultiSourceReasoning: false,
                    ContainsMultipleEntities: containsMultipleEntities,
                    ContainsAmbiguousEntities: containsAmbiguousEntities,
                    RequiresStrategicRecommendation: false,
                    ConversationComplexity: AdvisorConversationComplexity.Low,
                    ClassificationConfidence: 0.93,
                    RoutingReason: "Deterministic current-party upgrade availability list routed to Flash-Lite.",
                    EntityCount: entityCount,
                    IsContextualFollowUp: false,
                    RequiredDataSources: "PartyUpgrades+GameData");
            }

            return new AdvisorIntentClassification(
                IntentType: AdvisorIntentType.PartyUpgradeAvailability,
                RequiresStaticGameData: true,
                RequiresLiveCampaignData: true,
                RequiresMultiSourceReasoning: true,
                ContainsMultipleEntities: containsMultipleEntities,
                ContainsAmbiguousEntities: containsAmbiguousEntities,
                RequiresStrategicRecommendation: true,
                ConversationComplexity: AdvisorConversationComplexity.High,
                ClassificationConfidence: 0.94,
                RoutingReason: "Composition-aware party upgrade prioritization routed to Gemma 4 26B.",
                EntityCount: entityCount,
                IsContextualFollowUp: false,
                RequiredDataSources: "PartyUpgrades+ArmyAnalysis+GameData");
        }

        // 2c. Prisoner Recruitment Availability (factual list -> Flash-Lite; composition-aware choice -> Gemma).
        if (mentionsPrisoner && (mentionsPrisonerRecruitAction || mentionsStrategicPrioritization || mentionsDirectLiveFact || prisonerRecruitment?.HasPrisonerRecruitmentIntent == true))
        {
            var isStrategicPrisoner = mentionsStrategicPrioritization ||
                                      (prisonerRecruitment?.IsStrategicRecruitmentRecommendation == true) ||
                                      normalized.Contains("piyade", StringComparison.Ordinal) ||
                                      normalized.Contains("okçu", StringComparison.Ordinal) ||
                                      normalized.Contains("okcu", StringComparison.Ordinal) ||
                                      normalized.Contains("süvari", StringComparison.Ordinal) ||
                                      normalized.Contains("suvari", StringComparison.Ordinal) ||
                                      normalized.Contains("dengeli", StringComparison.Ordinal) ||
                                      normalized.Contains("kompozisyon", StringComparison.Ordinal) ||
                                      normalized.Contains("bekletmeliyim", StringComparison.Ordinal) ||
                                      hasScreenshot;

            if (!isStrategicPrisoner)
            {
                return new AdvisorIntentClassification(
                    IntentType: AdvisorIntentType.PrisonerRecruitment,
                    RequiresStaticGameData: true,
                    RequiresLiveCampaignData: true,
                    RequiresMultiSourceReasoning: false,
                    ContainsMultipleEntities: containsMultipleEntities,
                    ContainsAmbiguousEntities: containsAmbiguousEntities,
                    RequiresStrategicRecommendation: false,
                    ConversationComplexity: AdvisorConversationComplexity.Low,
                    ClassificationConfidence: 0.93,
                    RoutingReason: "Deterministic prisoner recruitment availability list routed to Flash-Lite.",
                    EntityCount: entityCount,
                    IsContextualFollowUp: false,
                    RequiredDataSources: "PrisonerRecruitment+GameData");
            }

            return new AdvisorIntentClassification(
                IntentType: AdvisorIntentType.PrisonerRecruitment,
                RequiresStaticGameData: true,
                RequiresLiveCampaignData: true,
                RequiresMultiSourceReasoning: true,
                ContainsMultipleEntities: containsMultipleEntities,
                ContainsAmbiguousEntities: containsAmbiguousEntities,
                RequiresStrategicRecommendation: true,
                ConversationComplexity: AdvisorConversationComplexity.High,
                ClassificationConfidence: 0.94,
                RoutingReason: "Composition-aware prisoner recruitment recommendation routed to Gemma 4 26B.",
                EntityCount: entityCount,
                IsContextualFollowUp: false,
                RequiredDataSources: "PrisonerRecruitment+ArmyAnalysis+GameData");
        }

        // 2d. Contextual short follow-up after a strategic/complex turn (e.g. "Peki ya milisler?" after siege feasibility)
        // inherits strategic routing ONLY if it lacks a standalone simple factual/mechanic pattern.
        if (previousTurnIntent is not null &&
            startsWithContextualFollowUp &&
            wordCount <= 8 &&
            !mentionsDirectLiveFact &&
            !mentionsGameMechanic &&
            (previousTurnIntent.ConversationComplexity == AdvisorConversationComplexity.High ||
             previousTurnIntent.RequiresStrategicRecommendation ||
             previousTurnIntent.RequiresMultiSourceReasoning))
        {
            return new AdvisorIntentClassification(
                IntentType: AdvisorIntentType.FollowUp,
                RequiresStaticGameData: previousTurnIntent.RequiresStaticGameData || hasMatchedTroops,
                RequiresLiveCampaignData: previousTurnIntent.RequiresLiveCampaignData || mentionsSettlement || mentionsArmyContext,
                RequiresMultiSourceReasoning: true,
                ContainsMultipleEntities: containsMultipleEntities,
                ContainsAmbiguousEntities: containsAmbiguousEntities,
                RequiresStrategicRecommendation: previousTurnIntent.RequiresStrategicRecommendation,
                ConversationComplexity: AdvisorConversationComplexity.High,
                ClassificationConfidence: 0.86,
                RoutingReason: "Contextual follow-up to a strategic turn routed to Gemma 4 26B.",
                EntityCount: entityCount,
                IsContextualFollowUp: true,
                RequiredDataSources: previousTurnIntent.RequiredDataSources ?? "History+Campaign");
        }

        // 2b. Kingdom-level war declaration, diplomacy, and strategic military balance decision.
        // ALWAYS routes to Gemma 4 26B A4B (never Flash-Lite).
        var isKingdomStrategicQuestion =
            mentionsKingdomWarDecision ||
            (mentionsKingdom &&
             (mentionsStrategicRecommendation ||
              hasAmbiguousKingdom ||
              normalized.Contains("savaş aç", StringComparison.Ordinal) ||
              normalized.Contains("savas ac", StringComparison.Ordinal) ||
              normalized.Contains("savaşa gir", StringComparison.Ordinal) ||
              normalized.Contains("savasa gir", StringComparison.Ordinal) ||
              normalized.Contains("güçlü müyüz", StringComparison.Ordinal) ||
              normalized.Contains("guclu muyuz", StringComparison.Ordinal) ||
              normalized.Contains("askeri gücü", StringComparison.Ordinal) ||
              normalized.Contains("askeri gucu", StringComparison.Ordinal)));

        if (isKingdomStrategicQuestion && !mentionsUpgradeIntent && settlement?.HasSettlementIntent != true)
        {
            return new AdvisorIntentClassification(
                IntentType: AdvisorIntentType.KingdomWarDecision,
                RequiresStaticGameData: false,
                RequiresLiveCampaignData: true,
                RequiresMultiSourceReasoning: true,
                ContainsMultipleEntities: containsMultipleEntities || (kingdom?.RelevantKingdoms?.Count > 1),
                ContainsAmbiguousEntities: containsAmbiguousEntities,
                RequiresStrategicRecommendation: true,
                ConversationComplexity: AdvisorConversationComplexity.High,
                ClassificationConfidence: 0.95,
                RoutingReason: "Kingdom war-declaration or strategic diplomacy decision routed to Gemma 4 26B.");
        }

        // 2c. Simple factual kingdom lookup (e.g., "Vlandiya'nın kaç şehri var?", "Batı İmparatorluğu kiminle savaşta?", "Hangi krallıktayım?")
        if (kingdom is { HasKingdomIntent: true, IsStrategicWarDecision: false } &&
            mentionsDirectLiveFact &&
            !mentionsStrategicRecommendation &&
            !mentionsSiegeFeasibility &&
            !containsAmbiguousEntities &&
            !hasScreenshot)
        {
            return new AdvisorIntentClassification(
                IntentType: AdvisorIntentType.LiveCampaignFact,
                RequiresStaticGameData: false,
                RequiresLiveCampaignData: true,
                RequiresMultiSourceReasoning: false,
                ContainsMultipleEntities: false,
                ContainsAmbiguousEntities: false,
                RequiresStrategicRecommendation: false,
                ConversationComplexity: AdvisorConversationComplexity.Low,
                ClassificationConfidence: 0.90,
                RoutingReason: "Simple factual live kingdom lookup routed to fast advisor.");
        }

        // 3. Siege / assault feasibility (settlement + attack/feasibility/army comparison).
        if (mentionsSiegeFeasibility && (mentionsSettlement || mentionsArmyContext || hasActiveCampaign))
        {
            return new AdvisorIntentClassification(
                IntentType: AdvisorIntentType.SiegeFeasibility,
                RequiresStaticGameData: hasMatchedTroops || hasUpgradeTrees,
                RequiresLiveCampaignData: true,
                RequiresMultiSourceReasoning: true,
                ContainsMultipleEntities: containsMultipleEntities,
                ContainsAmbiguousEntities: containsAmbiguousEntities,
                RequiresStrategicRecommendation: true,
                ConversationComplexity: AdvisorConversationComplexity.High,
                ClassificationConfidence: 0.95,
                RoutingReason: "Siege or assault feasibility requires multi-source live campaign and strategic evaluation.");
        }

        // 4. Multi-entity or cross-source static + army strategic planning
        // IMPORTANT (v0.5.0.0): Multiple static entities or ambiguous entity lookups WITHOUT strategic recommendation
        // stay on Flash-Lite because deterministic retrieval already resolved candidates/paths!
        if ((mentionsUpgradeIntent || hasMatchedTroops || hasMatchedCultures || hasTreeWideKeyword) &&
            (mentionsStrategicRecommendation || mentionsStrategicPrioritization || mentionsArmyContext || hasScreenshot))
        {
            var requiresLive = mentionsArmyContext || mentionsStrategicRecommendation || mentionsStrategicPrioritization;
            var requiresMultiSource = (requiresLive && (mentionsUpgradeIntent || hasMatchedTroops || hasMatchedCultures || hasTreeWideKeyword)) ||
                                      hasScreenshot;
            var intent = containsMultipleEntities || hasTreeWideKeyword
                ? AdvisorIntentType.MultiEntityAnalysis
                : mentionsStrategicRecommendation || mentionsStrategicPrioritization
                    ? AdvisorIntentType.TacticalRecommendation
                    : AdvisorIntentType.TroopUpgrade;

            var reason = requiresMultiSource
                ? "Combines static troop/upgrade tree analysis with live army recommendation."
                : "Strategic troop comparison or recommendation routed to Gemma 4 26B.";

            return new AdvisorIntentClassification(
                IntentType: intent,
                RequiresStaticGameData: true,
                RequiresLiveCampaignData: requiresLive,
                RequiresMultiSourceReasoning: requiresMultiSource,
                ContainsMultipleEntities: containsMultipleEntities,
                ContainsAmbiguousEntities: containsAmbiguousEntities,
                RequiresStrategicRecommendation: true,
                ConversationComplexity: AdvisorConversationComplexity.High,
                ClassificationConfidence: 0.92,
                RoutingReason: reason,
                EntityCount: entityCount,
                IsContextualFollowUp: false,
                RequiredDataSources: requiresLive ? "GameData+LiveCampaign" : "GameData");
        }

        // 5. Direct static troop upgrade lookup (single OR multi-entity OR ambiguous deterministic candidates without strategic synthesis) -> Flash-Lite!
        if (mentionsUpgradeIntent && !mentionsStrategicRecommendation && !mentionsStrategicPrioritization && !hasScreenshot)
        {
            return new AdvisorIntentClassification(
                IntentType: AdvisorIntentType.TroopUpgrade,
                RequiresStaticGameData: true,
                RequiresLiveCampaignData: false,
                RequiresMultiSourceReasoning: false,
                ContainsMultipleEntities: containsMultipleEntities,
                ContainsAmbiguousEntities: containsAmbiguousEntities,
                RequiresStrategicRecommendation: false,
                ConversationComplexity: AdvisorConversationComplexity.Low,
                ClassificationConfidence: 0.91,
                RoutingReason: "Deterministic static troop upgrade lookup routed to Flash-Lite.",
                EntityCount: entityCount,
                IsContextualFollowUp: false,
                RequiredDataSources: "GameData");
        }

        // 6. Direct single-fact settlement or live campaign lookup
        // (e.g., "Poros'un garnizonu kaç asker?", "Altınım ne kadar?", "Kaç askerim var?")
        if ((mentionsSettlement || settlement?.HasSettlementIntent == true) &&
            mentionsDirectLiveFact &&
            !mentionsStrategicRecommendation &&
            !mentionsSiegeFeasibility &&
            !containsAmbiguousEntities &&
            !containsMultipleEntities &&
            !hasScreenshot)
        {
            return new AdvisorIntentClassification(
                IntentType: AdvisorIntentType.LiveCampaignFact,
                RequiresStaticGameData: false,
                RequiresLiveCampaignData: true,
                RequiresMultiSourceReasoning: false,
                ContainsMultipleEntities: false,
                ContainsAmbiguousEntities: false,
                RequiresStrategicRecommendation: false,
                ConversationComplexity: AdvisorConversationComplexity.Low,
                ClassificationConfidence: 0.91,
                RoutingReason: "Direct live settlement fact lookup without strategic synthesis.");
        }

        if (mentionsSettlement || settlement?.HasSettlementIntent == true)
        {
            var isComplexSettlement = mentionsStrategicRecommendation || mentionsStrategicPrioritization || hasScreenshot;
            return new AdvisorIntentClassification(
                IntentType: AdvisorIntentType.SettlementStatus,
                RequiresStaticGameData: false,
                RequiresLiveCampaignData: true,
                RequiresMultiSourceReasoning: mentionsArmyContext || hasScreenshot,
                ContainsMultipleEntities: containsMultipleEntities,
                ContainsAmbiguousEntities: containsAmbiguousEntities,
                RequiresStrategicRecommendation: mentionsStrategicRecommendation || mentionsStrategicPrioritization,
                ConversationComplexity: isComplexSettlement ? AdvisorConversationComplexity.High : AdvisorConversationComplexity.Low,
                ClassificationConfidence: 0.87,
                RoutingReason: isComplexSettlement
                    ? "Settlement strategic assessment routed to Gemma 4 26B."
                    : "Direct settlement status lookup routed to Flash-Lite.",
                EntityCount: entityCount,
                IsContextualFollowUp: false,
                RequiredDataSources: "Settlement");
        }

        // 7. Army weakness / composition analysis / tactical recommendation
        // (e.g., "Ordumun en büyük zayıflıkları neler?")
        if (mentionsArmyContext)
        {
            var isPureDirectCount = mentionsDirectLiveFact &&
                                    !mentionsStrategicRecommendation &&
                                    !containsMultipleEntities &&
                                    !containsAmbiguousEntities &&
                                    !hasScreenshot &&
                                    !normalized.Contains("dağılım", StringComparison.Ordinal) &&
                                    !normalized.Contains("dagilim", StringComparison.Ordinal) &&
                                    !normalized.Contains("kompozisyon", StringComparison.Ordinal) &&
                                    wordCount <= 7;

            if (isPureDirectCount)
            {
                return new AdvisorIntentClassification(
                    IntentType: AdvisorIntentType.LiveCampaignFact,
                    RequiresStaticGameData: false,
                    RequiresLiveCampaignData: true,
                    RequiresMultiSourceReasoning: false,
                    ContainsMultipleEntities: false,
                    ContainsAmbiguousEntities: false,
                    RequiresStrategicRecommendation: false,
                    ConversationComplexity: AdvisorConversationComplexity.Low,
                    ClassificationConfidence: 0.87,
                    RoutingReason: "Simple direct live party/campaign metric lookup.");
            }

            return new AdvisorIntentClassification(
                IntentType: AdvisorIntentType.ArmyAnalysis,
                RequiresStaticGameData: hasMatchedTroops,
                RequiresLiveCampaignData: true,
                RequiresMultiSourceReasoning: mentionsStrategicRecommendation || hasMatchedTroops || hasScreenshot,
                ContainsMultipleEntities: containsMultipleEntities,
                ContainsAmbiguousEntities: containsAmbiguousEntities,
                RequiresStrategicRecommendation: mentionsStrategicRecommendation || normalized.Contains("zayıf", StringComparison.Ordinal) || normalized.Contains("zayif", StringComparison.Ordinal),
                ConversationComplexity: AdvisorConversationComplexity.High,
                ClassificationConfidence: 0.92,
                RoutingReason: "Army composition or weakness evaluation routed to strategic model.");
        }

        // 8. Pure direct live campaign fact (e.g. "Altınım kaç?", "Kaç esirim var?", "Hangi şehirdeyim?")
        if (mentionsDirectLiveFact &&
            !mentionsStrategicRecommendation &&
            !containsMultipleEntities &&
            !containsAmbiguousEntities &&
            !hasScreenshot &&
            wordCount <= 8)
        {
            return new AdvisorIntentClassification(
                IntentType: AdvisorIntentType.LiveCampaignFact,
                RequiresStaticGameData: false,
                RequiresLiveCampaignData: true,
                RequiresMultiSourceReasoning: false,
                ContainsMultipleEntities: false,
                ContainsAmbiguousEntities: false,
                RequiresStrategicRecommendation: false,
                ConversationComplexity: AdvisorConversationComplexity.Low,
                ClassificationConfidence: 0.85,
                RoutingReason: "Short direct live campaign fact query.");
        }

        // 9. Explicit tactical / strategic recommendation or screenshot without explicit army/settlement keyword
        if (mentionsStrategicRecommendation || mentionsStrategicPrioritization || hasScreenshot)
        {
            return new AdvisorIntentClassification(
                IntentType: containsMultipleEntities ? AdvisorIntentType.MultiEntityAnalysis : AdvisorIntentType.TacticalRecommendation,
                RequiresStaticGameData: hasMatchedTroops || hasMatchedCultures,
                RequiresLiveCampaignData: hasActiveCampaign,
                RequiresMultiSourceReasoning: hasScreenshot || (hasActiveCampaign && (hasMatchedTroops || hasMatchedCultures)),
                ContainsMultipleEntities: containsMultipleEntities,
                ContainsAmbiguousEntities: containsAmbiguousEntities,
                RequiresStrategicRecommendation: true,
                ConversationComplexity: AdvisorConversationComplexity.High,
                ClassificationConfidence: 0.88,
                RoutingReason: hasScreenshot
                    ? "Visual screenshot analysis routed to Gemma 4 26B."
                    : "Explicit strategic recommendation routed to Gemma 4 26B.",
                EntityCount: entityCount,
                IsContextualFollowUp: false,
                RequiredDataSources: hasScreenshot ? "Screenshot+Campaign" : "Campaign+GameData");
        }

        // 10. Short contextual follow-up inherits complexity only when genuinely contextual (not a fresh simple query).
        if (isShortFollowUp && previousTurnIntent is not null)
        {
            var inheritHigh = previousTurnIntent.ConversationComplexity == AdvisorConversationComplexity.High ||
                              previousTurnIntent.RequiresStrategicRecommendation ||
                              previousTurnIntent.RequiresMultiSourceReasoning;
            return new AdvisorIntentClassification(
                IntentType: AdvisorIntentType.FollowUp,
                RequiresStaticGameData: previousTurnIntent.RequiresStaticGameData,
                RequiresLiveCampaignData: previousTurnIntent.RequiresLiveCampaignData,
                RequiresMultiSourceReasoning: previousTurnIntent.RequiresMultiSourceReasoning,
                ContainsMultipleEntities: containsMultipleEntities,
                ContainsAmbiguousEntities: containsAmbiguousEntities,
                RequiresStrategicRecommendation: previousTurnIntent.RequiresStrategicRecommendation,
                ConversationComplexity: inheritHigh ? AdvisorConversationComplexity.High : AdvisorConversationComplexity.Low,
                ClassificationConfidence: 0.80,
                RoutingReason: inheritHigh
                    ? "Contextual follow-up to a strategic turn routed to Gemma 4 26B."
                    : "Contextual follow-up to a simple lookup routed to Flash-Lite.",
                EntityCount: entityCount,
                IsContextualFollowUp: true,
                RequiredDataSources: previousTurnIntent.RequiredDataSources ?? "History");
        }

        // 11. Static troop fact lookup (even with multiple/ambiguous entities when no strategy is requested) -> Flash-Lite.
        if ((hasMatchedTroops || containsAmbiguousEntities) && !hasScreenshot)
        {
            return new AdvisorIntentClassification(
                IntentType: AdvisorIntentType.StaticGameFact,
                RequiresStaticGameData: true,
                RequiresLiveCampaignData: false,
                RequiresMultiSourceReasoning: false,
                ContainsMultipleEntities: containsMultipleEntities,
                ContainsAmbiguousEntities: containsAmbiguousEntities,
                RequiresStrategicRecommendation: false,
                ConversationComplexity: AdvisorConversationComplexity.Low,
                ClassificationConfidence: 0.86,
                RoutingReason: "Deterministic static troop lookup or candidate clarification routed to Flash-Lite.",
                EntityCount: entityCount,
                IsContextualFollowUp: false,
                RequiredDataSources: "GameData");
        }

        // 12. Conservative default (v0.5.0.0): Unknown question without positive strategic signals routes to Flash-Lite!
        return new AdvisorIntentClassification(
            IntentType: AdvisorIntentType.Unknown,
            RequiresStaticGameData: hasMatchedTroops,
            RequiresLiveCampaignData: hasActiveCampaign,
            RequiresMultiSourceReasoning: false,
            ContainsMultipleEntities: containsMultipleEntities,
            ContainsAmbiguousEntities: containsAmbiguousEntities,
            RequiresStrategicRecommendation: false,
            ConversationComplexity: AdvisorConversationComplexity.Low,
            ClassificationConfidence: 0.65,
            RoutingReason: "Direct or unfamiliar question without strategic reasoning signals routed conservatively to Flash-Lite.",
            EntityCount: entityCount,
            IsContextualFollowUp: false,
            RequiredDataSources: hasActiveCampaign ? "LiveCampaign" : "None");
    }

    /// <summary>
    /// Deterministic policy deciding whether <see cref="Gemma26BAdvisor"/> (true) or
    /// <see cref="GeminiFlashLiteAdvisor"/> (false) should handle the classified request in Auto mode.
    /// Reserves Gemma 4 26B strictly for genuine strategic, multi-factor, or visual reasoning—never
    /// merely because multiple entities, ambiguity, or live campaign data are present.
    /// </summary>
    public static bool ShouldRouteToStrategicModel(AdvisorIntentClassification classification, bool hasScreenshot = false)
    {
        if (classification is null)
        {
            return false;
        }

        if (hasScreenshot)
        {
            return true;
        }

        if (classification.RequiresMultiSourceReasoning ||
            classification.RequiresStrategicRecommendation ||
            classification.ConversationComplexity == AdvisorConversationComplexity.High)
        {
            return true;
        }

        return classification.IntentType switch
        {
            AdvisorIntentType.KingdomWarDecision => true,
            AdvisorIntentType.SiegeFeasibility => true,
            AdvisorIntentType.ArmyAnalysis => true,
            AdvisorIntentType.TacticalRecommendation => true,
            AdvisorIntentType.MultiEntityAnalysis => true,
            AdvisorIntentType.BattleTacticalAnalysis => classification.ConversationComplexity != AdvisorConversationComplexity.Low,
            AdvisorIntentType.PartyUpgradeAvailability => classification.ConversationComplexity != AdvisorConversationComplexity.Low,
            AdvisorIntentType.PrisonerRecruitment => classification.ConversationComplexity != AdvisorConversationComplexity.Low,
            AdvisorIntentType.FollowUp => classification.ConversationComplexity != AdvisorConversationComplexity.Low,
            AdvisorIntentType.SettlementStatus => classification.ConversationComplexity != AdvisorConversationComplexity.Low,
            AdvisorIntentType.GameMechanic => false,
            AdvisorIntentType.StaticGameFact => false,
            AdvisorIntentType.TroopUpgrade => false,
            AdvisorIntentType.LiveCampaignFact => false,
            AdvisorIntentType.Unknown => false,
            _ => false
        };
    }

    /// <summary>
    /// Determines whether a Gemma 4 26B request justifies HIGH thinking or should run with fast MINIMAL thinking.
    /// HIGH is strictly reserved for active battlefield tactics, complex kingdom war decisions, and multi-factor siege feasibility.
    /// </summary>
    public static bool ShouldUseHighGemmaThinking(
        AdvisorIntentClassification classification,
        GemmaThinkingPolicy policy = GemmaThinkingPolicy.AutoMinimalDefault,
        bool hasScreenshot = false)
    {
        if (policy == GemmaThinkingPolicy.AlwaysMinimal)
        {
            return false;
        }

        if (policy == GemmaThinkingPolicy.AlwaysHigh)
        {
            return true;
        }

        if (classification is null)
        {
            return false;
        }

        if (hasScreenshot)
        {
            return true;
        }

        return classification.IntentType switch
        {
            AdvisorIntentType.BattleTacticalAnalysis => classification.ConversationComplexity == AdvisorConversationComplexity.High,
            AdvisorIntentType.KingdomWarDecision => true,
            AdvisorIntentType.SiegeFeasibility => true,
            _ => false
        };
    }

    private static bool ContainsAny(string haystack, string[] needles)
    {
        for (var i = 0; i < needles.Length; i++)
        {
            if (haystack.Contains(needles[i], StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static bool StartsWithAny(string haystack, string[] prefixes)
    {
        for (var i = 0; i < prefixes.Length; i++)
        {
            if (haystack.StartsWith(prefixes[i], StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static int CountWords(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        var count = 0;
        var inWord = false;
        for (var i = 0; i < text.Length; i++)
        {
            var isLetterOrDigit = char.IsLetterOrDigit(text[i]);
            if (isLetterOrDigit && !inWord)
            {
                count++;
                inWord = true;
            }
            else if (!isLetterOrDigit)
            {
                inWord = false;
            }
        }

        return count;
    }

    private static string NormalizeForMatch(string text)
    {
        var lower = text.ToLower(TurkishCulture);
        var sb = new StringBuilder(lower.Length);
        var lastWasSpace = true;

        for (var i = 0; i < lower.Length; i++)
        {
            var ch = lower[i];
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
                lastWasSpace = false;
            }
            else if (!lastWasSpace)
            {
                sb.Append(' ');
                lastWasSpace = true;
            }
        }

        return sb.ToString().Trim();
    }
}
