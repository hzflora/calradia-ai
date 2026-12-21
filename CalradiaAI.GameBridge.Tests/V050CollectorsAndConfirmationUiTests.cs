using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using CalradiaAI.Contracts;
using CalradiaAI.GameBridge;

internal static class V050CollectorsAndConfirmationUiTests
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    public static (string Name, Action Run)[] GetTests() => new (string Name, Action Run)[]
    {
        ("v0.5.0.0 PartyUpgradeCollector: hazır/yetersiz XP/eksik at-yetenek-altın/hedefsiz/bilinmiyor sınıflandırması ve sıfır sahte hazır", CheckPartyUpgradeCollector),
        ("v0.5.0.0 PrisonerRecruitmentCollector: hemen katılabilir/henüz değil+süre/kısıtlı kahraman/bilinmiyor ve sıfır uydurma olasılık", CheckPrisonerRecruitmentCollector),
        ("v0.5.0.0 BattleSnapshotCollector: dost/düşman ayrımı, kampanya vs sahadaki asker, formasyon, takviye, kayıp ve eksik veri", CheckBattleSnapshotCollector),
        ("v0.5.0.0 V8 CampaignSnapshotFactory ve TaleWorlds bağımsızlığı: 3 yeni toplayıcıda sıfır TaleWorlds referansı", CheckV8FactoryAndArchitectureBoundaries),
        ("v0.5.0.0 F10 ses onay çubuğu, ham vs yorumlanan metin ayrımı, duyarlı çekmece boyutu ve XML bağlamaları", CheckF10ConfirmationUiAndBindings)
    };

    private static void CheckPartyUpgradeCollector()
    {
        var raw = new[]
        {
            // 1. Eligible now (enough XP, gold, items, perks -> 4 ready out of 10)
            new RawPartyUpgradeElement(
                troopStringId: "vlandian_footman",
                isHero: false,
                count: 10,
                woundedCount: 2,
                currentXp: 2450,
                isTroopUpgradeable: true,
                targets: new[]
                {
                    new RawPartyUpgradeTarget("vlandian_infantry", "Vlandiya Piyadesi", 600, 50, null, null, null, true, true, null, true)
                }),
            // 2. Insufficient XP (XP = 200 < 600) -> MUST NEVER be marked EligibleNow
            new RawPartyUpgradeElement(
                troopStringId: "vlandian_recruit",
                isHero: false,
                count: 8,
                woundedCount: 0,
                currentXp: 200,
                isTroopUpgradeable: true,
                targets: new[]
                {
                    new RawPartyUpgradeTarget("vlandian_footman", "Vlandiya Yayası", 600, 20, null, null, null, true, true, null, true)
                }),
            // 3. Missing war_horse item despite enough XP -> MissingResources, EligibleCount == 0
            new RawPartyUpgradeElement(
                troopStringId: "vlandian_squire",
                isHero: false,
                count: 6,
                woundedCount: 1,
                currentXp: 3000,
                isTroopUpgradeable: true,
                targets: new[]
                {
                    new RawPartyUpgradeTarget("vlandian_gallant", "Vlandiya Yiğidi", 900, 100, "war_horse", "Savaş Atı", 0, false, true, null, false)
                }),
            // 4. Missing perk (e.g. Disciplinarian / Veteran's Respect for bandit) -> MissingResources
            new RawPartyUpgradeElement(
                troopStringId: "mountain_bandits_chief",
                isHero: false,
                count: 3,
                woundedCount: 0,
                currentXp: 2000,
                isTroopUpgradeable: true,
                targets: new[]
                {
                    new RawPartyUpgradeTarget("vlandian_champion", "Vlandiya Şampiyonu", 800, 150, null, null, null, true, false, "Kıdemli Saygısı", false)
                }),
            // 5. Missing gold (player gold = 1000, target requires 2500/troop) -> MissingResources
            new RawPartyUpgradeElement(
                troopStringId: "expensive_guard",
                isHero: false,
                count: 2,
                woundedCount: 0,
                currentXp: 5000,
                isTroopUpgradeable: true,
                targets: new[]
                {
                    new RawPartyUpgradeTarget("royal_guard", "Kraliyet Muhafızı", 1000, 2500, null, null, null, true, true, null, true)
                }),
            // 6. No upgrade targets (max tier)
            new RawPartyUpgradeElement(
                troopStringId: "vlandian_banner_knight",
                isHero: false,
                count: 5,
                woundedCount: 0,
                currentXp: 0,
                isTroopUpgradeable: false,
                targets: Array.Empty<RawPartyUpgradeTarget>()),
            // 7. Unknown eligibility (missing runtime XP)
            new RawPartyUpgradeElement(
                troopStringId: "unknown_xp_troop",
                isHero: false,
                count: 4,
                woundedCount: 0,
                currentXp: null,
                isTroopUpgradeable: null,
                targets: new[]
                {
                    new RawPartyUpgradeTarget("some_target", "Hedef", null, null, null, null, null, null, null, null, null)
                }),
            // 8. Hero must be excluded from troop upgrade entries
            new RawPartyUpgradeElement(
                troopStringId: "main_hero",
                isHero: true,
                count: 1,
                woundedCount: 0,
                currentXp: 0,
                isTroopUpgradeable: false,
                targets: Array.Empty<RawPartyUpgradeTarget>())
        };

        var snap = PartyUpgradeCollector.BuildPartyUpgradeSnapshot(raw, playerGold: 1000, sourceAvailable: true);
        Require(snap.CaptureStatus == WorldContextCaptureStatus.Complete, "Expected Complete upgrade snapshot.");
        Require(snap.TotalUpgradeReadyCount == 4, $"Expected exactly 4 eligible troops, got {snap.TotalUpgradeReadyCount}.");
        Require(!snap.Entries.Any(e => e.TroopStringId == "main_hero"), "Heroes must not appear as troop upgrade entries.");

        var byId = snap.Entries.ToDictionary(e => e.TroopStringId, StringComparer.Ordinal);
        Require(byId["vlandian_footman"].EligibilityState == PartyUpgradeEligibilityStates.EligibleNow &&
                byId["vlandian_footman"].TotalEligibleCount == 4 &&
                byId["vlandian_footman"].WoundedCount == 2,
            "vlandian_footman should have 4 ready and preserve wounded=2.");
        Require(byId["vlandian_recruit"].EligibilityState == PartyUpgradeEligibilityStates.InsufficientExperience &&
                byId["vlandian_recruit"].TotalEligibleCount == 0,
            "vlandian_recruit must be InsufficientExperience with 0 ready.");
        Require(byId["vlandian_squire"].EligibilityState == PartyUpgradeEligibilityStates.MissingResources &&
                byId["vlandian_squire"].Targets[0].XpReadyCount == 3 &&
                byId["vlandian_squire"].Targets[0].EligibleCount == 0 &&
                byId["vlandian_squire"].Targets[0].AvailableRequiredItemCount == 0,
            "vlandian_squire must be MissingResources with XpReadyCount=3 and EligibleCount=0.");
        Require(byId["mountain_bandits_chief"].EligibilityState == PartyUpgradeEligibilityStates.MissingResources &&
                byId["mountain_bandits_chief"].Targets[0].RequiredPerkName == "Kıdemli Saygısı",
            "Bandit missing perk must be MissingResources.");
        Require(byId["expensive_guard"].EligibilityState == PartyUpgradeEligibilityStates.MissingResources &&
                byId["expensive_guard"].TotalEligibleCount == 0,
            "Missing gold must be MissingResources with 0 ready.");
        Require(byId["vlandian_banner_knight"].EligibilityState == PartyUpgradeEligibilityStates.NoUpgradeTargets,
            "Max tier troop must be NoUpgradeTargets.");
        Require(byId["unknown_xp_troop"].EligibilityState == PartyUpgradeEligibilityStates.UnknownEligibility &&
                byId["unknown_xp_troop"].TotalEligibleCount == null,
            "Unknown runtime XP must be UnknownEligibility with null count (never false 0 or ready).");

        // Unavailable source
        var unavail = PartyUpgradeCollector.BuildPartyUpgradeSnapshot(null, null, sourceAvailable: false);
        Require(unavail.CaptureStatus == WorldContextCaptureStatus.Unavailable &&
                unavail.DiagnosticCodes.Contains(PartyUpgradeDiagnosticCodes.UpgradeModelUnavailable),
            "Unavailable upgrade source must report Unavailable with diagnostic.");
    }

    private static void CheckPrisonerRecruitmentCollector()
    {
        var raw = new[]
        {
            // 1. Recruitable now (2 of 5)
            new RawPrisonerRecruitmentElement(
                "imperial_legionary", 5, false, null, null,
                isRecruitable: true, recruitableNowCount: 2, currentConformity: 650,
                conformityNeededPerPrisoner: 300, conformityGainPerHour: 10f, moraleEffectPerRecruit: -2, restrictionReason: null),
            // 2. Not yet recruitable (conformity 150 / 300, gain 10/hr -> ~15 hours)
            new RawPrisonerRecruitmentElement(
                "vlandian_crossbowman", 3, false, null, null,
                isRecruitable: true, recruitableNowCount: 0, currentConformity: 150,
                conformityNeededPerPrisoner: 300, conformityGainPerHour: 10f, moraleEffectPerRecruit: -1, restrictionReason: null),
            // 3. Restricted Hero prisoner
            new RawPrisonerRecruitmentElement(
                "lord_1_1", 1, true, "Lucon", "empire",
                isRecruitable: false, recruitableNowCount: 0, currentConformity: null,
                conformityNeededPerPrisoner: null, conformityGainPerHour: null, moraleEffectPerRecruit: null,
                restrictionReason: "Esir kahramanlar normal esir alımıyla katılamaz."),
            // 4. Restricted high-tier troop (model says IsRecruitable=false)
            new RawPrisonerRecruitmentElement(
                "elite_tier6_guard", 2, false, null, null,
                isRecruitable: false, recruitableNowCount: 0, currentConformity: 0,
                conformityNeededPerPrisoner: 0, conformityGainPerHour: null, moraleEffectPerRecruit: null,
                restrictionReason: "Yüksek seviye esir doğrudan katılamaz."),
            // 5. Unknown recruitment metadata (all model signals null)
            new RawPrisonerRecruitmentElement(
                "mystery_prisoner", 4, false, null, null,
                isRecruitable: null, recruitableNowCount: null, currentConformity: null,
                conformityNeededPerPrisoner: null, conformityGainPerHour: null, moraleEffectPerRecruit: null, restrictionReason: null)
        };

        var snap = PrisonerRecruitmentCollector.BuildPrisonerRecruitmentSnapshot(raw, sourceAvailable: true);
        Require(snap.CaptureStatus == WorldContextCaptureStatus.Complete, "Expected Complete prisoner recruitment snapshot.");
        Require(snap.TotalRecruitableNowCount == 2, $"Expected 2 recruitable now, got {snap.TotalRecruitableNowCount}.");

        var byId = snap.Entries.ToDictionary(e => e.TroopStringId, StringComparer.Ordinal);
        Require(byId["imperial_legionary"].RecruitmentState == PrisonerRecruitmentStates.RecruitableNow &&
                byId["imperial_legionary"].RecruitableNowCount == 2,
            "imperial_legionary must be RecruitableNow with count 2.");
        Require(byId["vlandian_crossbowman"].RecruitmentState == PrisonerRecruitmentStates.NotYetRecruitable &&
                byId["vlandian_crossbowman"].RecruitableNowCount == 0 &&
                byId["vlandian_crossbowman"].EstimatedHoursToNextRecruitable.HasValue &&
                Math.Abs(byId["vlandian_crossbowman"].EstimatedHoursToNextRecruitable!.Value - 15.0f) < 0.2f,
            $"vlandian_crossbowman ETA should be ~15h, got {byId["vlandian_crossbowman"].EstimatedHoursToNextRecruitable}.");
        Require(byId["lord_1_1"].RecruitmentState == PrisonerRecruitmentStates.Restricted &&
                byId["lord_1_1"].IsHero && byId["lord_1_1"].RuntimeDisplayName == "Lucon",
            "Hero prisoner must be Restricted with preserved runtime name.");
        Require(byId["elite_tier6_guard"].RecruitmentState == PrisonerRecruitmentStates.Restricted,
            "Non-recruitable tier6 prisoner must be Restricted.");
        Require(byId["mystery_prisoner"].RecruitmentState == PrisonerRecruitmentStates.Unknown &&
                byId["mystery_prisoner"].RecruitableNowCount == null &&
                byId["mystery_prisoner"].EstimatedHoursToNextRecruitable == null,
            "Unknown prisoner must stay Unknown with null counts/ETA (never fabricated).");
    }

    private static void CheckBattleSnapshotCollector()
    {
        var raw = new RawBattleSnapshotData
        {
            BattleId = "field_01",
            CapturedAtUtc = FixedUtcNow,
            MissionMode = "Battle",
            BattleType = "FieldBattle",
            SceneName = "battle_terrain_plain",
            TerrainType = "Plain",
            PlayerSide = BattleSides.Attacker,
            BattleSize = 500,
            IsDeploymentOver = true,
            MissionTimeSeconds = 120.5f,
            FriendlySide = new RawBattleSideData
            {
                SideRole = BattleSides.Attacker,
                CommanderName = "Geralt",
                FactionName = "Vlandiya",
                ParticipatingPartyCount = 1,
                CampaignStartingHealthyCount = 80,
                CampaignCurrentTroopCount = 72,
                DeployedActiveCount = 50,
                RemainingReinforcementsCount = 22,
                IsReinforcementEnabled = true,
                IsSideDepleted = false,
                KilledCount = 3,
                WoundedCount = 5,
                RoutedCount = 0,
                TotalCasualtiesCount = 8,
                Formations = new List<RawBattleFormationData>
                {
                    new RawBattleFormationData
                    {
                        FormationClass = "Infantry",
                        UnitCount = 30,
                        ArrangementOrder = "ArrangementOrderShieldWall",
                        MovementOrder = "MovementOrderAdvance",
                        InfantryRatio = 1.0f,
                        ShieldRatio = 0.8f
                    },
                    new RawBattleFormationData
                    {
                        FormationClass = "Ranged",
                        UnitCount = 20,
                        ArrangementOrder = "ArrangementOrderLoose",
                        FiringOrder = "FiringOrderFireAtWill",
                        RangedRatio = 1.0f
                    }
                }
            },
            EnemySide = new RawBattleSideData
            {
                SideRole = BattleSides.Defender,
                CommanderName = "Garios",
                FactionName = "Batı İmparatorluğu",
                ParticipatingPartyCount = 2,
                CampaignStartingHealthyCount = 120,
                CampaignCurrentTroopCount = 105,
                DeployedActiveCount = 60,
                RemainingReinforcementsCount = 45,
                IsReinforcementEnabled = true,
                IsSideDepleted = false,
                KilledCount = 7,
                WoundedCount = 8,
                RoutedCount = 0,
                TotalCasualtiesCount = 15,
                Formations = new List<RawBattleFormationData>
                {
                    new RawBattleFormationData
                    {
                        FormationClass = "Cavalry",
                        UnitCount = 25,
                        ArrangementOrder = "ArrangementOrderSkein",
                        MovementOrder = "MovementOrderCharge",
                        CavalryRatio = 1.0f
                    }
                }
            }
        };

        var snap = BattleSnapshotCollector.BuildLiveBattleSnapshot(raw);
        Require(snap != null && snap.CaptureStatus == WorldContextCaptureStatus.Complete, "Expected Complete battle snapshot.");
        Require(snap!.PlayerSide == BattleSides.Attacker, "PlayerSide mismatch.");
        Require(snap.FriendlySide!.CampaignCurrentTroopCount == 72 &&
                snap.FriendlySide.DeployedActiveCount == 50 &&
                snap.FriendlySide.RemainingReinforcementsCount == 22,
            "Friendly campaign vs deployed vs reinforcement separation failed.");
        Require(snap.EnemySide!.CampaignCurrentTroopCount == 105 &&
                snap.EnemySide.DeployedActiveCount == 60 &&
                snap.EnemySide.RemainingReinforcementsCount == 45 &&
                snap.EnemySide.Formations.Count == 1 &&
                snap.EnemySide.Formations[0].FormationClass == "Cavalry",
            "Enemy battlefield separation failed.");

        // Partial battle when enemy formations/counts are unavailable
        raw.EnemySide = new RawBattleSideData { SideRole = BattleSides.Defender };
        var partial = BattleSnapshotCollector.BuildLiveBattleSnapshot(raw);
        Require(partial!.CaptureStatus == WorldContextCaptureStatus.Partial &&
                partial.DiagnosticCodes.Contains(BattleDiagnosticCodes.EnemyFormationsUnavailable) &&
                partial.EnemySide!.DeployedActiveCount == null,
            "Missing enemy battle telemetry must mark Partial + diagnostic and keep null counts.");
    }

    private static void CheckV8FactoryAndArchitectureBoundaries()
    {
        var upg = PartyUpgradeCollector.BuildPartyUpgradeSnapshot(Array.Empty<RawPartyUpgradeElement>(), 500, true);
        var pris = PrisonerRecruitmentCollector.BuildPrisonerRecruitmentSnapshot(Array.Empty<RawPrisonerRecruitmentElement>(), true);
        var snap = CampaignSnapshotFactory.CreateActiveV8Snapshot(
            sessionId: "v8-fac",
            capturedAtUtc: FixedUtcNow,
            gameState: SnapshotConstants.GameStateCampaign,
            playerName: "Geralt",
            clanName: "of Rivia",
            culture: "vlandia",
            gold: 500,
            troopCount: 0,
            roster: new PartyRosterSnapshot { CaptureStatus = PartyRosterCaptureStatus.Complete, Entries = Array.Empty<PartyRosterEntry>(), CapturedTotalCount = 0, CapturedWoundedCount = 0, DiagnosticCodes = Array.Empty<string>() },
            prisonerRoster: new PrisonerRosterSnapshot { CaptureStatus = PrisonerRosterCaptureStatus.Complete, Entries = Array.Empty<PrisonerRosterEntry>(), CapturedTotalCount = 0, DiagnosticCodes = Array.Empty<string>() },
            worldContext: null,
            partyUpgrades: upg,
            prisonerRecruitment: pris,
            battleContext: null);

        Require(snap.SchemaVersion == SnapshotConstants.SchemaVersionV8, "CreateActiveV8Snapshot must produce SchemaVersion 8.");
        var validation = SnapshotValidator.Validate(snap, FixedUtcNow);
        Require(validation.IsValid, "V8 factory output failed validation: " + string.Join("; ", validation.Errors));

        // Zero TaleWorlds type references in the 3 detached collectors
        foreach (var t in new[] { typeof(PartyUpgradeCollector), typeof(PrisonerRecruitmentCollector), typeof(BattleSnapshotCollector) })
        {
            var refs = t.Assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToArray();
            Require(!refs.Any(n => n.StartsWith("TaleWorlds", StringComparison.OrdinalIgnoreCase)),
                $"Detached collector {t.Name} must not depend on TaleWorlds assemblies in test host.");
        }
    }

    private static void CheckF10ConfirmationUiAndBindings()
    {
        var sm = new AdvisorOverlayStateMachine(new AdvisorOverlayConfig());
        Require(!sm.HasPendingVoiceConfirmation, "Initial state must not have pending voice confirmation.");

        var awaitingStatus = new CompanionVoiceStatusResult(
            backendReachable: true,
            state: "AwaitingConfirmation",
            statusLabelTr: "Onay bekleniyor",
            sessionId: "v-conf-1",
            sequence: 3,
            isBusy: false,
            isRecording: false,
            microphoneAvailable: true,
            microphoneName: "Test Mic",
            whisperAvailable: true,
            piperAvailable: true,
            maxDurationSeconds: 15,
            useCampaignContext: true,
            speakAnswer: true,
            transcript: "Legeda şeyhini salalım mı?",
            answer: string.Empty,
            contextStatusLabelTr: string.Empty,
            contextStatusKind: "Neutral",
            elapsedMilliseconds: 0,
            errorMessageTr: string.Empty,
            ttsWarningTr: string.Empty,
            privacyNoticeTr: CompanionAdvisorClient.DefaultPrivacyNoticeTr,
            confirmationRequired: true,
            confirmationPromptTr: "Bunu mu demek istediniz: \"Lageta şehrine saldırmalı mıyım?\"");

        sm.ApplyVoiceStatusResult(awaitingStatus);
        Require(sm.HasPendingVoiceConfirmation &&
                sm.PendingVoiceConfirmationSessionId == "v-conf-1" &&
                sm.VoiceConfirmationPromptText.Contains("Lageta şehrine saldırmalı mıyım?", StringComparison.Ordinal),
            "State machine must expose pending confirmation prompt and session ID.");

        // Responsive drawer dimensions shrink timeline cleanly when confirmation banner is visible
        var normalDims = AdvisorDrawerAnimator.ComputeResponsiveDimensions(1920f, 1080f, false, false);
        var confirmDims = AdvisorDrawerAnimator.ComputeResponsiveDimensions(1920f, 1080f, false, true);
        Require(confirmDims.TimelineHeight < normalDims.TimelineHeight &&
                Math.Abs((normalDims.TimelineHeight - confirmDims.TimelineHeight) - AdvisorDrawerAnimator.VoiceConfirmationBannerExtraHeight) < 2f,
            "Drawer dimensions must reserve vertical space for VoiceConfirmationBanner.");

        // User message bubble preserves raw transcript and normalized interpretation separately
        var histEntry = new CompanionConversationEntry(
            interactionId: "v-conf-1",
            source: "Sesli",
            stage: "AwaitingConfirmation",
            statusLabelTr: "Onay bekleniyor",
            userQuestion: "Lageta şehrine saldırmalı mıyım?",
            assistantResponse: string.Empty,
            errorStage: string.Empty,
            errorMessageTr: string.Empty,
            ttsWarningTr: string.Empty,
            contextStatusLabelTr: string.Empty,
            elapsedMilliseconds: 0,
            rawTranscript: "Legeda şeyhini salalım mı?",
            normalizedInterpretation: "Lageta şehrine saldırmalı mıyım?",
            confirmationRequired: true,
            confirmationPromptTr: "Bunu mu demek istediniz: \"Lageta şehrine saldırmalı mıyım?\"");

        var messages = AdvisorChatTimelineBuilder.BuildMessages(new[] { histEntry });
        Require(messages.Length >= 2, "Expected user bubble + awaiting confirmation assistant bubble.");
        Require(messages[0].BodyText.Contains("Legeda şeyhini salalım mı?", StringComparison.Ordinal) &&
                messages[0].BodyText.Contains("CalradiaAI'nin anladığı: Lageta şehrine saldırmalı mıyım?", StringComparison.Ordinal),
            "User bubble must display both raw transcript and normalized interpretation distinctly.");

        sm.ClearPendingVoiceConfirmation();
        Require(!sm.HasPendingVoiceConfirmation && string.IsNullOrEmpty(sm.PendingVoiceConfirmationSessionId),
            "ClearPendingVoiceConfirmation must reset confirmation state.");

        // XML prefab binding verification
        var repoRoot = FindRepoRoot();
        var overlayXml = File.ReadAllText(Path.Combine(repoRoot, "CalradiaAI.GameBridge", "GUI", "Prefabs", "CalradiaAIAdvisorOverlay.xml"));
        var doc = XDocument.Parse(overlayXml);
        Require(doc.Root != null, "Overlay XML failed to parse.");
        foreach (var token in new[]
        {
            "VoiceConfirmationBanner",
            "@HasPendingVoiceConfirmation",
            "@VoiceConfirmationPromptText",
            "ExecuteConfirmVoiceInterpretation",
            "ExecuteRejectVoiceInterpretation",
            "@VoiceConfirmationYesText",
            "@VoiceConfirmationNoText"
        })
        {
            Require(overlayXml.Contains(token, StringComparison.Ordinal), "Overlay XML missing confirmation binding: " + token);
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Repository root not found.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
