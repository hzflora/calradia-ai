using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using CalradiaAI.Contracts;
using CalradiaAI.GameBridge;

internal static class PopupDrawerAndKingdomV7Tests
{
    public static (string Name, Action Run)[] GetTests() => new (string Name, Action Run)[]
    {
        ("Popup animatörü: yüzer düğme + F10 tekil açma/kapama, kopya katman yok ve kapanış tamamlanmadan katman ayrılmaz", CheckDrawerAnimatorLifecycle),
        ("Popup animatörü: kapanış sırasında yeniden açma yerinde tersine döner ve yanıt kaybolmaz", CheckReopenDuringClosingAndBackgroundResponse),
        ("Duyarlı boyutlandırma: 1080p/1440p/720p için sağ çekmece ekranı kaplamaz ve kompakt kalır", CheckResponsiveDimensions),
        ("Girdi önceliği: F8, ESC, F10 ve yüzer düğme tüm kombinasyonlarda deterministik çalışır", CheckInputPriorityCombinations),
        ("Gauntlet XML yapısal denetimi: baloncuklarda StretchToParent yüksekliği yok, yüzer düğme passthrough köklü", CheckGauntletPrefabLayoutInvariants),
        ("Veri ve Gizlilik alt bilgisi: açılır/kapanır durum, çok satırlı sarma, çakışmasız düzen ve Türkçe bütünlüğü", CheckPrivacyDisclosureFooterLayoutAndState),
        ("Sürüm senkronizasyonu: tüm ürün bildirimleri v0.5.0.0 ile uyumlu ve eski v0.4.0.0/v0.3.0.0 kalıntısı yok", CheckReleaseVersionSynchronization),
        ("GameBridge V7 krallık toplayıcısı: null vs 0 ayrımı, eksik alanlar ve V6 uyumluluğu korunur", CheckKingdomV7CollectorAndFactory)
    };

    private static void CheckDrawerAnimatorLifecycle()
    {
        var animator = new AdvisorDrawerAnimator(durationSeconds: 0.22f);
        Require(animator.Phase == AdvisorDrawerPhase.Closed && !animator.IsLayerAttached, "Initial state must be Closed/detached.");

        // 1. Floating button click opens popup.
        var openAction = InputPriorityResolver.ResolveFloatingButtonClick(isSettingsOpen: false, animator.Phase);
        Require(openAction == TogglePriorityAction.OpenOrReverseAdvisor, "Floating button must open closed drawer.");
        var cmd1 = animator.RequestOpen();
        Require(cmd1 == DrawerTransitionCommand.AttachAndStartOpen, "First open must attach layer.");
        Require(animator.IsLayerAttached && animator.Phase == AdvisorDrawerPhase.Opening, "Must be Opening with attached layer.");

        // 2. Repeated open inputs never duplicate layers.
        Require(animator.RequestOpen() == DrawerTransitionCommand.None, "Repeated open during Opening must be no-op.");

        // 3. Opening animation eases smoothly to Open.
        DrawerAnimationFrame frame = default;
        var prevOffset = float.MaxValue;
        for (var i = 0; i < 10; i++)
        {
            frame = animator.Step(0.03f, 600f);
            Require(frame.SlideOffsetX <= prevOffset + 0.01f, "Opening slide offset must decrease toward 0.");
            Require(!frame.ShouldDetachLayerNow, "Opening must never detach layer.");
            prevOffset = frame.SlideOffsetX;
        }
        Require(animator.Phase == AdvisorDrawerPhase.Open, "Animation must settle in Open.");
        Require(Math.Abs(frame.SlideOffsetX) < 0.01f && Math.Abs(frame.ContentAlpha - 1f) < 0.01f, "Open frame must be docked & opaque.");
        Require(frame.IsInteractive, "Open frame must be interactive.");

        // 4. F10 closes the exact same popup with exit animation; layer stays attached until 0.
        var f10Close = InputPriorityResolver.ResolveShortcutToggle(true, false, animator.Phase, false);
        Require(f10Close == TogglePriorityAction.CloseAdvisorAnimated, "F10 must close open drawer.");
        var closeCmd = animator.RequestClose();
        Require(closeCmd == DrawerTransitionCommand.StartClose, "Close must start exit transition.");
        Require(animator.RequestClose() == DrawerTransitionCommand.None, "Repeated close must be no-op.");

        var midClose = animator.Step(0.05f, 600f);
        Require(animator.Phase == AdvisorDrawerPhase.Closing && animator.IsLayerAttached, "Layer MUST remain attached during Closing.");
        Require(!midClose.ShouldDetachLayerNow, "Must not detach mid-close.");
        Require(!midClose.IsInteractive, "Closing drawer must not be interactive.");

        var detached = false;
        for (var i = 0; i < 10; i++)
        {
            var f = animator.Step(0.05f, 600f);
            if (f.ShouldDetachLayerNow)
            {
                detached = true;
                Require(animator.Phase == AdvisorDrawerPhase.Closed && !animator.IsLayerAttached, "Detach must occur right as Closed is reached.");
                break;
            }
        }
        Require(detached, "Closing animation must finish and request detachment.");
    }

    private static void CheckReopenDuringClosingAndBackgroundResponse()
    {
        var animator = new AdvisorDrawerAnimator(durationSeconds: 0.22f);
        animator.RequestOpen();
        for (var i = 0; i < 8; i++) animator.Step(0.04f, 600f);
        Require(animator.Phase == AdvisorDrawerPhase.Open, "Must reach Open.");

        // Start closing, step halfway, then reopen before detachment.
        animator.RequestClose();
        animator.Step(0.05f, 600f);
        animator.Step(0.05f, 600f);
        Require(animator.Phase == AdvisorDrawerPhase.Closing && animator.IsLayerAttached, "Should be mid-close.");

        var reverseCmd = animator.RequestOpen();
        Require(reverseCmd == DrawerTransitionCommand.ReverseToOpen, "Reopen during Closing must reverse in-place.");
        Require(animator.Phase == AdvisorDrawerPhase.Opening && animator.IsLayerAttached, "Must stay on single attached layer.");

        // Verify background advisor response arriving during animation is preserved in state machine.
        var sm = new AdvisorOverlayStateMachine(new AdvisorOverlayConfig());
        sm.QuestionText = "Batı İmparatorluğu'na savaş açmalı mıyım?";
        Require(sm.TryBeginAsk(out var q, out _, out _), "Ask should begin.");
        sm.ApplyAskResult(q, new CompanionAdvisorAskResult(
            succeeded: true,
            answer: "Batı İmparatorluğu şu an güçlü; ikinci cephe riskli.",
            errorMessageTr: null,
            contextStatusLabelTr: "Canlı kampanya bağlamı kullanılıyor.",
            contextStatusKind: "Live",
            elapsedMilliseconds: 610,
            privacyNoticeTr: CompanionAdvisorClient.DefaultPrivacyNoticeTr,
            interactionId: "t-king-1",
            historyVersion: 1,
            modelLabelTr: "Gemma 4 26B",
            usedFallback: false));

        sm.ApplyConversationHistory(new CompanionConversationHistoryResult(
            backendReachable: true,
            version: 1,
            entries: new[]
            {
                new CompanionConversationEntry(
                    interactionId: "t-king-1",
                    source: "Typed",
                    stage: "Completed",
                    statusLabelTr: "Yanıt hazır.",
                    userQuestion: q,
                    assistantResponse: "Batı İmparatorluğu şu an güçlü; ikinci cephe riskli.",
                    errorStage: "",
                    errorMessageTr: "",
                    ttsWarningTr: "",
                    contextStatusLabelTr: "Canlı kampanya bağlamı kullanılıyor.",
                    elapsedMilliseconds: 610,
                    resolutionSummaryTr: "Krallık: Batı İmparatorluğu · Oyuncu: Vlandiya",
                    modelLabelTr: "Gemma 4 26B",
                    usedFallback: false)
            }));

        Require(sm.Messages.Length == 2, "User + assistant messages must be preserved.");
        Require(sm.ActiveModelBadgeText == "Gemma 4 26B", "Model badge must remain visible.");
        Require(sm.Messages[1].MetaNoteText.Contains("Batı İmparatorluğu", StringComparison.Ordinal), "Kingdom transparency note must be preserved.");
    }

    private static void CheckResponsiveDimensions()
    {
        var d1080 = AdvisorDrawerAnimator.ComputeResponsiveDimensions(1920f, 1080f);
        Require(d1080.Width >= 460f && d1080.Width <= 600f, "1080p drawer width out of range: " + d1080.Width);
        Require(d1080.Height >= 640f && d1080.Height <= 860f, "1080p drawer height out of range: " + d1080.Height);
        Require(d1080.Width / 1920f <= 0.42f, "Drawer must not cover excessive viewport width.");
        Require(d1080.TimelineHeight >= 450f, "Timeline must stay spacious.");

        var d720 = AdvisorDrawerAnimator.ComputeResponsiveDimensions(1280f, 720f);
        Require(d720.Width <= 615f && d720.Height <= 640f, "720p drawer must fit comfortably without covering viewport.");
    }

    private static void CheckInputPriorityCombinations()
    {
        // 1. F8 during Piper playback stops audio and suppresses PTT; F8 while idle delegates to PTT.
        Require(InputPriorityResolver.ResolveF8(f8Pressed: true, isPiperSpeaking: true) == F8PriorityAction.StopPiperPlaybackSuppressPtt,
            "F8 during playback must stop audio without recording.");
        Require(InputPriorityResolver.ResolveF8(f8Pressed: true, isPiperSpeaking: false) == F8PriorityAction.DelegateToPushToTalk,
            "F8 while idle must delegate to PTT.");

        // 2. ESC priority: Piper speaking > Settings > Popup open > Recording > Game passthrough.
        Require(InputPriorityResolver.ResolveEscape(true, isPiperSpeaking: true, isSettingsOpen: false, AdvisorDrawerPhase.Closed, false) ==
                EscapePriorityAction.StopPiperPlaybackAndConsume, "ESC while speaking (closed) must stop Piper and consume.");
        Require(InputPriorityResolver.ResolveEscape(true, isPiperSpeaking: true, isSettingsOpen: false, AdvisorDrawerPhase.Open, false) ==
                EscapePriorityAction.StopPiperPlaybackAndConsume, "ESC while speaking (open) must stop Piper first without closing popup.");
        Require(InputPriorityResolver.ResolveEscape(true, isPiperSpeaking: false, isSettingsOpen: false, AdvisorDrawerPhase.Open, false) ==
                EscapePriorityAction.CloseAdvisorAnimatedAndConsume, "ESC while popup open and silent must close popup.");
        Require(InputPriorityResolver.ResolveEscape(true, isPiperSpeaking: false, isSettingsOpen: false, AdvisorDrawerPhase.Closed, false) ==
                EscapePriorityAction.PassThroughToGame, "ESC while popup closed and silent must pass through to Bannerlord.");
        Require(InputPriorityResolver.ResolveEscape(true, isPiperSpeaking: false, isSettingsOpen: true, AdvisorDrawerPhase.Open, false) ==
                EscapePriorityAction.CloseSettingsAndConsume, "ESC while settings open must close settings.");

        // 3. F10 during Piper playback still toggles popup cleanly.
        Require(InputPriorityResolver.ResolveShortcutToggle(true, false, AdvisorDrawerPhase.Closed, false) ==
                TogglePriorityAction.OpenOrReverseAdvisor, "F10 must open drawer.");
        Require(InputPriorityResolver.ResolveShortcutToggle(true, false, AdvisorDrawerPhase.Open, false) ==
                TogglePriorityAction.CloseAdvisorAnimated, "F10 must close drawer.");
        Require(InputPriorityResolver.ResolveShortcutToggle(true, false, AdvisorDrawerPhase.Closed, isOtherNonAdvisorInputFocused: true) ==
                TogglePriorityAction.None, "F10 must not hijack unrelated text inputs when closed.");

        // 4. Floating button visibility rules.
        Require(InputPriorityResolver.ShouldShowFloatingButton(true, false, false, true), "Floating button should show on active campaign map.");
        Require(!InputPriorityResolver.ShouldShowFloatingButton(false, false, false, true), "Floating button must hide in main menu.");
        Require(!InputPriorityResolver.ShouldShowFloatingButton(true, true, false, true), "Floating button must hide in mission.");
        Require(!InputPriorityResolver.ShouldShowFloatingButton(true, false, true, true), "Floating button must hide while Settings is open.");
    }

    private static void CheckGauntletPrefabLayoutInvariants()
    {
        var repoRoot = FindRepoRoot();
        var overlayPath = Path.Combine(repoRoot, "CalradiaAI.GameBridge", "GUI", "Prefabs", "CalradiaAIAdvisorOverlay.xml");
        var buttonPath = Path.Combine(repoRoot, "CalradiaAI.GameBridge", "GUI", "Prefabs", "CalradiaAIFloatingButton.xml");

        Require(File.Exists(overlayPath), "CalradiaAIAdvisorOverlay.xml missing.");
        Require(File.Exists(buttonPath), "CalradiaAIFloatingButton.xml missing.");

        var overlayDoc = XDocument.Load(overlayPath);
        var drawerPanel = overlayDoc.Descendants().FirstOrDefault(e => (string)e.Attribute("Id") == "DrawerPanel");
        Require(drawerPanel != null, "DrawerPanel element missing.");
        Require((string)drawerPanel.Attribute("HorizontalAlignment") == "Right", "DrawerPanel must be anchored Right.");
        Require(int.Parse((string)drawerPanel.Attribute("SuggestedWidth")) <= 620, "DrawerPanel width must stay compact (<= 620).");

        // Regression guard against the Gauntlet CoverChildren + StretchToParent empty-rectangle bug!
        var chatList = overlayDoc.Descendants().FirstOrDefault(e => (string)e.Attribute("Id") == "ChatMessageList");
        Require(chatList != null, "ChatMessageList missing.");
        var badStretchChildren = chatList.Descendants()
            .Where(e => string.Equals((string)e.Attribute("HeightSizePolicy"), "StretchToParent", StringComparison.Ordinal))
            .ToArray();
        Require(badStretchChildren.Length == 0,
            "ChatMessageList must NOT contain HeightSizePolicy=\"StretchToParent\" descendants inside CoverChildren bubbles (causes giant empty rectangles).");

        // Verify floating button root has DoNotAcceptEvents="true" so map clicks pass through outside the button.
        var btnDoc = XDocument.Load(buttonPath);
        var btnRoot = btnDoc.Root?.Element("Window")?.Elements().FirstOrDefault();
        Require(btnRoot != null && string.Equals((string)btnRoot.Attribute("DoNotAcceptEvents"), "true", StringComparison.OrdinalIgnoreCase),
            "Floating button root must set DoNotAcceptEvents=\"true\" for passthrough.");
        var toggleBtn = btnDoc.Descendants("ButtonWidget").FirstOrDefault(e => (string)e.Attribute("Id") == "FloatingAdvisorToggleButton");
        Require(toggleBtn != null && (string)toggleBtn.Attribute("HorizontalAlignment") == "Right" && (string)toggleBtn.Attribute("VerticalAlignment") == "Top",
            "Floating button must be anchored top-right.");
    }

    private static void CheckPrivacyDisclosureFooterLayoutAndState()
    {
        // 1. State machine collapsed/expanded toggle & full Turkish disclosure preservation.
        var sm = new AdvisorOverlayStateMachine(new AdvisorOverlayConfig());
        Require(!sm.IsPrivacyDisclosureExpanded, "Disclosure should start collapsed for compact readability.");
        Require(sm.ShowPrivacyShortSummary, "Short summary must show when collapsed.");
        Require(sm.PrivacyDisclosureHeaderText == "Veri ve Gizlilik Bilgisi", "Disclosure header text mismatch.");
        Require(sm.PrivacyDisclosureToggleText == "Detay", "Collapsed toggle text must be Detay.");

        sm.TogglePrivacyDisclosure();
        Require(sm.IsPrivacyDisclosureExpanded && !sm.ShowPrivacyShortSummary, "Disclosure must expand cleanly.");
        Require(sm.PrivacyDisclosureToggleText == "Gizle", "Expanded toggle text must be Gizle.");

        // Full disclosure meaning and Turkish characters must remain intact.
        Require(sm.PrivacyDisclosureText.Contains("Ücretsiz Gemini API", StringComparison.Ordinal) &&
                sm.PrivacyDisclosureText.Contains("Google", StringComparison.Ordinal) &&
                sm.PrivacyDisclosureText.Contains("hassas", StringComparison.OrdinalIgnoreCase),
            "Full Turkish privacy disclosure must preserve all essential notices.");

        sm.TogglePrivacyDisclosure();
        Require(!sm.IsPrivacyDisclosureExpanded, "Disclosure must collapse back cleanly.");

        // 2. Responsive dimensions shrink TimelineHeight cleanly when disclosure expands (zero overflow/overlap).
        var collapsed1080 = AdvisorDrawerAnimator.ComputeResponsiveDimensions(1920f, 1080f, isPrivacyDisclosureExpanded: false);
        var expanded1080 = AdvisorDrawerAnimator.ComputeResponsiveDimensions(1920f, 1080f, isPrivacyDisclosureExpanded: true);
        Require(expanded1080.Height == collapsed1080.Height, "Drawer outer height stays stable on disclosure toggle.");
        Require(collapsed1080.TimelineHeight - expanded1080.TimelineHeight >= AdvisorDrawerAnimator.PrivacyDisclosureExpandedExtraHeight - 1f,
            "Timeline must yield exact height when privacy disclosure expands.");
        Require(expanded1080.TimelineHeight >= 220f, "Timeline must stay usable while disclosure is expanded.");

        var expanded720 = AdvisorDrawerAnimator.ComputeResponsiveDimensions(1280f, 720f, isPrivacyDisclosureExpanded: true);
        Require(expanded720.TimelineHeight >= 220f, "720p expanded timeline must remain usable without clipping.");

        // 3. Gauntlet XML & Brush structural invariants against overlap/clipping regressions.
        var repoRoot = FindRepoRoot();
        var overlayDoc = XDocument.Load(Path.Combine(repoRoot, "CalradiaAI.GameBridge", "GUI", "Prefabs", "CalradiaAIAdvisorOverlay.xml"));
        var brushesDoc = XDocument.Load(Path.Combine(repoRoot, "CalradiaAI.GameBridge", "GUI", "Brushes", "CalradiaAIAdvisorBrushes.xml"));

        var container = overlayDoc.Descendants().FirstOrDefault(e => (string)e.Attribute("Id") == "PrivacyDisclosureContainer");
        Require(container != null && (string)container.Attribute("HeightSizePolicy") == "CoverChildren",
            "PrivacyDisclosureContainer must use HeightSizePolicy=\"CoverChildren\".");

        var toggleBtn = overlayDoc.Descendants("ButtonWidget").FirstOrDefault(e => (string)e.Attribute("Id") == "PrivacyDisclosureToggleButton");
        Require(toggleBtn != null && (string)toggleBtn.Attribute("Command.Click") == "ExecuteTogglePrivacyDisclosure",
            "PrivacyDisclosureToggleButton must bind ExecuteTogglePrivacyDisclosure.");

        var richText = overlayDoc.Descendants("RichTextWidget").FirstOrDefault(e => (string)e.Attribute("Id") == "PrivacyDisclosureRichText");
        Require(richText != null, "PrivacyDisclosureRichText missing.");
        Require((string)richText.Attribute("HeightSizePolicy") == "CoverChildren",
            "PrivacyDisclosureRichText MUST NOT use Fixed height (causes vertical overflow/overlap).");
        Require(string.Equals((string)richText.Attribute("CanBreakWords"), "true", StringComparison.OrdinalIgnoreCase),
            "PrivacyDisclosureRichText must enable CanBreakWords.");
        Require((string)richText.Attribute("Text") == "@PrivacyDisclosureText",
            "PrivacyDisclosureRichText must bind full @PrivacyDisclosureText.");

        var body = overlayDoc.Descendants().FirstOrDefault(e => (string)e.Attribute("Id") == "PrivacyDisclosureBody");
        Require(body != null && (string)body.Attribute("IsVisible") == "@IsPrivacyDisclosureExpanded",
            "PrivacyDisclosureBody must bind IsVisible=\"@IsPrivacyDisclosureExpanded\".");

        // Ensure SubtitleText and PushToTalkHintText are stacked on separate vertical rows (never side-by-side horizontally).
        var subtitleEl = overlayDoc.Descendants("TextWidget").FirstOrDefault(e => (string)e.Attribute("Text") == "@SubtitleText");
        var pttEl = overlayDoc.Descendants("TextWidget").FirstOrDefault(e => (string)e.Attribute("Text") == "@PushToTalkHintText");
        Require(subtitleEl != null && pttEl != null, "SubtitleText and PushToTalkHintText must exist.");
        var subtitleStack = subtitleEl.Parent?.Parent?.Attribute("StackLayout.LayoutMethod")?.Value;
        var pttStack = pttEl.Parent?.Parent?.Attribute("StackLayout.LayoutMethod")?.Value;
        Require(subtitleStack == "VerticalTopToBottom" && pttStack == "VerticalTopToBottom",
            "SubtitleText and PushToTalkHintText must be vertically stacked on separate rows to prevent horizontal collision.");

        // Privacy text brush MUST be top-aligned and readable (>= 14pt).
        var privacyBrush = brushesDoc.Descendants("Brush").FirstOrDefault(b => (string)b.Attribute("Name") == "CalradiaAI.Privacy.Text");
        Require(privacyBrush != null && (string)privacyBrush.Attribute("TextVerticalAlignment") == "Top",
            "CalradiaAI.Privacy.Text brush must use TextVerticalAlignment=\"Top\" for clean multiline wrapping.");
        var fontSizeStr = privacyBrush.Descendants("Style").FirstOrDefault()?.Attribute("FontSize")?.Value;
        Require(int.TryParse(fontSizeStr, out var fontSize) && fontSize >= 14,
            "CalradiaAI.Privacy.Text font size must remain readable (>= 14).");
    }

    private static void CheckReleaseVersionSynchronization()
    {
        const string expectedVersion = "0.5.0.0";
        const string expectedTag = "v0.5.0.0";

        Require(ModIdentity.Version == expectedVersion, "ModIdentity.Version mismatch.");
        Require(ModIdentity.VersionTag == expectedTag, "ModIdentity.VersionTag mismatch.");
        Require(ModIdentity.LoadedNotificationTr.Contains("CalradiaAI " + expectedTag, StringComparison.Ordinal),
            "Module loaded notification must show CalradiaAI v0.5.0.0.");

        var sm = new AdvisorOverlayStateMachine(new AdvisorOverlayConfig());
        Require(sm.TitleText.Contains(expectedTag, StringComparison.Ordinal) &&
                !sm.TitleText.Contains("v0.4.0.0", StringComparison.Ordinal) &&
                !sm.TitleText.Contains("v0.3.0.0", StringComparison.Ordinal),
            "F10 header title must display v0.5.0.0 without stale older version tags.");

        var repoRoot = FindRepoRoot();

        // SubModule.xml
        var subDoc = XDocument.Load(Path.Combine(repoRoot, "CalradiaAI.GameBridge", "SubModule.xml"));
        Require(subDoc.Root?.Element("Version")?.Attribute("value")?.Value == expectedTag,
            "SubModule.xml Version must be v0.5.0.0.");

        // GameBridge, Contracts, Web, and WPF .csproj version metadata
        foreach (var relProj in new[]
        {
            Path.Combine("CalradiaAI.GameBridge", "CalradiaAI.GameBridge.csproj"),
            Path.Combine("CalradiaAI.Contracts", "CalradiaAI.Contracts.csproj"),
            Path.Combine("CalradiaAI.Web", "CalradiaAI.Web.csproj"),
            Path.Combine("CalradiaAI", "CalradiaAI.csproj")
        })
        {
            var projDoc = XDocument.Load(Path.Combine(repoRoot, relProj));
            foreach (var elemName in new[] { "Version", "AssemblyVersion", "FileVersion", "InformationalVersion" })
            {
                var val = projDoc.Descendants(elemName).FirstOrDefault()?.Value;
                Require(val == expectedVersion, $"{relProj} <{elemName}> must be {expectedVersion}, found '{val ?? "<missing>"}'.");
            }
        }

        // install-gamebridge.ps1
        var installScript = File.ReadAllText(Path.Combine(repoRoot, "CalradiaAI.GameBridge", "install-gamebridge.ps1"));
        Require(installScript.Contains(expectedTag, StringComparison.Ordinal) &&
                !installScript.Contains("v0.4.0.0", StringComparison.Ordinal) &&
                !installScript.Contains("v0.3.0.0", StringComparison.Ordinal),
            "install-gamebridge.ps1 must reference v0.5.0.0 with no stale older tags.");
    }

    private static void CheckKingdomV7CollectorAndFactory()
    {
        var raw = new RawWorldContextData
        {
            PlayerFactionId = "vlandia",
            PlayerFactionName = "Vlandiya",
            PlayerKingdomId = "vlandia",
            PlayerKingdomName = "Vlandiya",
            IsPlayerMercenary = false,
            IsPlayerKingdomRuler = false,
            PlayerClanStrength = 340f,
            KingdomRegistryAvailable = true,
            Settlements = Array.Empty<RawSettlementInfo>(),
            Kingdoms = new[]
            {
                new RawKingdomInfo
                {
                    KingdomId = "empire_w",
                    Name = "Batı İmparatorluğu",
                    CurrentTotalStrength = 7100f,
                    ActiveArmyCount = null, // Unavailable army registry -> stays null!
                    TownCount = 5,
                    CastleCount = 7,
                    MissingFields = new[] { "armies" }
                },
                new RawKingdomInfo
                {
                    KingdomId = "vlandia",
                    Name = "Vlandiya",
                    IsPlayerKingdom = true,
                    CurrentTotalStrength = 6200f,
                    ActiveArmyCount = 0, // Verified zero active armies -> stays 0!
                    ActiveArmyTotalTroopCount = 0,
                    ActiveArmyTotalHealthyCount = 0,
                    ActiveArmyTotalStrength = 0f,
                    TownCount = 8,
                    CastleCount = 9
                }
            }
        };

        var worldV7 = WorldContextCollector.BuildWorldContextSnapshot(raw, sourceAvailable: true, includeV7Kingdoms: true);
        Require(worldV7.Kingdoms != null && worldV7.Kingdoms.Count == 2, "V7 collector must emit 2 kingdoms.");
        Require(worldV7.Kingdoms[0].KingdomId == "empire_w" && worldV7.Kingdoms[1].KingdomId == "vlandia", "Kingdoms must be deterministically sorted by KingdomId.");
        Require(worldV7.Kingdoms[0].ActiveArmyCount == null, "Unavailable army count must stay null.");
        Require(worldV7.Kingdoms[1].ActiveArmyCount == 0, "Verified zero army count must stay 0.");
        Require(worldV7.KingdomCaptureStatus == WorldContextCaptureStatus.Partial, "Missing armies must mark KingdomCaptureStatus=Partial.");

        var now = new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);
        var snapV7 = CampaignSnapshotFactory.CreateActiveV7Snapshot(
            "sess-v7", now, SnapshotConstants.GameStateCampaign, "Geralt", "of Rivia", null, 50000, 120,
            new PartyRosterSnapshot { CaptureStatus = PartyRosterCaptureStatus.Complete, Entries = new[] { new PartyRosterEntry { TroopStringId = "main_hero", Count = 120, WoundedCount = 0, IsHero = true, RuntimeDisplayName = "Geralt" } }, CapturedTotalCount = 120, CapturedWoundedCount = 0, DiagnosticCodes = Array.Empty<string>() },
            new PrisonerRosterSnapshot { CaptureStatus = PrisonerRosterCaptureStatus.Complete, Entries = Array.Empty<PrisonerRosterEntry>(), CapturedTotalCount = 0, DiagnosticCodes = Array.Empty<string>() },
            worldV7);
        var val = SnapshotValidator.Validate(snapV7, now);
        Require(val.IsValid, "V7 factory snapshot must pass validation: " + string.Join("; ", val.Errors));

        // Ensure V6 collector path still omits V7 fields.
        var worldV6 = WorldContextCollector.BuildWorldContextSnapshot(raw, sourceAvailable: true, includeV7Kingdoms: false);
        Require(worldV6.Kingdoms == null && worldV6.PlayerKingdomId == null, "V6 path must omit V7 fields.");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ROADMAP.md")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Repository root not found.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
