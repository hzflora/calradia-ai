using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Providers;
using CalradiaAI.Contracts;
using CalradiaAI.GameData.Models;
using CalradiaAI.GameData.Queries;
using CalradiaAI.Speech;
using CalradiaAI.Web.Models;
using CalradiaAI.Web.Services;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

internal static class V050IntelligenceAndSpeechTests
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 21, 11, 0, 0, TimeSpan.Zero);

    public static async Task RunAllAsync(string webContentRoot)
    {
        CheckPhoneticNormalizationAndRealWorldSpeechRecovery();
        CheckPartyUpgradePrisonerAndBattleIntelligenceServices();
        await CheckVoiceConfirmationLifecycleAndSelectiveSecondPassAsync(webContentRoot);
    }

    private static void CheckPhoneticNormalizationAndRealWorldSpeechRecovery()
    {
        // Phonetic similarity checks
        var legedaSim = TurkishTextNormalizer.ComputeTurkishPhoneticSimilarity("Legeda", "Lageta");
        var porozSim = TurkishTextNormalizer.ComputeTurkishPhoneticSimilarity("Poroz", "Poros");
        var valandiyaSim = TurkishTextNormalizer.ComputeTurkishPhoneticSimilarity("Valandiya", "Vlandiya");
        Require(legedaSim >= 0.72, $"Expected strong phonetic similarity for Legeda/Lageta, got {legedaSim:F2}");
        Require(porozSim >= 0.75, $"Expected strong phonetic similarity for Poroz/Poros, got {porozSim:F2}");
        Require(valandiyaSim >= 0.75, $"Expected strong phonetic similarity for Valandiya/Vlandiya, got {valandiyaSim:F2}");

        var store = new SnapshotStore(TimeProvider.System, new DashboardOptions());
        store.ApplyValidatedSnapshot(BuildRichV8Snapshot());

        var dataset = BuildMiniDataset();
        var repoProvider = SharedGameDataRepositoryProvider.FromDataset(dataset);
        var recovery = new TurkishSpeechRecoveryService(store, repoProvider);

        // Case 1: Real-world failure "Legeda şeyhini salalım mı?" -> Lageta şehrine saldırmalı mıyım? (Medium confidence -> RequireConfirmation!)
        var c1 = recovery.Analyze(new WhisperTranscriptionResult(
            RawTranscript: "Legeda şeyhini salalım mı?",
            AverageTokenProbability: 0.62,
            MinTokenProbability: 0.40,
            NoSpeechProbability: 0.06,
            SegmentCount: 1,
            UsedJsonOutput: true,
            ElapsedMilliseconds: 420));
        Require(c1.Action == SpeechRecoveryAction.RequireConfirmation,
            $"Expected RequireConfirmation for 'Legeda şeyhini salalım mı?', got {c1.Action}");
        Require(c1.WasSemanticallyRecovered &&
                c1.NormalizedInterpretation is not null &&
                c1.NormalizedInterpretation.Contains("Lageta", StringComparison.Ordinal) &&
                c1.NormalizedInterpretation.Contains("saldırmalı mıyım", StringComparison.OrdinalIgnoreCase),
            $"Semantic recovery failed: '{c1.NormalizedInterpretation}'");
        Require(c1.ResolvedEntities.Any(e => e.Category == "Settlement" && e.CanonicalName == "Lageta"),
            "Expected recovered Settlement entity Lageta.");
        Require(!string.IsNullOrWhiteSpace(c1.ConfirmationPromptTr) &&
                c1.ConfirmationPromptTr!.Contains("Bunu mu demek istediniz", StringComparison.Ordinal),
            "Confirmation prompt must clearly ask Turkish confirmation.");
        Require(c1.RawTranscript == "Legeda şeyhini salalım mı?" && c1.EffectiveQuestion != c1.RawTranscript,
            "RawTranscript and EffectiveQuestion must remain distinct.");

        // Case 2: "Valandiya öncüsü eşkiya hangi birliklere yükseltilebilir?" -> Vlandiya + troop entity
        var c2 = recovery.Analyze(new WhisperTranscriptionResult(
            RawTranscript: "Valandiya öncüsü / eşkiya hangi birliklere yükseltilebilir?",
            AverageTokenProbability: 0.79,
            MinTokenProbability: 0.58,
            NoSpeechProbability: 0.04,
            SegmentCount: 1,
            UsedJsonOutput: true,
            ElapsedMilliseconds: 390));
        Require(c2.Action != SpeechRecoveryAction.RejectLowConfidence, "Troop upgrade speech must not be rejected.");
        Require(c2.EffectiveQuestion.Contains("Vlandiya", StringComparison.OrdinalIgnoreCase),
            $"Expected 'Vlandiya' alias recovery in '{c2.EffectiveQuestion}'.");

        // Case 3: "Poroz'a saldırmalı mıyım?" -> Poros
        var c3 = recovery.Analyze(new WhisperTranscriptionResult(
            RawTranscript: "Poroz'a saldırmalı mıyım?",
            AverageTokenProbability: 0.80,
            MinTokenProbability: 0.55,
            NoSpeechProbability: 0.03,
            SegmentCount: 1,
            UsedJsonOutput: true,
            ElapsedMilliseconds: 310));
        Require(c3.ResolvedEntities.Any(e => e.Category == "Settlement" && e.CanonicalName == "Poros"),
            "Expected Poros phonetic recovery.");

        // Case 4: Clean high-confidence army status question -> ProceedAutomatically (no annoying confirmation!)
        var c4 = recovery.Analyze(new WhisperTranscriptionResult(
            RawTranscript: "Ordumun şu anki durumu nasıl?",
            AverageTokenProbability: 0.94,
            MinTokenProbability: 0.88,
            NoSpeechProbability: 0.01,
            SegmentCount: 1,
            UsedJsonOutput: true,
            ElapsedMilliseconds: 280));
        Require(c4.Action == SpeechRecoveryAction.ProceedAutomatically,
            $"Clean army question must proceed automatically, got {c4.Action}");

        // Case 5: Clean prisoner recruitment question -> ProceedAutomatically
        var c5 = recovery.Analyze(new WhisperTranscriptionResult(
            RawTranscript: "Hangi esirler orduma katılabilir?",
            AverageTokenProbability: 0.92,
            MinTokenProbability: 0.84,
            NoSpeechProbability: 0.02,
            SegmentCount: 1,
            UsedJsonOutput: true,
            ElapsedMilliseconds: 290));
        Require(c5.Action == SpeechRecoveryAction.ProceedAutomatically,
            $"Clean prisoner question must proceed automatically, got {c5.Action}");

        // Case 6: Clean battle strategy question -> ProceedAutomatically
        var c6 = recovery.Analyze(new WhisperTranscriptionResult(
            RawTranscript: "Bu savaşta düşman süvarisine karşı nasıl pozisyon almalıyım?",
            AverageTokenProbability: 0.91,
            MinTokenProbability: 0.82,
            NoSpeechProbability: 0.02,
            SegmentCount: 1,
            UsedJsonOutput: true,
            ElapsedMilliseconds: 340));
        Require(c6.Action == SpeechRecoveryAction.ProceedAutomatically,
            $"Clean battle strategy question must proceed automatically, got {c6.Action}");

        // Case 7: Ultra-low-confidence gibberish -> RejectLowConfidence (0 Gemini calls!)
        var c7 = recovery.Analyze(new WhisperTranscriptionResult(
            RawTranscript: "mmm uh",
            AverageTokenProbability: 0.22,
            MinTokenProbability: 0.10,
            NoSpeechProbability: 0.89,
            SegmentCount: 1,
            UsedJsonOutput: true,
            ElapsedMilliseconds: 250));
        Require(c7.Action == SpeechRecoveryAction.RejectLowConfidence &&
                !string.IsNullOrWhiteSpace(c7.UserMessageTr),
            "Low-confidence gibberish must be rejected with clear Turkish guidance.");

        // Single GameData repository load check
        Require(repoProvider.LoadCount == 0 || repoProvider.LoadCount == 1,
            "GameData repository must never be duplicated.");
    }

    private static void CheckPartyUpgradePrisonerAndBattleIntelligenceServices()
    {
        var dataset = BuildMiniDataset();
        var repoProvider = SharedGameDataRepositoryProvider.FromDataset(dataset);
        var metadataProvider = new GameDataMetadataProvider(repoProvider);
        var store = new SnapshotStore(TimeProvider.System, new DashboardOptions());
        var v8Snap = BuildRichV8Snapshot();
        store.ApplyValidatedSnapshot(v8Snap);
        var armyAnalysisService = new LiveArmyAnalysisService(store, repoProvider, metadataProvider);
        var upgradeSvc = new PartyUpgradeIntelligenceService(metadataProvider);
        var prisonerSvc = new PrisonerRecruitmentIntelligenceService(metadataProvider);
        var battleSvc = new BattleIntelligenceService();

        var state = store.GetCurrentState();
        var armyAnalysis = armyAnalysisService.GetArmyAnalysis(state);

        // 1. Party upgrades (V8 live ready + blocked)
        var upg = upgradeSvc.AnalyzeForQuestion("Ordumun dengesi için önce hangi askerleri yükseltmeliyim?", state, armyAnalysis);
        Require(upg is not null && upg.IsAvailable && upg.TotalUpgradeReadyCount == 7 && upg.IsStrategicUpgradeRecommendation,
            "PartyUpgradeIntelligenceService failed to evaluate V8 live upgrades.");
        Require(upg!.EligibleEntries.Count == 1 && upg.EligibleEntries[0].TroopNameTr == "Vlandiya Yayası" &&
                upg.EligibleEntries[0].RoleLabelTr == "Piyade",
            "Expected localized Turkish troop name and role on eligible entry.");
        Require(upg.IneligibleEntries.Count == 1 && upg.IneligibleEntries[0].EligibilityState == PartyUpgradeEligibilityStates.MissingResources,
            "Expected blocked war_horse entry.");

        // V7 fallback -> honest unavailability (never false ready)
        var v7State = state with { Snapshot = new CampaignSnapshot { SchemaVersion = 7, SessionId = "s7", CapturedAtUtc = FixedUtcNow, Source = "gameBridge", GameState = "campaign", TroopCount = 42 } };
        var upgV7 = upgradeSvc.AnalyzeForQuestion("Şu an hangi askerlerimi yükseltebilirim?", v7State, armyAnalysis);
        Require(upgV7 is not null && !upgV7.IsAvailable &&
                upgV7.StatusMessageTr.Contains("V7", StringComparison.Ordinal) &&
                upgV7.MissingFieldsTr.Any(m => m.Contains("V8", StringComparison.Ordinal)),
            "V7 snapshot must report unavailable live upgrade eligibility honestly.");

        // 2. Prisoner recruitment
        var pris = prisonerSvc.AnalyzeForQuestion("Piyade eksiğim için hangi esirleri almalıyım?", state, armyAnalysis);
        Require(pris is not null && pris.IsAvailable && pris.TotalRecruitableNowCount == 2 && pris.IsStrategicRecruitmentRecommendation,
            "PrisonerRecruitmentIntelligenceService failed on V8 live prisoners.");
        Require(pris!.RecruitableNowEntries.Count == 1 && pris.RestrictedEntries.Count == 1 &&
                pris.RestrictedEntries[0].DisplayNameTr == "Lucon",
            "Expected 1 recruitable + 1 restricted hero prisoner.");

        // 3. Live Battle intelligence (fresh active vs stale vs inactive)
        var bat = battleSvc.AnalyzeForQuestion("Bu savaşta düşman süvarisine karşı nasıl pozisyon almalıyım?", state, FixedUtcNow.AddSeconds(2));
        Require(bat is not null && bat.IsActiveBattle && !bat.IsSnapshotStale && bat.IsStrategicBattleQuestion,
            "BattleIntelligenceService failed on fresh active V8 battle.");
        Require(bat!.FriendlySide!.CampaignCurrentTroopCount == 39 &&
                bat.EnemySide!.CampaignCurrentTroopCount == 82 &&
                bat.EnemySide.DeployedActiveCount == 54 &&
                bat.EnemySide.RemainingReinforcementsCount == 28,
            "BattleIntelligenceService must preserve campaign vs deployed separation.");

        var staleBat = battleSvc.AnalyzeForQuestion("Şu an sahada kaç askerim var?", state, FixedUtcNow.AddSeconds(25));
        Require(staleBat is not null && staleBat.IsSnapshotStale,
            "Stale battle snapshot (>10s) must explicitly flag IsSnapshotStale=true.");

        var noBatState = state with { Snapshot = BuildRichV8Snapshot(includeBattle: false) };
        var inactiveBat = battleSvc.AnalyzeForQuestion("Bu savaşta ne yapmalıyım?", noBatState, FixedUtcNow);
        Require(inactiveBat is not null && !inactiveBat.IsActiveBattle,
            "Inactive battle state must report IsActiveBattle=false honestly.");
    }

    private static async Task CheckVoiceConfirmationLifecycleAndSelectiveSecondPassAsync(string webContentRoot)
    {
        var store = new SnapshotStore(TimeProvider.System, new DashboardOptions());
        store.ApplyValidatedSnapshot(BuildRichV8Snapshot());
        var repoProvider = SharedGameDataRepositoryProvider.FromDataset(BuildMiniDataset());
        var recovery = new TurkishSpeechRecoveryService(store, repoProvider);

        var advisorFake = new CountingAdvisorProvider();
        var historyStore = new ConversationHistoryStore();
        var metadata = new GameDataMetadataProvider(repoProvider);
        var advisorContext = new AdvisorContextService(
            snapshotStore: store,
            armyAnalysisService: new LiveArmyAnalysisService(store, repoProvider, metadata),
            metadataProvider: metadata,
            staticRetriever: new StaticGameDataRetriever(repoProvider, metadata),
            timeProvider: TimeProvider.System,
            settlementService: new SettlementIntelligenceService(),
            kingdomService: new KingdomIntelligenceService(),
            partyUpgradeService: new PartyUpgradeIntelligenceService(metadata),
            prisonerRecruitmentService: new PrisonerRecruitmentIntelligenceService(metadata),
            battleService: new BattleIntelligenceService());
        var inGameAdvisor = new InGameAdvisorService(
            contextService: advisorContext,
            provider: advisorFake,
            historyStore: historyStore,
            logger: NullLogger<InGameAdvisorService>.Instance);

        var tempDir = Path.Combine(Path.GetTempPath(), "calradia-v050-voice-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var fakeExe = Path.Combine(tempDir, "whisper-cli.exe");
            var fakeModel = Path.Combine(tempDir, "ggml-small.bin");
            File.WriteAllText(fakeExe, "stub");
            File.WriteAllText(fakeModel, "stub");

            var speechSettings = new SpeechSettings
            {
                WhisperExe = fakeExe,
                WhisperModel = fakeModel,
                PiperExe = string.Empty,
                PiperVoice = string.Empty,
                MaxSpeechSeconds = 10
            };

            var transcriber = new ScriptedDetailedTranscriber();
            var captureFactory = new SilentValidAudioCaptureFactory();
            var synth = new StubSpeechSynthesizer();
            var player = new StubAudioPlayer();

            using var voiceService = new VoiceSessionService(
                speechSettings,
                captureFactory,
                transcriber,
                synth,
                player,
                inGameAdvisor,
                delayAsync: null,
                micTestDuration: null,
                historyStore: historyStore,
                logger: NullLogger<VoiceSessionService>.Instance,
                speechRecoveryService: recovery);

            // Start real Web app with our controlled voiceService so we test POST /api/voice/confirm & /api/voice/reject over HTTP!
            await using var app = WebDashboardApp.Create(
                args: ["--logging:loglevel:default=Warning"],
                portOverride: 0,
                contentRootOverride: webContentRoot,
                advisorProviderOverride: advisorFake,
                voiceSessionServiceOverride: voiceService);
            await app.StartAsync();

            var server = app.Services.GetRequiredService<IServer>();
            var address = server.Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var http = new HttpClient { BaseAddress = new Uri(address) };

            // --- Scenario 1: Medium confidence ("Legeda şeyhini salalım mı?") triggers 1 bounded second pass -> still medium -> AwaitingConfirmation (0 Gemini calls!) -> Confirm -> 1 Gemini call on SAME InteractionId ---
            transcriber.EnqueueResult(new WhisperTranscriptionResult("Legeda şeyhini salalım mı?", 0.54, 0.35, 0.08, 1, true, 300));
            transcriber.EnqueueResult(new WhisperTranscriptionResult("Legeda şeyhini salalım mı?", 0.61, 0.42, 0.07, 1, true, 300, UsedSecondPass: true));

            var s1 = voiceService.StartRecording(new VoiceStartRequest(UseCampaignContext: true, SpeakAnswer: false, MaxDurationSeconds: 10));
            Require(s1.Accepted && !string.IsNullOrWhiteSpace(s1.SessionId), "StartRecording failed.");
            var sessionId1 = s1.SessionId!;
            await voiceService.StopRecordingAsync(sessionId1);

            await WaitUntilAsync(() => voiceService.GetStatus().State == "AwaitingConfirmation", TimeSpan.FromSeconds(5),
                "Voice session did not enter AwaitingConfirmation.");
            Require(advisorFake.AskCalls == 0, $"Medium confidence MUST NOT call Gemini before user confirms! Calls={advisorFake.AskCalls}");
            Require(transcriber.CallCount <= 2, $"Selective second pass must be bounded to at most 1 retry (<=2 total), saw {transcriber.CallCount}.");

            var statusAwaiting = voiceService.GetStatus();
            Require(statusAwaiting.ConfirmationRequired &&
                    !string.IsNullOrWhiteSpace(statusAwaiting.ConfirmationPromptTr) &&
                    statusAwaiting.Transcript == "Legeda şeyhini salalım mı?" &&
                    statusAwaiting.NormalizedInterpretation is not null &&
                    statusAwaiting.NormalizedInterpretation.Contains("Lageta", StringComparison.Ordinal),
                "AwaitingConfirmation status must expose both Transcript and NormalizedInterpretation.");

            // Confirm via HTTP POST /api/voice/confirm
            var confirmHttp = await http.PostAsJsonAsync("/api/voice/confirm", new { sessionId = sessionId1 });
            Require(confirmHttp.StatusCode == HttpStatusCode.OK, $"POST /api/voice/confirm failed: {confirmHttp.StatusCode}");

            await WaitUntilAsync(() => voiceService.GetStatus().State == "Idle" && !string.IsNullOrWhiteSpace(voiceService.GetStatus().Answer),
                TimeSpan.FromSeconds(5), "Confirmed voice session did not finish.");
            Require(advisorFake.AskCalls == 1, $"Confirmed voice session must invoke Gemini exactly once, got {advisorFake.AskCalls}.");
            Require(advisorFake.LastQuestion.Contains("Lageta", StringComparison.Ordinal),
                $"Confirmed question sent to Gemini was not the normalized Lageta query: '{advisorFake.LastQuestion}'");

            var histEntries = historyStore.GetSnapshot().Entries;
            var entry1 = histEntries.FirstOrDefault(e => e.InteractionId == sessionId1);
            Require(entry1 is not null && entry1.RawTranscript == "Legeda şeyhini salalım mı?" &&
                    entry1.NormalizedInterpretation is not null && entry1.NormalizedInterpretation.Contains("Lageta", StringComparison.Ordinal),
                "History entry must keep the same InteractionId with separate RawTranscript & NormalizedInterpretation.");

            // --- Scenario 2: Medium confidence -> Reject via POST /api/voice/reject -> 0 additional Gemini calls ---
            transcriber.EnqueueResult(new WhisperTranscriptionResult("Legeda şeyhini salalım mı?", 0.62, 0.45, 0.05, 1, true, 280));
            transcriber.EnqueueResult(new WhisperTranscriptionResult("Legeda şeyhini salalım mı?", 0.63, 0.46, 0.05, 1, true, 280, UsedSecondPass: true));
            var s2 = voiceService.StartRecording(new VoiceStartRequest(true, false, 10));
            await voiceService.StopRecordingAsync(s2.SessionId);
            await WaitUntilAsync(() => voiceService.GetStatus().State == "AwaitingConfirmation", TimeSpan.FromSeconds(5),
                "Scenario 2 did not enter AwaitingConfirmation.");

            var rejectHttp = await http.PostAsJsonAsync("/api/voice/reject", new { sessionId = s2.SessionId });
            Require(rejectHttp.StatusCode == HttpStatusCode.OK, "POST /api/voice/reject failed.");
            Require(voiceService.GetStatus().State == "Idle" && !voiceService.GetStatus().ConfirmationRequired,
                "Rejected confirmation must return cleanly to Idle.");
            Require(advisorFake.AskCalls == 1, "Rejected confirmation MUST NOT invoke Gemini.");

            // --- Scenario 3: Low confidence gibberish -> Error/Rejected -> 0 additional Gemini calls ---
            transcriber.EnqueueResult(new WhisperTranscriptionResult("mmm uh", 0.20, 0.10, 0.90, 1, true, 220));
            var s3 = voiceService.StartRecording(new VoiceStartRequest(true, false, 10));
            await voiceService.StopRecordingAsync(s3.SessionId);
            await WaitUntilAsync(() => voiceService.GetStatus().State == "Error", TimeSpan.FromSeconds(5),
                "Low-confidence gibberish did not terminate in Error/Rejected state.");
            Require(advisorFake.AskCalls == 1, "Low-confidence rejection MUST NOT invoke Gemini.");

            await app.StopAsync();
        }
        finally
        {
            try { Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    private static GameDataDataset BuildMiniDataset()
    {
        var emptyCaps = new TroopCapabilities(false, null, false, false, false, false, false, false, 1);
        var emptySkills = new TroopSkills(null, new Dictionary<string, int>(), new Dictionary<string, int>(), new Dictionary<string, int>());
        var emptyEquip = Array.Empty<TroopEquipmentSet>();

        var troops = new[]
        {
            new TroopDefinition("vlandian_footman", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Vlandian Footman", "vlandian_footman_key", "Vlandian Footman", "vlandia", "Soldier", "Infantry", TroopKind.CombatTroop, TroopRole.Infantry, null, 11, 2, false, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, [new TroopUpgradeTarget("vlandian_infantry", null)]),
            new TroopDefinition("vlandian_infantry", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Vlandian Infantry", "vlandian_infantry_key", "Vlandian Infantry", "vlandia", "Soldier", "Infantry", TroopKind.CombatTroop, TroopRole.Infantry, null, 16, 3, false, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, Array.Empty<TroopUpgradeTarget>()),
            new TroopDefinition("vlandian_squire", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Vlandian Squire", "vlandian_squire_key", "Vlandian Squire", "vlandia", "Soldier", "Cavalry", TroopKind.CombatTroop, TroopRole.Cavalry, null, 11, 2, false, false, false, false, false, false, false, "war_horse", emptyCaps, emptySkills, emptyEquip, [new TroopUpgradeTarget("vlandian_gallant", "war_horse")]),
            new TroopDefinition("imperial_legionary", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Imperial Legionary", "imperial_legionary_key", "Imperial Legionary", "empire", "Soldier", "Infantry", TroopKind.CombatTroop, TroopRole.Infantry, null, 26, 5, false, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, Array.Empty<TroopUpgradeTarget>()),
            new TroopDefinition("vlandian_vanguard", "SandBoxCore", "spnpccharacters.xml", "Singleplayer", "Vlandian Vanguard", "vlandian_vanguard_key", "Vlandian Vanguard", "vlandia", "Soldier", "Cavalry", TroopKind.CombatTroop, TroopRole.Cavalry, null, 26, 5, false, false, false, false, false, false, false, null, emptyCaps, emptySkills, emptyEquip, Array.Empty<TroopUpgradeTarget>())
        };

        var cultures = new[]
        {
            new CultureDefinition("vlandia", "SandBoxCore", "spcultures.xml", "Vlandia", null, "Vlandia", true, false, null, null, null, null),
            new CultureDefinition("empire", "SandBoxCore", "spcultures.xml", "Empire", null, "Empire", true, false, null, null, null, null)
        };

        var localizations = new[]
        {
            new TroopLocalization("vlandian_footman", "vlandian_footman_key", "tr", "Vlandiya Yayası", "SandBoxCore"),
            new TroopLocalization("vlandian_infantry", "vlandian_infantry_key", "tr", "Vlandiya Piyadesi", "SandBoxCore"),
            new TroopLocalization("vlandian_squire", "vlandian_squire_key", "tr", "Vlandiya Yaveri", "SandBoxCore"),
            new TroopLocalization("imperial_legionary", "imperial_legionary_key", "tr", "İmparatorluk Lejyoneri", "SandBoxCore"),
            new TroopLocalization("vlandian_vanguard", "vlandian_vanguard_key", "tr", "Vlandiya Öncüsü", "SandBoxCore")
        };

        var stats = new ExtractionStatistics(5, 5, 0, 0, 5, 0, 0, 0, 5, 0, 0, 0, 5, 5, 5, 0, 0, 0, 0, new Dictionary<string, int>());
        var manifest = new GameDataManifest(1, "v1.4.8.119303", "119303", FixedUtcNow, "synthetic-hash", false, Array.Empty<SourceModuleInfo>(), stats, Array.Empty<DataDiagnostic>());
        return new GameDataDataset(manifest, cultures, Array.Empty<ItemDefinition>(), Array.Empty<EquipmentRosterDefinition>(), Array.Empty<SkillSetDefinition>(), troops, localizations);
    }

    private static CampaignSnapshot BuildRichV8Snapshot(bool includeBattle = true) => new()
    {
        SchemaVersion = SnapshotConstants.SchemaVersionV8,
        SessionId = "v050-web-e2e",
        CapturedAtUtc = FixedUtcNow,
        Source = SnapshotConstants.SourceGameBridge,
        GameState = SnapshotConstants.GameStateCampaign,
        PlayerName = "Geralt",
        ClanName = "of Rivia",
        Culture = "vlandia",
        Gold = 45000,
        TroopCount = 42,
        Roster = new PartyRosterSnapshot
        {
            CaptureStatus = PartyRosterCaptureStatus.Complete,
            Entries =
            [
                new PartyRosterEntry { TroopStringId = "main_hero", Count = 1, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Geralt", RuntimeCultureId = "vlandia" },
                new PartyRosterEntry { TroopStringId = "vlandian_footman", Count = 21, WoundedCount = 2, IsHero = false },
                new PartyRosterEntry { TroopStringId = "vlandian_squire", Count = 20, WoundedCount = 0, IsHero = false }
            ],
            CapturedTotalCount = 42,
            CapturedWoundedCount = 2,
            DiagnosticCodes = Array.Empty<string>()
        },
        PrisonerRoster = new PrisonerRosterSnapshot
        {
            CaptureStatus = PrisonerRosterCaptureStatus.Complete,
            Entries =
            [
                new PrisonerRosterEntry { TroopStringId = "imperial_legionary", Count = 5, IsHero = false },
                new PrisonerRosterEntry { TroopStringId = "lord_1_1", Count = 1, IsHero = true, RuntimeDisplayName = "Lucon", RuntimeCultureId = "empire" }
            ],
            CapturedTotalCount = 6,
            DiagnosticCodes = Array.Empty<string>()
        },
        WorldContext = new WorldContextSnapshot
        {
            CaptureStatus = WorldContextCaptureStatus.Complete,
            PlayerFactionId = "vlandia",
            PlayerFactionName = "Vlandiya",
            PlayerKingdomId = "vlandia",
            PlayerKingdomName = "Vlandiya",
            Settlements =
            [
                new SettlementStatusSnapshot { SettlementId = "town_EW2", Name = "Lageta", SettlementType = SettlementTypes.Town, OwnerFactionName = "Batı İmparatorluğu", GarrisonCount = 180, MilitiaCount = 140 },
                new SettlementStatusSnapshot { SettlementId = "town_ES4", Name = "Poros", SettlementType = SettlementTypes.Town, OwnerFactionName = "Güney İmparatorluğu", GarrisonCount = 210, MilitiaCount = 160 }
            ],
            DiagnosticCodes = Array.Empty<string>()
        },
        PartyUpgrades = new PartyUpgradeSnapshot
        {
            CaptureStatus = WorldContextCaptureStatus.Complete,
            PlayerGold = 45000,
            TotalUpgradeReadyCount = 7,
            Entries =
            [
                new PartyTroopUpgradeEntrySnapshot
                {
                    TroopStringId = "vlandian_footman",
                    Count = 21,
                    WoundedCount = 2,
                    CurrentXp = 4200,
                    EligibilityState = PartyUpgradeEligibilityStates.EligibleNow,
                    TotalEligibleCount = 7,
                    Targets =
                    [
                        new PartyTroopUpgradeTargetSnapshot
                        {
                            TargetStringId = "vlandian_infantry",
                            TargetDisplayName = "Vlandiya Piyadesi",
                            RequiredXpPerTroop = 600,
                            RequiredGoldPerTroop = 50,
                            HasRequiredItems = true,
                            HasRequiredPerks = true,
                            XpReadyCount = 7,
                            EligibleCount = 7,
                            EligibilityState = PartyUpgradeEligibilityStates.EligibleNow
                        }
                    ]
                },
                new PartyTroopUpgradeEntrySnapshot
                {
                    TroopStringId = "vlandian_squire",
                    Count = 20,
                    WoundedCount = 0,
                    CurrentXp = 1800,
                    EligibilityState = PartyUpgradeEligibilityStates.MissingResources,
                    TotalEligibleCount = 0,
                    Targets =
                    [
                        new PartyTroopUpgradeTargetSnapshot
                        {
                            TargetStringId = "vlandian_gallant",
                            TargetDisplayName = "Vlandiya Yiğidi",
                            RequiredXpPerTroop = 900,
                            RequiredGoldPerTroop = 100,
                            RequiredItemCategoryId = "war_horse",
                            RequiredItemCategoryName = "Savaş Atı",
                            AvailableRequiredItemCount = 0,
                            HasRequiredItems = false,
                            HasRequiredPerks = true,
                            XpReadyCount = 2,
                            EligibleCount = 0,
                            EligibilityState = PartyUpgradeEligibilityStates.MissingResources
                        }
                    ]
                }
            ],
            DiagnosticCodes = Array.Empty<string>()
        },
        PrisonerRecruitment = new PrisonerRecruitmentSnapshot
        {
            CaptureStatus = WorldContextCaptureStatus.Complete,
            TotalRecruitableNowCount = 2,
            Entries =
            [
                new PrisonerRecruitmentEntrySnapshot
                {
                    TroopStringId = "imperial_legionary",
                    Count = 5,
                    IsHero = false,
                    RecruitmentState = PrisonerRecruitmentStates.RecruitableNow,
                    RecruitableNowCount = 2,
                    CurrentConformity = 640,
                    ConformityNeededPerPrisoner = 300,
                    ConformityGainPerHour = 12.5f,
                    EstimatedHoursToNextRecruitable = 20.8f,
                    MoraleEffectPerRecruit = -2
                },
                new PrisonerRecruitmentEntrySnapshot
                {
                    TroopStringId = "lord_1_1",
                    Count = 1,
                    IsHero = true,
                    RuntimeDisplayName = "Lucon",
                    RuntimeCultureId = "empire",
                    RecruitmentState = PrisonerRecruitmentStates.Restricted,
                    RecruitableNowCount = 0,
                    RestrictionReason = "Esir kahramanlar normal esir alımıyla katılamaz."
                }
            ],
            DiagnosticCodes = Array.Empty<string>()
        },
        BattleContext = includeBattle
            ? new LiveBattleSnapshot
            {
                CaptureStatus = WorldContextCaptureStatus.Complete,
                BattleId = "battle_lageta_01",
                CapturedAtUtc = FixedUtcNow,
                MissionMode = "Battle",
                BattleType = "FieldBattle",
                TerrainType = "Plain",
                PlayerSide = BattleSides.Defender,
                BattleSize = 400,
                IsDeploymentOver = true,
                MissionTimeSeconds = 80f,
                FriendlySide = new BattleSideSnapshot
                {
                    SideRole = BattleSides.Defender,
                    CommanderName = "Geralt",
                    FactionName = "Vlandiya",
                    CampaignCurrentTroopCount = 39,
                    DeployedActiveCount = 39,
                    RemainingReinforcementsCount = 0,
                    Formations = [new BattleFormationSnapshot { FormationClass = "Infantry", UnitCount = 21, ArrangementOrder = "ArrangementOrderShieldWall" }]
                },
                EnemySide = new BattleSideSnapshot
                {
                    SideRole = BattleSides.Attacker,
                    CommanderName = "Garios",
                    FactionName = "Batı İmparatorluğu",
                    CampaignCurrentTroopCount = 82,
                    DeployedActiveCount = 54,
                    RemainingReinforcementsCount = 28,
                    Formations = [new BattleFormationSnapshot { FormationClass = "Cavalry", UnitCount = 24, MovementOrder = "MovementOrderCharge" }]
                },
                DiagnosticCodes = Array.Empty<string>()
            }
            : null
    };

    private static async Task WaitUntilAsync(Func<bool> predicate, TimeSpan timeout, string message)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (predicate()) return;
            await Task.Delay(20);
        }
        throw new InvalidOperationException(message);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private sealed class CountingAdvisorProvider : IAdvisorProvider
    {
        public string ProviderDisplayName => "FakeTestAdvisor";
        public string ModelName => "gemma-4-26b-a4b-it";
        public int AskCalls { get; private set; }
        public string LastQuestion { get; private set; } = string.Empty;

        public Task CheckAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<string> AskAsync(string question, byte[]? screenshot = null, AdvisorContextEnvelope? context = null, CancellationToken cancellationToken = default)
        {
            AskCalls++;
            LastQuestion = question;
            return Task.FromResult("Lageta için kuşatma analizi tamamlandı.");
        }

        public void ClearHistory() { }
    }

    private sealed class ScriptedDetailedTranscriber : ISpeechTranscriber
    {
        private readonly Queue<WhisperTranscriptionResult> _queue = new();
        public int CallCount { get; private set; }
        public bool IsWhisperAvailable => true;
        public string? LastVadFallbackNote => null;

        public SpeechAvailabilitySnapshot GetAvailabilitySnapshot() => new(
            ResolvedSpeechRoot: "synthetic",
            WhisperCode: WhisperAvailabilityCode.Ready,
            WhisperStatusTr: "Whisper çalışmaya hazır",
            WhisperExePath: "whisper-cli.exe",
            WhisperExeExists: true,
            WhisperModelPath: "ggml-small.bin",
            WhisperModelExists: true,
            PiperCode: PiperAvailabilityCode.Ready,
            PiperStatusTr: "Piper hazır",
            PiperExePath: "piper.exe",
            PiperExeExists: true,
            PiperVoicePath: "tr.onnx",
            PiperVoiceExists: true,
            PiperVoiceConfigExists: true);

        public void EnqueueResult(WhisperTranscriptionResult result) => _queue.Enqueue(result);

        public Task<string> TranscribeAsync(string wavPath, CancellationToken cancellationToken = default)
        {
            CallCount++;
            var next = _queue.Count > 0 ? _queue.Dequeue() : new WhisperTranscriptionResult("Ordumun durumu nasıl?", 0.95, 0.9, 0.01, 1, true, 200);
            return Task.FromResult(next.RawTranscript);
        }

        public Task<WhisperTranscriptionResult> TranscribeDetailedAsync(string wavPath, string? promptOverride = null, CancellationToken cancellationToken = default)
        {
            CallCount++;
            var next = _queue.Count > 0 ? _queue.Dequeue() : new WhisperTranscriptionResult("Ordumun durumu nasıl?", 0.95, 0.9, 0.01, 1, true, 200);
            return Task.FromResult(next);
        }
    }

    private sealed class SilentValidAudioCaptureFactory : IAudioCaptureFactory
    {
        public IReadOnlyList<MicrophoneDeviceInfo> EnumerateDevices() => [new MicrophoneDeviceInfo(0, "Test Mic", 1)];
        public SelectedMicrophoneStatus DescribeSelectedDevice(int configuredIndex) =>
            new(true, 0, "Test Mic", "Mikrofon: Test Mic (0)");
        public IAudioCaptureSession Create(string outputWavPath, int deviceNumber)
        {
            File.WriteAllBytes(outputWavPath, new byte[64]);
            return new StubCaptureSession();
        }
    }

    private sealed class StubCaptureSession : IAudioCaptureSession
    {
        private readonly TaskCompletionSource<Exception?> _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<Exception?> Stopped => _stopped.Task;
        public void Start() { }
        public Task<PcmSpeechDetector> StopAsync()
        {
            var detector = new PcmSpeechDetector();
            var pcm = new byte[32000];
            for (var i = 0; i < pcm.Length; i += 2)
            {
                short sample = (short)((i % 4 == 0) ? 10000 : -10000);
                pcm[i] = (byte)(sample & 0xFF);
                pcm[i + 1] = (byte)((sample >> 8) & 0xFF);
            }
            detector.Add(pcm);
            _stopped.TrySetResult(null);
            return Task.FromResult(detector);
        }
        public void Dispose() { _stopped.TrySetResult(null); }
    }

    private sealed class StubSpeechSynthesizer : ISpeechSynthesizer
    {
        public bool IsPiperAvailable => false;
        public Task SynthesizeAsync(string text, string wavPath, CancellationToken cancellationToken = default)
        {
            File.WriteAllBytes(wavPath, new byte[64]);
            return Task.CompletedTask;
        }
    }

    private sealed class StubAudioPlayer : IAudioPlayer
    {
        public Task PlayAsync(string wavPath, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
