(() => {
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

  const ui = {
    modeBadge: document.getElementById("modeBadge"),
    statusPill: document.getElementById("statusPill"),
    statusText: document.getElementById("statusText"),
    statusBanner: document.getElementById("statusBanner"),
    bannerTitle: document.getElementById("bannerTitle"),
    bannerDetail: document.getElementById("bannerDetail"),
    transportIndicator: document.getElementById("transportIndicator"),
    playerName: document.getElementById("playerName"),
    clanName: document.getElementById("clanName"),
    cultureRow: document.getElementById("cultureRow"),
    cultureValue: document.getElementById("cultureValue"),
    goldValue: document.getElementById("goldValue"),
    goldHint: document.getElementById("goldHint"),
    troopValue: document.getElementById("troopValue"),
    troopHint: document.getElementById("troopHint"),
    lastUpdated: document.getElementById("lastUpdated"),
    dataAge: document.getElementById("dataAge"),
    dataSource: document.getElementById("dataSource"),
    sourceKind: document.getElementById("sourceKind"),
    gameStateValue: document.getElementById("gameStateValue"),
    sessionIdValue: document.getElementById("sessionIdValue"),
    schemaFooter: document.getElementById("schemaFooter")
  };

  let latestServerState = null;
  let transportOnline = false;
  let transportReconnecting = false;
  let reconnectTimer = null;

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

  function setStatusAppearance(statusKey, label, detail) {
    const allowed = ["waiting", "connected", "stale", "disconnected"];
    const key = allowed.includes(statusKey) ? statusKey : "disconnected";

    ui.statusPill.className = `status-pill status-pill--${key}`;
    ui.statusText.textContent = label;

    ui.statusBanner.className = `status-banner status-banner--${key}`;
    ui.bannerTitle.textContent = label;
    ui.bannerDetail.textContent = detail;
  }

  function setTransportAppearance(kind, text) {
    ui.transportIndicator.className = `transport-chip transport-chip--${kind}`;
    ui.transportIndicator.textContent = text;
  }

  function updateModeBadge(snapshot) {
    if (!snapshot) {
      ui.modeBadge.className = "badge badge--none";
      ui.modeBadge.textContent = "VERİ YOK";
      return;
    }

    if (snapshot.source === "demo") {
      ui.modeBadge.className = "badge badge--demo";
      ui.modeBadge.textContent = "DEMO VERİSİ";
    } else if (snapshot.source === "gameBridge") {
      ui.modeBadge.className = "badge badge--live";
      ui.modeBadge.textContent = "CANLI OYUN";
    } else {
      ui.modeBadge.className = "badge badge--none";
      ui.modeBadge.textContent = "VERİ YOK";
    }
  }

  function updateAgeDisplay() {
    if (!latestServerState || !latestServerState.hasSnapshot || !latestServerState.snapshot) {
      ui.dataAge.textContent = EMPTY_PLACEHOLDER;
      return;
    }

    const referenceIso = latestServerState.receivedAtUtc || latestServerState.snapshot.capturedAtUtc;
    const referenceMs = Date.parse(referenceIso);
    if (Number.isNaN(referenceMs)) {
      ui.dataAge.textContent = EMPTY_PLACEHOLDER;
      return;
    }

    const seconds = Math.max(0, Math.floor((Date.now() - referenceMs) / 1000));
    if (seconds < 60) {
      ui.dataAge.textContent = `${seconds} sn önce`;
    } else {
      const minutes = Math.floor(seconds / 60);
      const rem = seconds % 60;
      ui.dataAge.textContent = `${minutes} dk ${rem} sn önce`;
    }
  }

  function render() {
    const state = latestServerState;
    const snapshot = state && state.hasSnapshot ? state.snapshot : null;

    if (!transportOnline) {
      const detail = transportReconnecting
        ? "Yerel panel sunucusuyla SignalR bağlantısı koptu. Otomatik yeniden bağlanılıyor…"
        : "Yerel panel sunucusuna ulaşılamıyor. Sunucu tekrar açıldığında bağlantı otomatik kurulacaktır.";
      setStatusAppearance("disconnected", "Bağlantı kesildi.", detail);
    } else if (!state) {
      setStatusAppearance(
        "waiting",
        "Oyun bağlantısı bekleniyor.",
        "Yerel sunucu (127.0.0.1:5187) hazır. Geçerli bir kampanya verisi geldiğinde panel otomatik olarak güncellenecektir."
      );
    } else {
      let detail = "";
      switch (state.connectionStatus) {
        case "connected":
          detail = snapshot && snapshot.source === "demo"
            ? "Sentetik demo kaynağı aktif. Yeni veriler SignalR ile anlık yansıtılıyor."
            : "Bannerlord GameBridge verisi güncel ve SignalR üzerinden anlık izleniyor.";
          break;
        case "stale":
          detail = "Son 10 saniye içinde yeni geçerli veri gelmedi. Gösterilen değerler güncel olmayabilir.";
          break;
        case "disconnected":
          detail = "Oyun oturumu sonlandırıldı veya aktif bir kampanya oturumu yok.";
          break;
        default:
          detail = "Yerel sunucu (127.0.0.1:5187) hazır. Geçerli bir kampanya verisi geldiğinde panel otomatik olarak güncellenecektir.";
          break;
      }
      setStatusAppearance(state.connectionStatus, state.statusLabel, detail);
    }

    updateModeBadge(snapshot);

    if (!snapshot) {
      ui.playerName.textContent = EMPTY_PLACEHOLDER;
      ui.playerName.classList.add("is-muted");
      ui.clanName.textContent = EMPTY_PLACEHOLDER;
      ui.clanName.classList.add("is-muted");
      ui.cultureRow.hidden = true;
      ui.cultureValue.textContent = EMPTY_PLACEHOLDER;

      ui.goldValue.textContent = EMPTY_PLACEHOLDER;
      ui.goldValue.classList.add("is-muted");
      ui.goldHint.textContent = "Geçerli veri bekleniyor";

      ui.troopValue.textContent = EMPTY_PLACEHOLDER;
      ui.troopValue.classList.add("is-muted");
      ui.troopHint.textContent = "Geçerli veri bekleniyor";

      ui.lastUpdated.textContent = EMPTY_PLACEHOLDER;
      ui.dataAge.textContent = EMPTY_PLACEHOLDER;
      ui.dataSource.textContent = EMPTY_PLACEHOLDER;
      ui.sourceKind.textContent = EMPTY_PLACEHOLDER;
      ui.gameStateValue.textContent = EMPTY_PLACEHOLDER;
      ui.sessionIdValue.textContent = EMPTY_PLACEHOLDER;
      ui.schemaFooter.textContent = "Şema v1";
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
    ui.goldValue.textContent = goldText;
    ui.goldValue.classList.toggle("is-muted", goldText === EMPTY_PLACEHOLDER);
    ui.goldHint.textContent = goldText === EMPTY_PLACEHOLDER
      ? "Anlık görüntüde altın bilgisi yok"
      : (state.isStale ? "Son alınan değer (güncel değil)" : "Dinar (doğrulanmış)");

    const troopText = formatOptionalNumber(snapshot.troopCount);
    ui.troopValue.textContent = troopText;
    ui.troopValue.classList.toggle("is-muted", troopText === EMPTY_PLACEHOLDER);
    ui.troopHint.textContent = troopText === EMPTY_PLACEHOLDER
      ? "Anlık görüntüde birlik bilgisi yok"
      : (state.isStale ? "Son alınan değer (güncel değil)" : "Ana birlik toplamı");

    const timestampIso = snapshot.capturedAtUtc || state.receivedAtUtc;
    const timestampDate = timestampIso ? new Date(timestampIso) : null;
    ui.lastUpdated.textContent = timestampDate && !Number.isNaN(timestampDate.getTime())
      ? dateTimeFormatter.format(timestampDate)
      : EMPTY_PLACEHOLDER;

    ui.dataSource.textContent = formatSource(snapshot.source);
    ui.sourceKind.textContent = formatSourceKind(snapshot.source);
    ui.gameStateValue.textContent = formatGameState(snapshot.gameState);
    ui.sessionIdValue.textContent = formatOptionalText(snapshot.sessionId);
    ui.schemaFooter.textContent = `Şema v${snapshot.schemaVersion}`;

    updateAgeDisplay();
  }

  function applyState(nextState) {
    latestServerState = nextState;
    render();
  }

  async function fetchLatestState() {
    try {
      const response = await fetch("/api/snapshot/latest", { cache: "no-store" });
      if (!response.ok) {
        return;
      }
      const data = await response.json();
      applyState(data);
    } catch {
      // Transport status is handled by SignalR lifecycle callbacks.
    }
  }

  function createHubConnection() {
    if (!window.signalR) {
      setTransportAppearance("error", "SignalR istemcisi yüklenemedi");
      render();
      return null;
    }

    const connection = new window.signalR.HubConnectionBuilder()
      .withUrl("/hubs/game")
      .withAutomaticReconnect([0, 1000, 2000, 5000, 10000])
      .configureLogging(window.signalR.LogLevel.Warning)
      .build();

    connection.on("StateSynced", applyState);
    connection.on("SnapshotUpdated", applyState);
    connection.on("ConnectionStateChanged", applyState);
    connection.on("StaleStateChanged", applyState);

    connection.onreconnecting(() => {
      transportOnline = false;
      transportReconnecting = true;
      setTransportAppearance("warn", "SignalR yeniden bağlanıyor…");
      render();
    });

    connection.onreconnected(async () => {
      transportOnline = true;
      transportReconnecting = false;
      setTransportAppearance("ok", "SignalR canlı");
      await fetchLatestState();
    });

    connection.onclose(() => {
      transportOnline = false;
      transportReconnecting = false;
      setTransportAppearance("error", "SignalR bağlantısı kesildi");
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
      setTransportAppearance("warn", "SignalR bağlanıyor…");
      await connection.start();
      transportOnline = true;
      transportReconnecting = false;
      setTransportAppearance("ok", "SignalR canlı");
      await fetchLatestState();
    } catch {
      transportOnline = false;
      transportReconnecting = false;
      setTransportAppearance("error", "SignalR bağlantısı kesildi");
      render();
      scheduleRestart(connection);
    }
  }

  const hubConnection = createHubConnection();
  fetchLatestState();
  if (hubConnection) {
    startConnection(hubConnection);
  }

  window.setInterval(updateAgeDisplay, 1000);
})();
