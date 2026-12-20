using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Prompting;
using CalradiaAI.Advisor.Providers;
using CalradiaAI.Contracts;
using CalradiaAI.GameData.Models;
using CalradiaAI.GameData.Queries;
using CalradiaAI.Web.Models;
using CalradiaAI.Web.Services;

internal static class Phase10FollowUpIntegrationTests
{
    private static readonly DateTimeOffset BaseUtc = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);

    public static async Task RunAllAsync()
    {
        await TestTroopUpgradeRoutingAndFullCatalogAsync();
        await TestSettlementIntelligenceAll18ScenariosAsync();
    }

    private static async Task TestTroopUpgradeRoutingAndFullCatalogAsync()
    {
        var clock = new FixedClock(BaseUtc);
        var repo = CreateSyntheticRepo();
        var repoProvider = new StubRepoProvider(repo);
        var metadata = new GameDataMetadataProvider(repoProvider);
        var store = new SnapshotStore(clock, new DashboardOptions());
        var analysis = new LiveArmyAnalysisService(store, repoProvider, metadata);
        var retriever = new StaticGameDataRetriever(repoProvider, metadata);
        var settlement = new SettlementIntelligenceService();
        var contextService = new AdvisorContextService(store, analysis, metadata, retriever, clock, settlement);
        var fakeProvider = new CapturingFakeAdvisorProvider();
        var history = new ConversationHistoryStore(clock);
        var advisor = new InGameAdvisorService(contextService, fakeProvider, history);

        // Live party owns ONLY imperial_recruit (NOT vlandian_vanguard or mountain_bandits_chief!).
        store.ApplyValidatedSnapshot(BuildV6Snapshot(BaseUtc, currentSettlementId: "town_ES3", currentSettlementName: "Poros", playerTroops: 40));

        // 1. Troop absent from current party STILL resolves through full GameData catalog.
        var res1 = await advisor.AskAsync("valandiya öncüsü hangi birliklere yükseltilebilir?", useCampaignContext: true);
        Require(res1.Succeeded, "Ask 1 failed.");
        var env1 = fakeProvider.LastContext!;
        Require(env1.GameData.MatchedTroops.Any(t => t.StringId == "vlandian_vanguard" && !t.IsInPlayerRegularRoster),
            "vlandian_vanguard must resolve from full catalog even when absent from current party.");
        var tree1 = env1.GameData.UpgradeTrees.Single(u => u.SourceStringId == "vlandian_vanguard");
        Require(tree1.DirectUpgrades.Count == 0, "Empty direct upgrade list must be preserved accurately.");
        var prompt1 = AdvisorPromptBuilder.Build(env1);
        Require(prompt1.ContextBlock.Contains("vlandian_vanguard", StringComparison.Ordinal) &&
                prompt1.ContextBlock.Contains("StatikDogrudanYukseltmeYolu=Bulunamadi", StringComparison.Ordinal),
            "Gemini must receive canonical grounded upgrade context with empty direct upgrades distinguished.");

        // 2. Live army question still uses live campaign context.
        var res2 = await advisor.AskAsync("Ordumun mevcut kompozisyonu nasıl?", useCampaignContext: true);
        Require(res2.Succeeded && fakeProvider.LastContext!.ArmyAnalysis.TotalReportedMembers == 40,
            "Live army composition question must still use live campaign data.");

        // 3. Unit absent from both party and catalog returns proper NoMatch resolution trace (never fabricated).
        var res3 = await advisor.AskAsync("Ejderha Muhafızı hangi birliklere yükseltilebilir?", useCampaignContext: true);
        Require(res3.Succeeded, "Ask 3 failed.");
        var env3 = fakeProvider.LastContext!;
        Require(env3.GameData.MatchedTroops.Count == 0, "Unknown troop must not match any catalog troop.");
        Require(env3.GameData.EntityResolutions is { Count: > 0 } &&
                env3.GameData.EntityResolutions.Any(e => e.MatchKind == "NoMatch"),
            "Unknown troop must produce explicit NoMatch resolution trace.");

        // 4 & 5 & 6. Multi-unit slash query with Whisper errors ("valandiya öncüsü / eşkiya") resolves BOTH:
        // vlandian_vanguard + Ambiguous Eşkıya (real catalog candidates, never arbitrary single pick).
        var res4 = await advisor.AskAsync("valandiya öncüsü / eşkiya hangi birliklere yükseltilebilir?", useCampaignContext: true);
        Require(res4.Succeeded, "Ask 4 failed.");
        var env4 = fakeProvider.LastContext!;
        Require(env4.GameData.MatchedTroops.Any(t => t.StringId == "vlandian_vanguard"), "vlandian_vanguard missing in multi-entity query.");
        Require(env4.GameData.HasAmbiguousMatches && env4.GameData.AmbiguousMatches[0].Candidates.Count == 3,
            "Ambiguous 'eşkiya' must present all 3 real candidates instead of arbitrarily selecting one.");
        Require(res4.ResolutionSummaryTr != null &&
                res4.ResolutionSummaryTr.Contains("Vlandiya Öncüsü", StringComparison.Ordinal) &&
                res4.ResolutionSummaryTr.Contains("Belirsiz birlik", StringComparison.Ordinal),
            "F10 resolution summary must show both canonical troop and ambiguity notice.");

        // Multi-unit 've' query where both resolve cleanly with real direct upgrade targets.
        var res5 = await advisor.AskAsync("Vlandiya Hafif Süvarisi ve Vlandiya Şampiyonu hangi birliklere yükseltilebilir?", useCampaignContext: true);
        Require(res5.Succeeded, "Ask 5 failed.");
        var env5 = fakeProvider.LastContext!;
        Require(env5.GameData.UpgradeTrees.Any(u => u.SourceStringId == "vlandian_light_cavalry" && u.DirectUpgrades.Any(d => d.TargetStringId == "vlandian_vanguard")),
            "Direct upgrade for vlandian_light_cavalry missing.");
        Require(env5.GameData.UpgradeTrees.Any(u => u.SourceStringId == "vlandian_champion" && u.DirectUpgrades.Any(d => d.TargetStringId == "vlandian_banner_knight")),
            "Direct upgrade for vlandian_champion missing.");
    }

    private static async Task TestSettlementIntelligenceAll18ScenariosAsync()
    {
        var clock = new FixedClock(BaseUtc);
        var repo = CreateSyntheticRepo();
        var repoProvider = new StubRepoProvider(repo);
        var metadata = new GameDataMetadataProvider(repoProvider);
        var store = new SnapshotStore(clock, new DashboardOptions());
        var analysis = new LiveArmyAnalysisService(store, repoProvider, metadata);
        var retriever = new StaticGameDataRetriever(repoProvider, metadata);
        var settlement = new SettlementIntelligenceService();
        var contextService = new AdvisorContextService(store, analysis, metadata, retriever, clock, settlement);
        var fakeProvider = new CapturingFakeAdvisorProvider();
        var history = new ConversationHistoryStore(clock);
        var advisor = new InGameAdvisorService(contextService, fakeProvider, history);

        // Scenario 1, 2, 3, 16: Inside Poros vs Away from Poros (in Sargot) — Poros resolves consistently in all casing/spelling variants!
        store.ApplyValidatedSnapshot(BuildV6Snapshot(BaseUtc, currentSettlementId: "town_ES3", currentSettlementName: "Poros", playerTroops: 120));
        var insidePoros = contextService.BuildContext("Poros şehrine saldırsam alabilir miyim?");
        Require(insidePoros.Settlement is not null &&
                insidePoros.Settlement.CanonicalSettlementId == "town_ES3" &&
                insidePoros.Settlement.CanonicalSettlementName == "Poros",
            "1. Poros must resolve to town_ES3 inside Poros.");
        Require(!insidePoros.Settlement!.ResolvedFromCurrentLocation, "Explicit Poros must resolve by name, not current location.");

        foreach (var variant in new[] { "poros şehrine saldırsam alabilir miyim?", "POROS'un garnizonu ne kadar güçlü?", "Poroz şehrine saldırsam alabilir miyim?" })
        {
            var vCtx = contextService.BuildContext(variant);
            Require(vCtx.Settlement?.CanonicalSettlementId == "town_ES3", $"2. Variant '{variant}' failed to resolve Poros.");
        }

        // Move player FAR AWAY from Poros (now inside Sargot) and ask the exact same question!
        store.ApplyValidatedSnapshot(BuildV6Snapshot(BaseUtc.AddSeconds(2), currentSettlementId: "town_V1", currentSettlementName: "Sargot", playerTroops: 120));
        var awayPoros = contextService.BuildContext("Poros şehrine saldırsam alabilir miyim?");
        Require(awayPoros.Settlement is not null && awayPoros.Settlement.CanonicalSettlementId == "town_ES3",
            "3/5/16. Poros must resolve identically when player is far away in Sargot (NEVER replaced by Sargot!).");
        Require(awayPoros.Settlement!.GarrisonCount == insidePoros.Settlement!.GarrisonCount &&
                awayPoros.Settlement.MilitiaCount == insidePoros.Settlement.MilitiaCount &&
                awayPoros.Settlement.RiskAssessmentCategory == insidePoros.Settlement.RiskAssessmentCategory,
            "16. Inside vs away assessment must be consistent when campaign world state is unchanged.");

        // 4. Location-relative query uses CurrentSettlementId (Sargot).
        var locRel = contextService.BuildContext("Şu an bulunduğum şehri ele geçirebilir miyim?");
        Require(locRel.Settlement is not null && locRel.Settlement.CanonicalSettlementId == "town_V1" && locRel.Settlement.ResolvedFromCurrentLocation,
            "4. Location-relative query must resolve CurrentSettlementId (Sargot).");
        Require(locRel.Settlement!.RiskAssessmentCategory == "DiplomaticRestriction",
            "15. Player-owned settlement must return DiplomaticRestriction.");

        // 6. Ambiguous settlement name requests clarification.
        var ambCtx = contextService.BuildContext("Ocs Hall şehrine saldırsam alabilir miyim?");
        var ambPrefix = contextService.BuildContext("Kuzey şehrine saldırsam alabilir miyim?");
        Require(ambPrefix.Settlement?.ResolutionStatus == "Ambiguous" && ambPrefix.Settlement.AmbiguousCandidateNamesTr.Count == 2,
            $"6. Ambiguous settlement name must return Ambiguous candidates, got {ambPrefix.Settlement?.ResolutionStatus}.");
        _ = ambCtx;

        // 7. Unknown settlement name returns NotFound (NEVER substitutes Sargot!).
        var unknownCity = contextService.BuildContext("Atlantis şehrine saldırsam alabilir miyim?");
        Require(unknownCity.Settlement?.ResolutionStatus == "NotFound" &&
                unknownCity.Settlement.CanonicalSettlementId is null &&
                unknownCity.Settlement.RiskAssessmentCategory == "InvalidOrUnresolvedTarget",
            "7. Unknown city must return NotFound and NEVER substitute CurrentSettlement.");

        // 8, 10, 11, 12: Garrison, militia, player party strength, attached allied army, siege & wall reach prompt!
        var resPoros = await advisor.AskAsync("Poros şehrine saldırsam alabilir miyim?", useCampaignContext: true);
        Require(resPoros.Succeeded, "Poros AskAsync failed.");
        var sCtx = fakeProvider.LastContext!.Settlement!;
        Require(sCtx.GarrisonCount == 120 && sCtx.MilitiaCount == 210 && sCtx.WallLevel == 2, "8/12. Garrison/militia/wall missing.");
        Require(sCtx.PlayerPartyStrength == 180f, "10. Player party strength missing.");
        Require(sCtx.AttachedArmyTotalManCount == 420 && sCtx.AttachedArmyStrength == 680f, "11. Attached allied army missing.");
        Require(sCtx.IsUnderSiege == true && sCtx.AttackerSiegeEnginesCount == 2, "12. Active siege info missing.");
        var promptPoros = AdvisorPromptBuilder.Build(fakeProvider.LastContext!);
        Require(promptPoros.ContextBlock.Contains("YERLESIM & SALDIRI / SAVUNMA DEGERLENDIRMESI", StringComparison.Ordinal) &&
                promptPoros.ContextBlock.Contains("Garnizon=120", StringComparison.Ordinal) &&
                promptPoros.ContextBlock.Contains("BagliMuttefikOrdu", StringComparison.Ordinal),
            "Prompt must contain grounded settlement, garrison, and allied army context.");
        Require(resPoros.ResolutionSummaryTr != null && resPoros.ResolutionSummaryTr.Contains("Poros (town_ES3)", StringComparison.Ordinal),
            "F10 summary must expose resolved Poros settlement and metrics.");

        // 9 & 14: Unknown garrison (null) stays null and is distinguished from verified 0; missing critical data -> InsufficientLiveData.
        var nullDefenseCtx = contextService.BuildContext("Sisli Kale'ye saldırsam alabilir miyim?");
        Require(nullDefenseCtx.Settlement?.CanonicalSettlementId == "castle_null" &&
                nullDefenseCtx.Settlement.GarrisonCount is null &&
                nullDefenseCtx.Settlement.MilitiaCount is null &&
                nullDefenseCtx.Settlement.RiskAssessmentCategory == "InsufficientLiveData" &&
                nullDefenseCtx.Settlement.MissingFieldsTr.Any(m => m.Contains("Garnizon", StringComparison.Ordinal)),
            "9/14. Null garrison/militia must remain null and produce InsufficientLiveData.");

        var zeroDefenseCtx = contextService.BuildContext("Boş Kale'ye saldırsam alabilir miyim?");
        Require(zeroDefenseCtx.Settlement?.CanonicalSettlementId == "castle_zero" &&
                zeroDefenseCtx.Settlement.GarrisonCount == 0 &&
                zeroDefenseCtx.Settlement.MilitiaCount == 0 &&
                zeroDefenseCtx.Settlement.RiskAssessmentCategory == "Favorable",
            "9. Verified zero garrison/militia must remain 0 and evaluate as Favorable when at war.");

        // 15. Not at war -> DiplomaticRestriction (war declaration required).
        var peaceCtx = contextService.BuildContext("Barış Şehri'ne saldırsam alabilir miyim?");
        Require(peaceCtx.Settlement?.CanonicalSettlementId == "town_peace" &&
                peaceCtx.Settlement.IsAtWarWithPlayer == false &&
                peaceCtx.Settlement.RiskAssessmentCategory == "DiplomaticRestriction",
            "15. Non-war target must report DiplomaticRestriction.");

        // 13. Stale snapshot clearly identified in settlement context AND prompt.
        clock.Advance(TimeSpan.FromSeconds(25));
        var staleCtx = contextService.BuildContext("Poros şehrine saldırsam alabilir miyim?");
        Require(staleCtx.Settlement?.IsSnapshotStale == true && staleCtx.Campaign.IsStale,
            "13. Stale snapshot must set IsSnapshotStale=true.");
        var stalePrompt = AdvisorPromptBuilder.Build(staleCtx);
        Require(stalePrompt.ContextBlock.Contains("UYARI_GUNCEL_DEGIL=EVET", StringComparison.Ordinal) &&
                stalePrompt.ContextBlock.Contains("GuncelDegil(Stale)=evet", StringComparison.Ordinal),
            "13. Stale prompt must highlight stale warning.");
    }

    private static CampaignSnapshot BuildV6Snapshot(
        DateTimeOffset capturedUtc,
        string? currentSettlementId,
        string? currentSettlementName,
        int playerTroops) => new()
    {
        SchemaVersion = SnapshotConstants.SchemaVersionV6,
        SessionId = "p10-followup-sess",
        CapturedAtUtc = capturedUtc,
        Source = SnapshotConstants.SourceGameBridge,
        GameState = SnapshotConstants.GameStateCampaign,
        PlayerName = "Geralt",
        ClanName = "of Rivia",
        Gold = 45000,
        TroopCount = playerTroops,
        Roster = new PartyRosterSnapshot
        {
            CaptureStatus = PartyRosterCaptureStatus.Complete,
            Entries = new[]
            {
                new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Geralt", RuntimeCultureId = "vlandia" },
                new PartyRosterEntry { TroopStringId = "imperial_recruit", Count = playerTroops - 1, WoundedCount = 2, IsHero = false }
            },
            CapturedTotalCount = playerTroops,
            CapturedWoundedCount = 2,
            DiagnosticCodes = Array.Empty<string>()
        },
        PrisonerRoster = new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Complete,
            Entries = Array.Empty<PrisonerRosterEntry>(),
            CapturedTotalCount = 0,
            DiagnosticCodes = Array.Empty<string>()
        },
        WorldContext = new WorldContextSnapshot
        {
            CaptureStatus = WorldContextCaptureStatus.Complete,
            PlayerFactionId = "vlandia",
            PlayerFactionName = "Vlandiya",
            PlayerPartyStrength = 180f,
            PlayerHealthyTroopCount = playerTroops - 2,
            CurrentSettlementId = currentSettlementId,
            CurrentSettlementName = currentSettlementName,
            AttachedArmy = new AttachedArmySnapshot
            {
                ArmyName = "Vlandiya Ordusu",
                LeaderName = "Geralt",
                PartyCount = 4,
                TotalManCount = 420,
                TotalHealthyMembers = 400,
                TotalStrength = 680f,
                IsPlayerLeader = true
            },
            Settlements = new[]
            {
                new SettlementStatusSnapshot
                {
                    SettlementId = "town_ES3",
                    Name = "Poros",
                    SettlementType = SettlementTypes.Town,
                    CultureId = "empire",
                    OwnerClanName = "Pethros",
                    OwnerFactionId = "empire_s",
                    OwnerFactionName = "Güney İmparatorluğu",
                    IsAtWarWithPlayer = true,
                    IsPlayerOwned = false,
                    GarrisonCount = 120,
                    GarrisonWoundedCount = 8,
                    GarrisonStrength = 175f,
                    MilitiaCount = 210,
                    MilitiaStrength = 130f,
                    StationedLordPartyCount = 0,
                    StationedLordTroopCount = 0,
                    StationedLordStrength = 0f,
                    WallLevel = 2,
                    FoodStocks = 240f,
                    IsUnderSiege = true,
                    SiegeAttackerCount = 420,
                    SiegeDefenderCount = 330,
                    SiegeAttackerStrength = 680f,
                    SiegeDefenderStrength = 305f,
                    AttackerSiegeEnginesCount = 2,
                    DefenderSiegeEnginesCount = 1,
                    IsPlayerSiege = true
                },
                new SettlementStatusSnapshot
                {
                    SettlementId = "town_V1",
                    Name = "Sargot",
                    SettlementType = SettlementTypes.Town,
                    CultureId = "vlandia",
                    OwnerClanName = "of Rivia",
                    OwnerFactionId = "vlandia",
                    OwnerFactionName = "Vlandiya",
                    IsAtWarWithPlayer = false,
                    IsPlayerOwned = true,
                    GarrisonCount = 180,
                    MilitiaCount = 220,
                    WallLevel = 3,
                    IsUnderSiege = false
                },
                new SettlementStatusSnapshot
                {
                    SettlementId = "town_north_1",
                    Name = "Kuzey",
                    SettlementType = SettlementTypes.Town,
                    OwnerFactionName = "Sturgiya",
                    IsAtWarWithPlayer = true,
                    GarrisonCount = 90,
                    MilitiaCount = 100
                },
                new SettlementStatusSnapshot
                {
                    SettlementId = "castle_north_2",
                    Name = "Kuzey",
                    SettlementType = SettlementTypes.Castle,
                    OwnerFactionName = "Sturgiya",
                    IsAtWarWithPlayer = true,
                    GarrisonCount = 60,
                    MilitiaCount = 80
                },
                new SettlementStatusSnapshot
                {
                    SettlementId = "castle_null",
                    Name = "Sisli Kale",
                    SettlementType = SettlementTypes.Castle,
                    OwnerFactionName = "Sturgiya",
                    IsAtWarWithPlayer = true,
                    GarrisonCount = null,
                    MilitiaCount = null,
                    WallLevel = null
                },
                new SettlementStatusSnapshot
                {
                    SettlementId = "castle_zero",
                    Name = "Boş Kale",
                    SettlementType = SettlementTypes.Castle,
                    OwnerFactionName = "Sturgiya",
                    IsAtWarWithPlayer = true,
                    GarrisonCount = 0,
                    MilitiaCount = 0,
                    WallLevel = 1
                },
                new SettlementStatusSnapshot
                {
                    SettlementId = "town_peace",
                    Name = "Barış Şehri",
                    SettlementType = SettlementTypes.Town,
                    OwnerFactionName = "Aseray",
                    IsAtWarWithPlayer = false,
                    IsPlayerOwned = false,
                    GarrisonCount = 80,
                    MilitiaCount = 100,
                    WallLevel = 2
                }
            },
            DiagnosticCodes = Array.Empty<string>()
        }
    };

    private static TroopRepository CreateSyntheticRepo()
    {
        var manifest = new GameDataManifest(
            1, "v1.4.8.119303", "119303", BaseUtc, "syn", false,
            Array.Empty<SourceModuleInfo>(),
            new ExtractionStatistics(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, new Dictionary<string, int>()),
            Array.Empty<DataDiagnostic>());

        var cultures = new[]
        {
            new CultureDefinition("vlandia", "SandBoxCore", "spcultures.xml", "{=v}Vlandia", "v", "Vlandia", true, false, null, null, null, null),
            new CultureDefinition("empire", "SandBoxCore", "spcultures.xml", "{=e}Empire", "e", "Empire", true, false, null, null, null, null),
            new CultureDefinition("mountain_bandits", "SandBoxCore", "spcultures.xml", "{=mb}Mountain Bandits", "mb", "Mountain Bandits", false, true, null, null, null, null),
            new CultureDefinition("neutral_culture", "SandBoxCore", "spcultures.xml", "{=nc}Neutral", "nc", "Neutral", false, false, null, null, null, null)
        };

        var troops = new[]
        {
            MakeTroop("imperial_recruit", "Imperial Recruit", "empire", TroopRole.Infantry, 1, Array.Empty<TroopUpgradeTarget>()),
            MakeTroop("vlandian_light_cavalry", "Vlandian Light Cavalry", "vlandia", TroopRole.Cavalry, 4, new[] { new TroopUpgradeTarget("vlandian_vanguard", "war_horse") }),
            MakeTroop("vlandian_vanguard", "Vlandian Vanguard", "vlandia", TroopRole.Cavalry, 5, Array.Empty<TroopUpgradeTarget>()),
            MakeTroop("vlandian_champion", "Vlandian Champion", "vlandia", TroopRole.Cavalry, 5, new[] { new TroopUpgradeTarget("vlandian_banner_knight", "war_horse") }),
            MakeTroop("vlandian_banner_knight", "Vlandian Banner Knight", "vlandia", TroopRole.Cavalry, 6, Array.Empty<TroopUpgradeTarget>()),
            MakeTroop("mountain_bandits_chief", "Highwayman", "mountain_bandits", TroopRole.Cavalry, 4, new[] { new TroopUpgradeTarget("vlandian_champion", null) }),
            MakeTroop("gangster_1", "Thug", "neutral_culture", TroopRole.Infantry, 1, new[] { new TroopUpgradeTarget("gangster_2", null) }),
            MakeTroop("gangster_2", "Expert Thug", "neutral_culture", TroopRole.Infantry, 2, Array.Empty<TroopUpgradeTarget>()),
            MakeTroop("betting_fraud_thug_male", "Thug", "empire", TroopRole.Infantry, 3, Array.Empty<TroopUpgradeTarget>())
        };

        var locs = new[]
        {
            new TroopLocalization("imperial_recruit", "k0", "tr", "İmparatorluk Acemisi", "SandBoxCore"),
            new TroopLocalization("vlandian_light_cavalry", "k1", "tr", "Vlandiya Hafif Süvarisi", "SandBoxCore"),
            new TroopLocalization("vlandian_vanguard", "k2", "tr", "Vlandiya Öncüsü", "SandBoxCore"),
            new TroopLocalization("vlandian_champion", "k3", "tr", "Vlandiya Şampiyonu", "SandBoxCore"),
            new TroopLocalization("vlandian_banner_knight", "k4", "tr", "Vlandiya Sancak Şövalyesi", "SandBoxCore"),
            new TroopLocalization("mountain_bandits_chief", "k5", "tr", "Eşkıya", "SandBoxCore"),
            new TroopLocalization("gangster_1", "k6", "tr", "Eşkıya", "SandBoxCore"),
            new TroopLocalization("gangster_2", "k7", "tr", "Uzman Eşkıya", "SandBoxCore"),
            new TroopLocalization("betting_fraud_thug_male", "k8", "tr", "Eşkıya", "SandBoxCore")
        };

        return new TroopRepository(new GameDataDataset(
            manifest, cultures, Array.Empty<ItemDefinition>(),
            Array.Empty<EquipmentRosterDefinition>(), Array.Empty<SkillSetDefinition>(),
            troops, locs));
    }

    private static TroopDefinition MakeTroop(string id, string en, string cultureId, TroopRole role, int tier, IReadOnlyList<TroopUpgradeTarget> upgrades) =>
        new(id, "SandBoxCore", "spnpccharacters.xml", "Singleplayer", en, null, en, cultureId, "Soldier", role.ToString(),
            TroopKind.CombatTroop, role, null, tier * 5 + 1, tier, false, false, false, false, false, false, false, null,
            new TroopCapabilities(false, null, false, false, false, false, false, false, 1),
            new TroopSkills(null, new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>()),
            Array.Empty<TroopEquipmentSet>(), upgrades);

    private sealed class FixedClock : TimeProvider
    {
        private DateTimeOffset _now;
        public FixedClock(DateTimeOffset start) => _now = start;
        public void Advance(TimeSpan delta) => _now += delta;
        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class StubRepoProvider(ITroopRepository repo) : IGameDataRepositoryProvider
    {
        public bool IsAvailable => true;
        public string? StatusCode => null;
        public string? GameDataVersion => "v1.4.8.119303";
        public string? DatasetContentHashSha256 => "syn";
        public int LoadCount => 1;
        public ITroopRepository? Repository => repo;
        public bool HasTurkishLocalization(string troopStringId) => repo.TryGetLocalizedName(troopStringId, "tr") is not null;
    }

    private sealed class CapturingFakeAdvisorProvider : IAdvisorProvider
    {
        public string ProviderDisplayName => "Fake Gemini";
        public string ModelName => "fake-gemini-helium";
        public AdvisorContextEnvelope? LastContext { get; private set; }

        public Task CheckAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<string> AskAsync(
            string question,
            byte[]? screenshot = null,
            AdvisorContextEnvelope? context = null,
            CancellationToken cancellationToken = default)
        {
            LastContext = context;
            return Task.FromResult("Yapısal bağlama göre sentetik yanıt hazırlandı.");
        }

        public void ClearHistory() { }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
