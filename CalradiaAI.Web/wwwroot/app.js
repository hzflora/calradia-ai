((root) => {
  "use strict";

  const EMPTY_PLACEHOLDER = "—";
  const numberFormatter = new Intl.NumberFormat("tr-TR");
  const dateTimeFormatter = new Intl.DateTimeFormat("tr-TR", {
    year: "numeric",
    month: "2-digit",
    day: "2-digit",
    hour: "2-digit",
    minute: "2-digit",
    second: "2-digit"
  });

  function formatOptionalText(value) {
    return typeof value === "string" && value.trim().length > 0 ? value : EMPTY_PLACEHOLDER;
  }

  function formatOptionalNumber(value) {
    return typeof value === "number" && Number.isFinite(value)
      ? numberFormatter.format(value)
      : EMPTY_PLACEHOLDER;
  }

  function formatGameState(gameState) {
    switch (gameState) {
      case "campaign": return "Sefer (Campaign)";
      case "sandbox": return "Serbest Oyun (Sandbox)";
      case "loading": return "Yükleniyor";
      case "mainMenu": return "Ana Menü";
      case "disconnected": return "Bağlantı Kesildi";
      default: return EMPTY_PLACEHOLDER;
    }
  }

  function formatSource(source) {
    switch (source) {
      case "demo": return "Sentetik Demo (demo)";
      case "gameBridge": return "Bannerlord GameBridge (gameBridge)";
      default: return EMPTY_PLACEHOLDER;
    }
  }

  function formatSourceKind(source) {
    switch (source) {
      case "demo": return "Demo verisi";
      case "gameBridge": return "Canlı oyun verisi";
      default: return EMPTY_PLACEHOLDER;
    }
  }

  function formatAgeText(referenceIso, nowMs, isStaleOrUnverified) {
    if (!referenceIso) {
      return EMPTY_PLACEHOLDER;
    }
    const referenceMs = Date.parse(referenceIso);
    if (Number.isNaN(referenceMs)) {
      return EMPTY_PLACEHOLDER;
    }

    const seconds = Math.max(0, Math.floor((nowMs - referenceMs) / 1000));
    let baseText;
    if (seconds < 60) {
      baseText = `${seconds} sn önce`;
    } else if (seconds < 3600) {
      const minutes = Math.floor(seconds / 60);
      const rem = seconds % 60;
      baseText = `${minutes} dk ${rem} sn önce`;
    } else {
      const hours = Math.floor(seconds / 3600);
      const minutes = Math.floor((seconds % 3600) / 60);
      baseText = `${hours} sa ${minutes} dk önce`;
    }

    return isStaleOrUnverified ? `${baseText} · güncel değil` : baseText;
  }

  /**
   * Single source of truth for dashboard header badge, status pill, banner,
   * transport indicator, and metric freshness presentation.
   *
   * Strictly separates:
   * - SignalR transport (Browser <-> CalradiaAI.Web)
   * - GameBridge / Demo state (Bannerlord/Demo <-> CalradiaAI.Web)
   */
  function resolveDashboardPresentation(serverState, transportState) {
    const transport = transportState || { status: "connecting", awaitingStateSync: true };
    const hasSnapshot = Boolean(serverState && serverState.hasSnapshot && serverState.snapshot);
    const snapshot = hasSnapshot ? serverState.snapshot : null;
    const source = snapshot ? snapshot.source : null;
    const connectionStatus = serverState ? serverState.connectionStatus : null;
    const isStale = Boolean(serverState && (serverState.isStale === true || connectionStatus === "stale"));

    // F. SignalR / Local Web backend transport unavailable or disconnected
    if (transport.status === "disconnected" || transport.status === "reconnecting" || transport.status === "unavailable") {
      const isReconnecting = transport.status === "reconnecting";
      const isUnavailable = transport.status === "unavailable";
      return {
        modeBadgeText: "PANEL BAĞLANTISI KESİLDİ",
        modeBadgeVariant: "disconnected",
        statusPillText: "Yerel panel sunucusuyla bağlantı kesildi.",
        statusVariant: "disconnected",
        bannerTitle: isReconnecting
          ? "Yerel panel sunucusuna yeniden bağlanılıyor."
          : "Yerel panel sunucusuyla bağlantı kesildi.",
        bannerDetail: hasSnapshot
          ? "Tarayıcı ile CalradiaAI.Web arasındaki SignalR bağlantısı kesildi. Aşağıdaki son verilerin güncelliği şu an doğrulanamıyor; bağlantı kurulunca güncel durum yeniden yüklenecek."
          : "Tarayıcı ile CalradiaAI.Web arasındaki SignalR bağlantısı kurulamıyor. Yerel sunucu erişilebilir olduğunda bağlantı otomatik kurulacaktır.",
        transportChipText: isReconnecting
          ? "PANEL BAĞLANTISI KESİLDİ · Yeniden bağlanıyor…"
          : (isUnavailable ? "PANEL BAĞLANTISI KESİLDİ · İstemci yok" : "PANEL BAĞLANTISI KESİLDİ"),
        transportChipVariant: "error",
        telemetryTagText: "Panel Çevrimdışı",
        telemetryTagVariant: "disconnected",
        isStaleView: hasSnapshot,
        metricState: hasSnapshot ? "unverified" : "waiting"
      };
    }

    // Initial connection or right after SignalR reconnect before fresh state sync arrives
    if (transport.status === "connecting" || transport.awaitingStateSync || !serverState) {
      const isSyncing = transport.status === "connected";
      return {
        modeBadgeText: "BAĞLANTI KURULUYOR",
        modeBadgeVariant: "waiting",
        statusPillText: isSyncing ? "Güncel durum alınıyor…" : "Yerel panel sunucusuna bağlanılıyor…",
        statusVariant: "waiting",
        bannerTitle: isSyncing
          ? "Panel bağlantısı yenilendi, güncel durum alınıyor."
          : "Yerel panel sunucusuna bağlanılıyor.",
        bannerDetail: "Yerel sunucudan (127.0.0.1:5187) en güncel oyun durumu bekleniyor.",
        transportChipText: isSyncing ? "Panel bağlantısı aktif" : "Panel bağlanıyor…",
        transportChipVariant: isSyncing ? "ok" : "warn",
        telemetryTagText: "Eşitleniyor",
        telemetryTagVariant: "waiting",
        isStaleView: hasSnapshot,
        metricState: hasSnapshot ? "unverified" : "waiting"
      };
    }

    // D. Explicitly disconnected game session
    if (connectionStatus === "disconnected") {
      return {
        modeBadgeText: "BAĞLANTI KESİLDİ",
        modeBadgeVariant: "disconnected",
        statusPillText: "Oyun bağlantısı kesildi.",
        statusVariant: "disconnected",
        bannerTitle: "Oyun bağlantısı sonlandırıldı.",
        bannerDetail: "Aktif oyun oturumu bulunmuyor. Yeni kampanya verisi bekleniyor.",
        transportChipText: "Panel bağlantısı aktif",
        transportChipVariant: "ok",
        telemetryTagText: "Oturum Kapalı",
        telemetryTagVariant: "disconnected",
        isStaleView: false,
        metricState: "waiting"
      };
    }

    // B. Waiting for game connection (initial load or after mainMenu cleared snapshot)
    if (connectionStatus === "waiting" || !hasSnapshot) {
      return {
        modeBadgeText: "BAĞLANTI BEKLENİYOR",
        modeBadgeVariant: "waiting",
        statusPillText: "Oyun bağlantısı bekleniyor.",
        statusVariant: "waiting",
        bannerTitle: "Aktif kampanya bağlantısı bekleniyor.",
        bannerDetail: "Bannerlord'da bir kampanya yüklediğinde gerçek oyun verileri burada gösterilecek.",
        transportChipText: "Panel bağlantısı aktif",
        transportChipVariant: "ok",
        telemetryTagText: "Beklemede",
        telemetryTagVariant: "waiting",
        isStaleView: false,
        metricState: "waiting"
      };
    }

    // C. Stale data stream (last snapshot preserved, clearly marked not live)
    if (isStale) {
      if (source === "gameBridge") {
        return {
          modeBadgeText: "VERİ AKIŞI KESİLDİ",
          modeBadgeVariant: "stale",
          statusPillText: "Oyun bağlantısı kesildi. Son veriler gösteriliyor.",
          statusVariant: "stale",
          bannerTitle: "Bannerlord veri akışı kesildi.",
          bannerDetail: "Son 10 saniyede yeni oyun verisi alınmadı. Gösterilen değerler son bilinen değerlerdir.",
          transportChipText: "Panel bağlantısı aktif",
          transportChipVariant: "ok",
          telemetryTagText: "Veri Güncel Değil",
          telemetryTagVariant: "stale",
          isStaleView: true,
          metricState: "stale"
        };
      }

      return {
        modeBadgeText: "DEMO · GÜNCEL DEĞİL",
        modeBadgeVariant: "stale",
        statusPillText: "Veri güncel değil. Son demo verileri gösteriliyor.",
        statusVariant: "stale",
        bannerTitle: "Demo veri akışı güncel değil.",
        bannerDetail: "Son 10 saniyede yeni sentetik demo verisi alınmadı. Gösterilen değerler son bilinen değerlerdir.",
        transportChipText: "Panel bağlantısı aktif",
        transportChipVariant: "ok",
        telemetryTagText: "Demo · Güncel Değil",
        telemetryTagVariant: "stale",
        isStaleView: true,
        metricState: "stale"
      };
    }

    // A. Active live GameBridge connection
    if (connectionStatus === "connected" && source === "gameBridge") {
      return {
        modeBadgeText: "CANLI OYUN",
        modeBadgeVariant: "live",
        statusPillText: "Bağlı.",
        statusVariant: "connected",
        bannerTitle: "Bannerlord bağlantısı aktif.",
        bannerDetail: "GameBridge üzerinden güncel kampanya verisi alınıyor.",
        transportChipText: "Panel bağlantısı aktif",
        transportChipVariant: "ok",
        telemetryTagText: "Canlı Akış",
        telemetryTagVariant: "connected",
        isStaleView: false,
        metricState: "live"
      };
    }

    // E. Active synthetic Demo source
    if (connectionStatus === "connected" && source === "demo") {
      return {
        modeBadgeText: "DEMO VERİSİ",
        modeBadgeVariant: "demo",
        statusPillText: "Bağlı (Demo).",
        statusVariant: "connected",
        bannerTitle: "Sentetik demo veri akışı aktif.",
        bannerDetail: "Gösterilen değerler test amaçlı sentetik demo verileridir; gerçek Bannerlord bağlantısı değildir.",
        transportChipText: "Panel bağlantısı aktif",
        transportChipVariant: "ok",
        telemetryTagText: "Demo Akışı",
        telemetryTagVariant: "connected",
        isStaleView: false,
        metricState: "demo"
      };
    }

    // Fallback for any unexpected combination
    return {
      modeBadgeText: "BAĞLANTI BEKLENİYOR",
      modeBadgeVariant: "waiting",
      statusPillText: "Oyun bağlantısı bekleniyor.",
      statusVariant: "waiting",
      bannerTitle: "Aktif kampanya bağlantısı bekleniyor.",
      bannerDetail: "Bannerlord'da bir kampanya yüklediğinde gerçek oyun verileri burada gösterilecek.",
      transportChipText: "Panel bağlantısı aktif",
      transportChipVariant: "ok",
      telemetryTagText: "Beklemede",
      telemetryTagVariant: "waiting",
      isStaleView: false,
      metricState: "waiting"
    };
  }

  function resolveMetricHints(metricState, hasGold, hasTroops) {
    if (metricState === "waiting") {
      return {
        goldHint: "Geçerli oyun verisi bekleniyor.",
        troopHint: "Geçerli oyun verisi bekleniyor.",
        isWarning: false
      };
    }

    if (metricState === "stale") {
      return {
        goldHint: hasGold ? "Son bilinen değer · güncel değil" : "Anlık görüntüde altın bilgisi yok",
        troopHint: hasTroops ? "Son bilinen değer · güncel değil" : "Anlık görüntüde birlik bilgisi yok",
        isWarning: true
      };
    }

    if (metricState === "unverified") {
      return {
        goldHint: hasGold ? "Son bilinen değer · güncellik doğrulanamıyor" : "Anlık görüntüde altın bilgisi yok",
        troopHint: hasTroops ? "Son bilinen değer · güncellik doğrulanamıyor" : "Anlık görüntüde birlik bilgisi yok",
        isWarning: true
      };
    }

    if (metricState === "demo") {
      return {
        goldHint: hasGold ? "Dinar · sentetik demo verisi" : "Anlık görüntüde altın bilgisi yok",
        troopHint: hasTroops ? "Ana grup toplam üye sayısı (demo)" : "Anlık görüntüde birlik bilgisi yok",
        isWarning: false
      };
    }

    return {
      goldHint: hasGold ? "Dinar · doğrulanmış canlı veri" : "Anlık görüntüde altın bilgisi yok",
      troopHint: hasTroops ? "Ana grup toplam üye sayısı" : "Anlık görüntüde birlik bilgisi yok",
      isWarning: false
    };
  }

  const exportsApi = {
    EMPTY_PLACEHOLDER,
    formatOptionalText,
    formatOptionalNumber,
    formatGameState,
    formatSource,
    formatSourceKind,
    formatAgeText,
    resolveDashboardPresentation,
    resolveMetricHints
  };

  if (typeof module !== "undefined" && module.exports) {
    module.exports = exportsApi;
  }

  if (root && typeof root === "object") {
    root.CalradiaDashboard = exportsApi;
  }

  // Browser bootstrap (skipped when imported in Node for unit tests)
  if (typeof document === "undefined" || !document.getElementById("modeBadge")) {
    return;
  }

  const ui = {
    modeBadge: document.getElementById("modeBadge"),
    statusPill: document.getElementById("statusPill"),
    statusText: document.getElementById("statusText"),
    statusBanner: document.getElementById("statusBanner"),
    bannerTitle: document.getElementById("bannerTitle"),
    bannerDetail: document.getElementById("bannerDetail"),
    transportIndicator: document.getElementById("transportIndicator"),
    metricsSection: document.getElementById("metricsSection"),
    telemetryStateTag: document.getElementById("telemetryStateTag"),
    playerName: document.getElementById("playerName"),
    clanName: document.getElementById("clanName"),
    cultureRow: document.getElementById("cultureRow"),
    cultureValue: document.getElementById("cultureValue"),
    goldValue: document.getElementById("goldValue"),
    goldUnit: document.getElementById("goldUnit"),
    goldHint: document.getElementById("goldHint"),
    troopValue: document.getElementById("troopValue"),
    troopUnit: document.getElementById("troopUnit"),
    troopHint: document.getElementById("troopHint"),
    lastUpdated: document.getElementById("lastUpdated"),
    dataAge: document.getElementById("dataAge"),
    dataSource: document.getElementById("dataSource"),
    sourceKind: document.getElementById("sourceKind"),
    gameStateValue: document.getElementById("gameStateValue"),
    sessionIdValue: document.getElementById("sessionIdValue"),
    schemaValue: document.getElementById("schemaValue"),
    schemaFooter: document.getElementById("schemaFooter")
  };

  let latestServerState = null;
  let transportState = { status: "connecting", awaitingStateSync: true };
  let reconnectTimer = null;

  function renderPresentation(presentation) {
    ui.modeBadge.className = `badge badge--${presentation.modeBadgeVariant}`;
    ui.modeBadge.textContent = presentation.modeBadgeText;

    ui.statusPill.className = `status-pill status-pill--${presentation.statusVariant}`;
    ui.statusText.textContent = presentation.statusPillText;

    ui.statusBanner.className = `status-banner status-banner--${presentation.statusVariant}`;
    ui.bannerTitle.textContent = presentation.bannerTitle;
    ui.bannerDetail.textContent = presentation.bannerDetail;

    ui.transportIndicator.className = `transport-chip transport-chip--${presentation.transportChipVariant}`;
    ui.transportIndicator.textContent = presentation.transportChipText;

    if (ui.telemetryStateTag) {
      ui.telemetryStateTag.className = `telemetry-tag telemetry-tag--${presentation.telemetryTagVariant}`;
      ui.telemetryStateTag.textContent = presentation.telemetryTagText;
    }

    if (ui.metricsSection) {
      ui.metricsSection.classList.toggle("is-stale-view", presentation.isStaleView);
    }
  }

  function renderAge(presentation) {
    const hasSnapshot = Boolean(latestServerState && latestServerState.hasSnapshot && latestServerState.snapshot);
    if (!hasSnapshot) {
      ui.dataAge.textContent = EMPTY_PLACEHOLDER;
      ui.dataAge.classList.add("is-muted");
      ui.dataAge.classList.remove("age--stale");
      return;
    }

    const referenceIso = latestServerState.receivedAtUtc || latestServerState.snapshot.capturedAtUtc;
    const ageText = formatAgeText(referenceIso, Date.now(), presentation.isStaleView);
    ui.dataAge.textContent = ageText;
    ui.dataAge.classList.toggle("is-muted", ageText === EMPTY_PLACEHOLDER);
    ui.dataAge.classList.toggle("age--stale", presentation.isStaleView && ageText !== EMPTY_PLACEHOLDER);
  }

  function renderMetrics(presentation) {
    const state = latestServerState;
    const snapshot = state && state.hasSnapshot && state.snapshot ? state.snapshot : null;

    if (!snapshot) {
      const hints = resolveMetricHints("waiting", false, false);

      ui.playerName.textContent = EMPTY_PLACEHOLDER;
      ui.playerName.classList.add("is-muted");
      ui.clanName.textContent = EMPTY_PLACEHOLDER;
      ui.clanName.classList.add("is-muted");
      ui.cultureRow.hidden = true;
      ui.cultureValue.textContent = EMPTY_PLACEHOLDER;

      ui.goldValue.textContent = EMPTY_PLACEHOLDER;
      ui.goldValue.classList.add("is-muted");
      if (ui.goldUnit) ui.goldUnit.hidden = true;
      ui.goldHint.textContent = hints.goldHint;
      ui.goldHint.classList.remove("stat-sub--stale");

      ui.troopValue.textContent = EMPTY_PLACEHOLDER;
      ui.troopValue.classList.add("is-muted");
      if (ui.troopUnit) ui.troopUnit.hidden = true;
      ui.troopHint.textContent = hints.troopHint;
      ui.troopHint.classList.remove("stat-sub--stale");

      ui.lastUpdated.textContent = EMPTY_PLACEHOLDER;
      ui.lastUpdated.classList.add("is-muted");
      ui.dataSource.textContent = EMPTY_PLACEHOLDER;
      ui.dataSource.classList.add("is-muted");
      ui.sourceKind.textContent = EMPTY_PLACEHOLDER;
      ui.sourceKind.classList.add("is-muted");
      ui.gameStateValue.textContent = EMPTY_PLACEHOLDER;
      ui.gameStateValue.classList.add("is-muted");
      ui.sessionIdValue.textContent = EMPTY_PLACEHOLDER;
      ui.sessionIdValue.classList.add("is-muted");
      if (ui.schemaValue) {
        ui.schemaValue.textContent = EMPTY_PLACEHOLDER;
        ui.schemaValue.classList.add("is-muted");
      }
      ui.schemaFooter.textContent = "Contracts v1";
      renderAge(presentation);
      return;
    }

    const playerText = formatOptionalText(snapshot.playerName);
    ui.playerName.textContent = playerText;
    ui.playerName.classList.toggle("is-muted", playerText === EMPTY_PLACEHOLDER);

    const clanText = formatOptionalText(snapshot.clanName);
    ui.clanName.textContent = clanText;
    ui.clanName.classList.toggle("is-muted", clanText === EMPTY_PLACEHOLDER);

    if (typeof snapshot.culture === "string" && snapshot.culture.trim().length > 0) {
      ui.cultureRow.hidden = false;
      ui.cultureValue.textContent = snapshot.culture;
    } else {
      ui.cultureRow.hidden = true;
      ui.cultureValue.textContent = EMPTY_PLACEHOLDER;
    }

    const goldText = formatOptionalNumber(snapshot.gold);
    const hasGold = goldText !== EMPTY_PLACEHOLDER;
    const troopText = formatOptionalNumber(snapshot.troopCount);
    const hasTroops = troopText !== EMPTY_PLACEHOLDER;
    const hints = resolveMetricHints(presentation.metricState, hasGold, hasTroops);

    ui.goldValue.textContent = goldText;
    ui.goldValue.classList.toggle("is-muted", !hasGold);
    if (ui.goldUnit) ui.goldUnit.hidden = !hasGold;
    ui.goldHint.textContent = hints.goldHint;
    ui.goldHint.classList.toggle("stat-sub--stale", hints.isWarning && hasGold);

    ui.troopValue.textContent = troopText;
    ui.troopValue.classList.toggle("is-muted", !hasTroops);
    if (ui.troopUnit) ui.troopUnit.hidden = !hasTroops;
    ui.troopHint.textContent = hints.troopHint;
    ui.troopHint.classList.toggle("stat-sub--stale", hints.isWarning && hasTroops);

    const timestampIso = snapshot.capturedAtUtc || state.receivedAtUtc;
    const timestampDate = timestampIso ? new Date(timestampIso) : null;
    const updatedText = timestampDate && !Number.isNaN(timestampDate.getTime())
      ? dateTimeFormatter.format(timestampDate)
      : EMPTY_PLACEHOLDER;
    ui.lastUpdated.textContent = updatedText;
    ui.lastUpdated.classList.toggle("is-muted", updatedText === EMPTY_PLACEHOLDER);

    const sourceText = formatSource(snapshot.source);
    ui.dataSource.textContent = sourceText;
    ui.dataSource.classList.toggle("is-muted", sourceText === EMPTY_PLACEHOLDER);

    const kindText = formatSourceKind(snapshot.source);
    ui.sourceKind.textContent = kindText;
    ui.sourceKind.classList.toggle("is-muted", kindText === EMPTY_PLACEHOLDER);

    const gameStateText = formatGameState(snapshot.gameState);
    ui.gameStateValue.textContent = gameStateText;
    ui.gameStateValue.classList.toggle("is-muted", gameStateText === EMPTY_PLACEHOLDER);

    const sessionText = formatOptionalText(snapshot.sessionId);
    ui.sessionIdValue.textContent = sessionText;
    ui.sessionIdValue.classList.toggle("is-muted", sessionText === EMPTY_PLACEHOLDER);

    const schemaText = typeof snapshot.schemaVersion === "number"
      ? `v${snapshot.schemaVersion}`
      : EMPTY_PLACEHOLDER;
    if (ui.schemaValue) {
      ui.schemaValue.textContent = schemaText;
      ui.schemaValue.classList.toggle("is-muted", schemaText === EMPTY_PLACEHOLDER);
    }
    ui.schemaFooter.textContent = typeof snapshot.schemaVersion === "number"
      ? `Contracts v${snapshot.schemaVersion}`
      : "Contracts v1";

    renderAge(presentation);
  }

  function render() {
    const presentation = resolveDashboardPresentation(latestServerState, transportState);
    renderPresentation(presentation);
    renderMetrics(presentation);
  }

  function applyServerState(nextState) {
    latestServerState = nextState;
    if (transportState.status === "connected") {
      transportState = { status: "connected", awaitingStateSync: false };
    }
    render();
  }

  async function fetchLatestState() {
    try {
      const response = await fetch("/api/snapshot/latest", { cache: "no-store" });
      if (!response.ok) {
        return false;
      }
      const data = await response.json();
      applyServerState(data);
      return true;
    } catch {
      return false;
    }
  }

  function createHubConnection() {
    if (!window.signalR) {
      transportState = { status: "unavailable", awaitingStateSync: false };
      render();
      return null;
    }

    const connection = new window.signalR.HubConnectionBuilder()
      .withUrl("/hubs/game")
      .withAutomaticReconnect([0, 1000, 2000, 5000, 10000])
      .configureLogging(window.signalR.LogLevel.Warning)
      .build();

    connection.on("StateSynced", applyServerState);
    connection.on("SnapshotUpdated", applyServerState);
    connection.on("ConnectionStateChanged", applyServerState);
    connection.on("StaleStateChanged", applyServerState);

    connection.onreconnecting(() => {
      transportState = { status: "reconnecting", awaitingStateSync: true };
      render();
    });

    connection.onreconnected(async () => {
      // Keep awaitingStateSync=true until fresh /api/snapshot/latest arrives so old live badges never flash prematurely.
      transportState = { status: "connected", awaitingStateSync: true };
      render();
      await fetchLatestState();
    });

    connection.onclose(() => {
      transportState = { status: "disconnected", awaitingStateSync: true };
      render();
      scheduleRestart(connection);
    });

    return connection;
  }

  function scheduleRestart(connection) {
    if (reconnectTimer !== null) {
      return;
    }
    reconnectTimer = window.setTimeout(async () => {
      reconnectTimer = null;
      await startConnection(connection);
    }, 3000);
  }

  async function startConnection(connection) {
    try {
      transportState = { status: "connecting", awaitingStateSync: true };
      render();
      await connection.start();
      transportState = { status: "connected", awaitingStateSync: true };
      render();
      await fetchLatestState();
    } catch {
      transportState = { status: "disconnected", awaitingStateSync: true };
      render();
      scheduleRestart(connection);
    }
  }

  const hubConnection = createHubConnection();
  render();
  if (hubConnection) {
    startConnection(hubConnection);
  }

  window.setInterval(() => {
    const presentation = resolveDashboardPresentation(latestServerState, transportState);
    renderAge(presentation);
  }, 1000);
})(typeof window !== "undefined" ? window : globalThis);
