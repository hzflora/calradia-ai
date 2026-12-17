((root) => {
  "use strict";

  const EMPTY_PLACEHOLDER = "—";
  const numberFormatter = new Intl.NumberFormat("tr-TR");
  const decimalFormatter = new Intl.NumberFormat("tr-TR", {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2
  });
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

  function formatOptionalDecimal(value) {
    return typeof value === "number" && Number.isFinite(value)
      ? decimalFormatter.format(value)
      : EMPTY_PLACEHOLDER;
  }

  function formatPercentage(value) {
    return typeof value === "number" && Number.isFinite(value)
      ? `%${decimalFormatter.format(value)}`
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

  const ROSTER_DIAGNOSTIC_LABELS = {
    RosterEntryStringIdMissing: "Bazı birlik kayıtlarının kimlik bilgisi eksik olduğu için atlandı.",
    RosterEntryCountInvalid: "Geçersiz sayı içeren bazı birlik kayıtları atlandı.",
    RosterEntryAggregationOverflow: "Birlik toplamı hesaplanırken sayısal taşma oluştu.",
    RosterEntrySkipped: "Bazı birlik kayıtları sözleşme sınırları nedeniyle listeye alınamadı.",
    RosterCaptureIncomplete: "Yakalanan birlik sayısı ana grubun toplam sayısından düşük; liste kısmi.",
    RosterCaptureUnavailable: "Ana birlik listesi oyun tarafından okunamadı.",
    RosterHeroIdentityConflict: "Aynı kimliğe sahip yinelenen kahraman kayıtlarında ad çakışması oluştu; sayısal toplamlar korundu.",
    PrisonerEntryStringIdMissing: "Bazı esir kayıtlarının kimlik bilgisi eksik olduğu için atlandı.",
    PrisonerEntryCountInvalid: "Geçersiz sayı içeren bazı esir kayıtları atlandı.",
    PrisonerEntryAggregationOverflow: "Esir toplamı hesaplanırken sayısal taşma oluştu.",
    PrisonerEntrySkipped: "Bazı esir kayıtları sözleşme sınırları nedeniyle listeye alınamadı.",
    PrisonerCaptureIncomplete: "Yakalanan esir sayısı oyundaki toplam esir sayısından düşük; liste kısmi.",
    PrisonerCaptureUnavailable: "Esir listesi oyun tarafından okunamadı.",
    PrisonerHeroIdentityConflict: "Aynı kimliğe sahip yinelenen esir kahraman kayıtlarında ad çakışması oluştu; sayısal toplamlar korundu."
  };

  const TAB_SORT_OPTIONS = {
    army: [
      { value: "count_desc", label: "Sayıya göre (azalan)" },
      { value: "wounded_desc", label: "Yaralı sayısına göre (azalan)" },
      { value: "name_asc", label: "Birlik adına göre (A–Z)" },
      { value: "tier_desc", label: "Seviyeye göre (azalan)" }
    ],
    wounded: [
      { value: "wounded_desc", label: "Yaralı sayısına göre (azalan)" },
      { value: "count_desc", label: "Toplam sayıya göre (azalan)" },
      { value: "name_asc", label: "Birlik adına göre (A–Z)" },
      { value: "tier_desc", label: "Seviyeye göre (azalan)" }
    ],
    prisoners: [
      { value: "count_desc", label: "Esir sayısına göre (azalan)" },
      { value: "name_asc", label: "Birlik adına göre (A–Z)" },
      { value: "tier_desc", label: "Seviyeye göre (azalan)" }
    ]
  };

  function formatTurkishRole(role) {
    switch (role) {
      case "Infantry": return "Piyade";
      case "Archer": return "Okçu";
      case "Crossbowman": return "Arbaletçi";
      case "Cavalry": return "Süvari";
      case "HorseArcher": return "Atlı Okçu";
      case "MountedCrossbowman": return "Atlı Arbaletçi";
      case "Special": return "Özel";
      case "Unknown": return "Bilinmiyor";
      default: return EMPTY_PLACEHOLDER;
    }
  }

  function formatTurkishKind(kind) {
    switch (kind) {
      case "CombatTroop": return "Savaşçı";
      case "Hero": return "Kahraman";
      case "Template": return "Şablon";
      case "NonCombat": return "Sivil / Destek";
      case "Obsolete": return "Eski Tanım";
      default: return EMPTY_PLACEHOLDER;
    }
  }

  function formatTurkishTier(tier) {
    return typeof tier === "number" && Number.isFinite(tier)
      ? numberFormatter.format(tier)
      : EMPTY_PLACEHOLDER;
  }

  function formatTurkishDiagnostic(code) {
    if (typeof code === "string" && Object.prototype.hasOwnProperty.call(ROSTER_DIAGNOSTIC_LABELS, code)) {
      return ROSTER_DIAGNOSTIC_LABELS[code];
    }
    return "Bazı kayıtlar doğrulama sırasında kısmen işlendi veya atlandı.";
  }

  function formatTimestamp(iso) {
    if (!iso) {
      return EMPTY_PLACEHOLDER;
    }
    const dt = new Date(iso);
    return Number.isNaN(dt.getTime()) ? EMPTY_PLACEHOLDER : dateTimeFormatter.format(dt);
  }

  function compareOrdinal(a, b) {
    const left = typeof a === "string" ? a : "";
    const right = typeof b === "string" ? b : "";
    if (left < right) return -1;
    if (left > right) return 1;
    return 0;
  }

  function compareEntryTieBreak(a, b) {
    const nameA = typeof a.displayName === "string" ? a.displayName : (a.troopStringId || "");
    const nameB = typeof b.displayName === "string" ? b.displayName : (b.troopStringId || "");
    const nameCmp = nameA.localeCompare(nameB, "tr", { sensitivity: "base" });
    if (nameCmp !== 0) {
      return nameCmp;
    }
    return compareOrdinal(a.troopStringId, b.troopStringId);
  }

  function compareNullableTierDesc(a, b) {
    const hasA = typeof a.tier === "number" && Number.isFinite(a.tier);
    const hasB = typeof b.tier === "number" && Number.isFinite(b.tier);
    if (hasA && hasB) {
      return b.tier - a.tier;
    }
    if (hasA) return -1;
    if (hasB) return 1;
    return 0;
  }

  function matchesRosterSearch(entry, normalizedQuery) {
    if (!normalizedQuery) {
      return true;
    }
    const fields = [entry.displayName, entry.troopStringId, entry.cultureDisplayName];
    for (let i = 0; i < fields.length; i += 1) {
      const value = fields[i];
      if (typeof value === "string" && value.toLocaleLowerCase("tr-TR").includes(normalizedQuery)) {
        return true;
      }
    }
    return false;
  }

  function filterAndSortRegularEntries(entries, options) {
    const list = Array.isArray(entries) ? entries : [];
    const opts = options || {};
    const query = typeof opts.search === "string" ? opts.search.trim().toLocaleLowerCase("tr-TR") : "";
    const roleFilter = typeof opts.role === "string" && opts.role.length > 0 ? opts.role : "all";
    const woundedOnly = Boolean(opts.woundedOnly);
    const sortBy = typeof opts.sortBy === "string" ? opts.sortBy : (woundedOnly ? "wounded_desc" : "count_desc");

    const filtered = [];
    for (let i = 0; i < list.length; i += 1) {
      const entry = list[i];
      if (!entry) continue;
      if (woundedOnly && !(typeof entry.woundedCount === "number" && entry.woundedCount > 0)) {
        continue;
      }
      if (roleFilter !== "all") {
        const effectiveRole = entry.troopRole || "Unknown";
        if (effectiveRole !== roleFilter) {
          continue;
        }
      }
      if (!matchesRosterSearch(entry, query)) {
        continue;
      }
      filtered.push(entry);
    }

    filtered.sort((a, b) => {
      let cmp = 0;
      if (sortBy === "wounded_desc") {
        cmp = (b.woundedCount || 0) - (a.woundedCount || 0);
      } else if (sortBy === "count_desc") {
        cmp = (b.count || 0) - (a.count || 0);
      } else if (sortBy === "tier_desc") {
        cmp = compareNullableTierDesc(a, b);
      } else if (sortBy === "name_asc") {
        cmp = 0;
      }
      return cmp !== 0 ? cmp : compareEntryTieBreak(a, b);
    });

    return filtered;
  }

  function filterAndSortPrisonerEntries(entries, options) {
    const list = Array.isArray(entries) ? entries : [];
    const opts = options || {};
    const query = typeof opts.search === "string" ? opts.search.trim().toLocaleLowerCase("tr-TR") : "";
    const sortBy = typeof opts.sortBy === "string" ? opts.sortBy : "count_desc";

    const filtered = [];
    for (let i = 0; i < list.length; i += 1) {
      const entry = list[i];
      if (!entry) continue;
      if (!matchesRosterSearch(entry, query)) {
        continue;
      }
      filtered.push(entry);
    }

    filtered.sort((a, b) => {
      let cmp = 0;
      if (sortBy === "count_desc") {
        cmp = (b.count || 0) - (a.count || 0);
      } else if (sortBy === "tier_desc") {
        cmp = compareNullableTierDesc(a, b);
      } else if (sortBy === "name_asc") {
        cmp = 0;
      }
      return cmp !== 0 ? cmp : compareEntryTieBreak(a, b);
    });

    return filtered;
  }

  function buildDiagnosticSummary(codes) {
    if (!Array.isArray(codes) || codes.length === 0) {
      return "";
    }
    const seen = new Set();
    const parts = [];
    for (let i = 0; i < codes.length; i += 1) {
      const text = formatTurkishDiagnostic(codes[i]);
      if (!seen.has(text)) {
        seen.add(text);
        parts.push(text);
      }
    }
    return parts.join(" ");
  }

  function resolveTabState(details, activeTab) {
    if (!details || !details.hasActiveCampaign) {
      return {
        canShowRows: false,
        emptyMessage: "Aktif kampanya bulunmuyor",
        captureTagText: "Aktif kampanya yok",
        captureTagVariant: "waiting",
        statusNotice: null,
        contextText: "Bannerlord'da aktif bir kampanya yüklendiğinde birlik detayları burada görünür."
      };
    }

    if (activeTab === "prisoners") {
      const pr = details.prisonerRoster;
      if (!pr || pr.dataAvailability === "notIncludedInSchema") {
        return {
          canShowRows: false,
          emptyMessage: "Bu veri mevcut snapshot sürümünde bulunmuyor.",
          captureTagText: `Şema v${details.schemaVersion || "?"} · Esir verisi yok`,
          captureTagVariant: "waiting",
          statusNotice: null,
          contextText: "Esir verileri yalnızca Contracts v3 ve üzeri anlık görüntülerde yer alır."
        };
      }

      if (pr.captureStatus === "Unavailable") {
        const diagText = buildDiagnosticSummary(pr.diagnosticCodes);
        return {
          canShowRows: false,
          emptyMessage: "Esir verileri şu anda alınamıyor",
          captureTagText: "Esir verisi alınamıyor",
          captureTagVariant: "disconnected",
          statusNotice: diagText ? { variant: "error", text: diagText } : null,
          contextText: "Ana gruptaki esir listesi bu anlık görüntüde okunamadı."
        };
      }

      if (pr.captureStatus === "Partial") {
        const diagText = buildDiagnosticSummary(pr.diagnosticCodes);
        const partialNote = diagText
          ? `Esir verileri kısmen yakalandı (${numberFormatter.format(pr.capturedTotalCount || 0)} esir). ${diagText}`
          : `Esir verileri kısmen yakalandı (${numberFormatter.format(pr.capturedTotalCount || 0)} esir).`;
        return {
          canShowRows: Array.isArray(pr.entries) && pr.entries.length > 0,
          emptyMessage: "Kısmi yakalamada geçerli esir kaydı bulunamadı.",
          captureTagText: "Kısmi esir verisi",
          captureTagVariant: "stale",
          statusNotice: { variant: "warn", text: partialNote },
          contextText: "Ana birlikte tutulan esirler (düzenli birlik toplamına dahil değildir)"
        };
      }

      // Complete prisoner roster
      const hasEntries = Array.isArray(pr.entries) && pr.entries.length > 0;
      return {
        canShowRows: hasEntries,
        emptyMessage: "Esir bulunmuyor",
        captureTagText: "Veriler eksiksiz alındı",
        captureTagVariant: "connected",
        statusNotice: null,
        contextText: "Ana birlikte tutulan esirler (düzenli birlik toplamına dahil değildir)"
      };
    }

    // Regular member tabs ("army" and "wounded")
    const rr = details.regularRoster;
    if (!rr || rr.dataAvailability === "notIncludedInSchema") {
      return {
        canShowRows: false,
        emptyMessage: "Detaylı birlik listesi mevcut snapshot sürümünde bulunmuyor.",
        captureTagText: `Şema v${details.schemaVersion || "?"} · Detaylı liste yok`,
        captureTagVariant: "waiting",
        statusNotice: null,
        contextText: "Detaylı birlik listesi Contracts v2 ve üzeri anlık görüntülerde yer alır."
      };
    }

    if (rr.captureStatus === "Unavailable") {
      const diagText = buildDiagnosticSummary(rr.diagnosticCodes);
      return {
        canShowRows: false,
        emptyMessage: activeTab === "wounded"
          ? "Birlik verileri şu anda alınamıyor; yaralı durumu doğrulanamıyor."
          : "Birlik verileri şu anda alınamıyor.",
        captureTagText: "Birlik verisi alınamıyor",
        captureTagVariant: "disconnected",
        statusNotice: diagText ? { variant: "error", text: diagText } : null,
        contextText: "Ana grup üye listesi bu anlık görüntüde okunamadı."
      };
    }

    const isPartial = rr.captureStatus === "Partial";
    let partialNotice = null;
    if (isPartial) {
      const diagText = buildDiagnosticSummary(rr.diagnosticCodes);
      const parentText = typeof details.parentTroopCount === "number"
        ? `Yakalanan ${numberFormatter.format(rr.capturedTotalCount || 0)} / Toplam ${numberFormatter.format(details.parentTroopCount)} üye.`
        : `Yakalanan ${numberFormatter.format(rr.capturedTotalCount || 0)} üye.`;
      partialNotice = {
        variant: "warn",
        text: diagText ? `Birlik verileri kısmen yakalandı. ${parentText} ${diagText}` : `Birlik verileri kısmen yakalandı. ${parentText}`
      };
    }

    if (activeTab === "wounded") {
      const woundedCount = typeof rr.capturedWoundedCount === "number" ? rr.capturedWoundedCount : 0;
      const woundedTypes = typeof rr.woundedTroopTypeCount === "number" ? rr.woundedTroopTypeCount : 0;
      const hasWoundedRows = Array.isArray(rr.entries) && rr.entries.some((e) => e && e.woundedCount > 0);
      return {
        canShowRows: hasWoundedRows,
        emptyMessage: isPartial
          ? "Yakalanan kayıtlarda yaralı birlik bulunmuyor; ancak liste kısmen alındığı için yaralı olmadığı kesinleştirilemez."
          : "Yaralı birlik üyesi kaydı bulunmuyor.",
        captureTagText: isPartial ? "Kısmi birlik verisi" : "Veriler eksiksiz alındı",
        captureTagVariant: isPartial ? "stale" : "connected",
        statusNotice: partialNotice,
        contextText: hasWoundedRows
          ? `${numberFormatter.format(woundedTypes)} türde toplam ${numberFormatter.format(woundedCount)} yaralı (toplam düzenli birlik: ${formatOptionalNumber(rr.capturedTotalCount)})`
          : `Yalnızca yaralı sayısı 0'dan büyük düzenli birlikler gösterilir (esirler hariç)`
      };
    }

    const hasArmyRows = Array.isArray(rr.entries) && rr.entries.length > 0;
    return {
      canShowRows: hasArmyRows,
      emptyMessage: "Ana birlikte kayıtlı üye bulunmuyor.",
      captureTagText: isPartial ? "Kısmi birlik verisi" : "Veriler eksiksiz alındı",
      captureTagVariant: isPartial ? "stale" : "connected",
      statusNotice: partialNotice,
      contextText: "Düzenli birlik üyeleri (yaralılar dahil, esirler hariç)"
    };
  }

  function resolveAnalysisTabState(analysis, analysisError) {
    if (analysisError) {
      return {
        canShowReport: false,
        emptyMessage: analysisError,
        captureTagText: "Analiz alınamadı",
        captureTagVariant: "disconnected",
        contextText: "Ordu kompozisyonu analizi yerel sunucudan okunamadı."
      };
    }

    if (!analysis) {
      return {
        canShowReport: false,
        emptyMessage: "Aktif kampanya yok.",
        captureTagText: "Durum bekleniyor",
        captureTagVariant: "waiting",
        contextText: "Canlı ordu kompozisyonu analizi (yalnızca düzenli birlikler; esirler hariç)."
      };
    }

    switch (analysis.availability) {
      case "noActiveCampaign":
        return {
          canShowReport: false,
          emptyMessage: "Aktif kampanya yok.",
          captureTagText: "Aktif kampanya yok",
          captureTagVariant: "waiting",
          contextText: "Bannerlord'da kampanya yüklendiğinde ordu analizi burada görünür."
        };
      case "notIncludedInSchema":
        return {
          canShowReport: false,
          emptyMessage: "Veri bu snapshot sürümünde bulunmuyor.",
          captureTagText: `Şema v${analysis.schemaVersion || "?"} · Analiz yok`,
          captureTagVariant: "waiting",
          contextText: "Ordu kompozisyonu analizi Contracts v2 ve üzeri birlik verisi gerektirir."
        };
      case "rosterUnavailable":
        return {
          canShowReport: false,
          emptyMessage: "Birlik verisi alınamıyor.",
          captureTagText: "Birlik verisi alınamıyor",
          captureTagVariant: "disconnected",
          contextText: "Düzenli birlik listesi bu anlık görüntüde okunamadığı için analiz üretilmedi."
        };
      case "gameDataUnavailable":
        return {
          canShowReport: false,
          emptyMessage: "GameData kullanılamıyor.",
          captureTagText: "GameData eksik",
          captureTagVariant: "stale",
          contextText: "Yerel GameData bilgi tabanı yüklenemediği için deterministik ordu analizi yapılamıyor."
        };
      case "invalidInput":
        return {
          canShowReport: false,
          emptyMessage: "Analiz hazırlanamadı.",
          captureTagText: "Analiz hatası",
          captureTagVariant: "disconnected",
          contextText: "Birlik giriş verisi doğrulamadan geçemediği için analiz üretilmedi."
        };
      case "available": {
        const isPartial = Boolean(analysis.isPartial);
        const isStale = Boolean(analysis.isStale);
        const isEmptyArmy = Boolean(
          analysis.report &&
          analysis.report.totals &&
          analysis.report.totals.totalReportedMembers === 0
        );

        let tagText = "Tam ve güncel veri";
        let tagVariant = "connected";
        if (isPartial && isStale) {
          tagText = "Kısmi · Güncel değil";
          tagVariant = "stale";
        } else if (isPartial) {
          tagText = "Kısmi birlik verisi";
          tagVariant = "stale";
        } else if (isStale) {
          tagText = "Veri güncel değil";
          tagVariant = "stale";
        } else if (isEmptyArmy) {
          tagText = "Gerçekten boş ordu";
          tagVariant = "connected";
        }

        return {
          canShowReport: Boolean(analysis.report),
          emptyMessage: "Analiz hazırlanamadı.",
          captureTagText: tagText,
          captureTagVariant: tagVariant,
          contextText: "CalradiaAI.Intelligence deterministik ordu kompozisyonu analizi (yaralılar dahil, esirler hariç)"
        };
      }
      default:
        return {
          canShowReport: false,
          emptyMessage: "Analiz hazırlanamadı.",
          captureTagText: "Durum belirsiz",
          captureTagVariant: "disconnected",
          contextText: "Ordu kompozisyonu analizi durumu doğrulanamadı."
        };
    }
  }

  function computeSnapshotFingerprint(serverState) {
    if (!serverState) {
      return "none";
    }
    const snap = serverState.hasSnapshot && serverState.snapshot ? serverState.snapshot : null;
    if (!snap) {
      return `empty|${serverState.connectionStatus || ""}|${Boolean(serverState.isStale)}`;
    }
    return [
      snap.sessionId || "",
      snap.schemaVersion || "",
      snap.capturedAtUtc || "",
      serverState.receivedAtUtc || "",
      serverState.connectionStatus || "",
      Boolean(serverState.isStale)
    ].join("|");
  }

  function createRosterViewer(deps) {
    const doc = deps.doc;
    const win = deps.win;
    const fetchFn = deps.fetchFn;
    const getTransportState = deps.getTransportState || (() => ({ status: "connected", awaitingStateSync: false }));

    const els = {
      trigger: doc.getElementById("armyCardButton"),
      backdrop: doc.getElementById("rosterModalBackdrop"),
      modal: doc.getElementById("rosterModal"),
      closeBtn: doc.getElementById("rosterModalClose"),
      subtitle: doc.getElementById("rosterModalSubtitle"),
      freshnessBadge: doc.getElementById("rosterFreshnessBadge"),
      summaryRegularTotal: doc.getElementById("summaryRegularTotal"),
      summaryRegularSub: doc.getElementById("summaryRegularSub"),
      summaryWoundedTotal: doc.getElementById("summaryWoundedTotal"),
      summaryWoundedSub: doc.getElementById("summaryWoundedSub"),
      summaryNonWoundedTotal: doc.getElementById("summaryNonWoundedTotal"),
      summaryNonWoundedSub: doc.getElementById("summaryNonWoundedSub"),
      summaryPrisonerTotal: doc.getElementById("summaryPrisonerTotal"),
      summaryPrisonerSub: doc.getElementById("summaryPrisonerSub"),
      notices: doc.getElementById("rosterNotices"),
      tabArmy: doc.getElementById("tabArmy"),
      tabWounded: doc.getElementById("tabWounded"),
      tabPrisoners: doc.getElementById("tabPrisoners"),
      tabAnalysis: doc.getElementById("tabAnalysis"),
      tabArmyCount: doc.getElementById("tabArmyCount"),
      tabWoundedCount: doc.getElementById("tabWoundedCount"),
      tabPrisonersCount: doc.getElementById("tabPrisonersCount"),
      capturePill: doc.getElementById("rosterCapturePill"),
      controlsBar: doc.getElementById("rosterControlsBar"),
      searchInput: doc.getElementById("rosterSearchInput"),
      roleFilterWrap: doc.getElementById("rosterRoleFilterWrap"),
      roleFilter: doc.getElementById("rosterRoleFilter"),
      sortSelect: doc.getElementById("rosterSortSelect"),
      tabContext: doc.getElementById("rosterTabContext"),
      resultMeta: doc.getElementById("rosterResultMeta"),
      tabPanel: doc.getElementById("rosterTabPanel"),
      loadingState: doc.getElementById("rosterLoadingState"),
      emptyState: doc.getElementById("rosterEmptyState"),
      tableWrap: doc.getElementById("rosterTableWrap"),
      tableHead: doc.getElementById("rosterTableHead"),
      tableBody: doc.getElementById("rosterTableBody"),
      analysisWrap: doc.getElementById("rosterAnalysisWrap")
    };

    if (!els.trigger || !els.backdrop || !els.modal) {
      return null;
    }

    const tabs = [els.tabArmy, els.tabWounded, els.tabPrisoners, els.tabAnalysis].filter(Boolean);

    let isOpen = false;
    let activeTab = "army";
    let searchQuery = "";
    let roleFilter = "all";
    const sortByTab = {
      army: "count_desc",
      wounded: "wounded_desc",
      prisoners: "count_desc"
    };

    let currentDetails = null;
    let loadError = null;
    let isLoading = false;
    let fetchInFlight = false;
    let fetchQueued = false;
    let lastFingerprint = null;

    // Independent state for the on-demand Analiz tab
    let analysisData = null;
    let analysisError = null;
    let analysisLoading = false;
    let analysisInFlight = false;
    let analysisQueued = false;
    let analysisRequestSeq = 0;
    let lastAnalysisFingerprint = null;

    function getFocusableElements() {
      if (!els.modal || typeof els.modal.querySelectorAll !== "function") {
        return [];
      }
      const candidates = els.modal.querySelectorAll(
        'button:not([disabled]), input:not([disabled]), select:not([disabled]), [tabindex]:not([tabindex="-1"])'
      );
      const visible = [];
      for (let i = 0; i < candidates.length; i += 1) {
        const el = candidates[i];
        if (!el.hidden && (!el.closest || !el.closest("[hidden]"))) {
          visible.push(el);
        }
      }
      return visible;
    }

    function syncSortOptions() {
      if (!els.sortSelect) return;
      const options = TAB_SORT_OPTIONS[activeTab] || TAB_SORT_OPTIONS.army;
      const selectedValue = sortByTab[activeTab] || options[0].value;
      els.sortSelect.replaceChildren();
      for (let i = 0; i < options.length; i += 1) {
        const opt = doc.createElement("option");
        opt.value = options[i].value;
        opt.textContent = options[i].label;
        if (options[i].value === selectedValue) {
          opt.selected = true;
        }
        els.sortSelect.appendChild(opt);
      }
      els.sortSelect.value = selectedValue;
    }

    function syncTabsUi() {
      const tabMap = {
        army: els.tabArmy,
        wounded: els.tabWounded,
        prisoners: els.tabPrisoners,
        analysis: els.tabAnalysis
      };
      for (let i = 0; i < tabs.length; i += 1) {
        const tabBtn = tabs[i];
        const isActive = tabBtn.getAttribute("data-tab") === activeTab;
        tabBtn.classList.toggle("is-active", isActive);
        tabBtn.setAttribute("aria-selected", isActive ? "true" : "false");
        tabBtn.setAttribute("tabindex", isActive ? "0" : "-1");
      }

      if (els.tabPanel && tabMap[activeTab]) {
        els.tabPanel.setAttribute("aria-labelledby", tabMap[activeTab].id);
      }

      const isAnalysis = activeTab === "analysis";
      if (els.controlsBar) {
        els.controlsBar.hidden = isAnalysis;
      }

      if (els.roleFilterWrap) {
        els.roleFilterWrap.hidden = isAnalysis || activeTab === "prisoners";
      }

      if (!isAnalysis) {
        syncSortOptions();
      }
    }

    function renderHeaderAndFreshness(details) {
      const transport = getTransportState();
      const transportDisconnected =
        transport &&
        (transport.status === "disconnected" ||
          transport.status === "reconnecting" ||
          transport.status === "unavailable");

      if (transportDisconnected) {
        els.freshnessBadge.className = "badge badge--disconnected";
        els.freshnessBadge.textContent = "PANEL BAĞLANTISI KESİLDİ";
        els.subtitle.textContent = details && details.capturedAtUtc
          ? `Yerel sunucu bağlantısı kesildi · Son alınan veri: ${formatTimestamp(details.capturedAtUtc)}`
          : "Yerel panel sunucusuyla bağlantı kesildi.";
        return;
      }

      if (!details || !details.hasActiveCampaign) {
        els.freshnessBadge.className = details && details.dataFreshness === "disconnected"
          ? "badge badge--disconnected"
          : "badge badge--waiting";
        els.freshnessBadge.textContent = details && details.dataFreshness === "disconnected"
          ? "BAĞLANTI KESİLDİ"
          : "BAĞLANTI BEKLENİYOR";
        els.subtitle.textContent = "Aktif kampanya bulunmuyor";
        return;
      }

      const capturedText = formatTimestamp(details.capturedAtUtc);
      if (details.isStale || details.dataFreshness === "stale") {
        els.freshnessBadge.className = "badge badge--stale";
        els.freshnessBadge.textContent = details.isDemo ? "DEMO · GÜNCEL DEĞİL" : "VERİ AKIŞI KESİLDİ";
        els.subtitle.textContent = `Son alınan veri — güncel değil · ${capturedText}`;
      } else if (details.isDemo || details.dataFreshness === "demo") {
        els.freshnessBadge.className = "badge badge--demo";
        els.freshnessBadge.textContent = "DEMO VERİSİ";
        els.subtitle.textContent = `Sentetik demo verisi · Şema v${details.schemaVersion} · ${capturedText}`;
      } else {
        els.freshnessBadge.className = "badge badge--live";
        els.freshnessBadge.textContent = "CANLI OYUN";
        els.subtitle.textContent = `GameBridge canlı kampanya · Şema v${details.schemaVersion} · ${capturedText}`;
      }
    }

    function renderSummaryMetrics(details) {
      if (!details || !details.hasActiveCampaign) {
        setSummary(els.summaryRegularTotal, els.summaryRegularSub, EMPTY_PLACEHOLDER, "Aktif kampanya yok", true);
        setSummary(els.summaryWoundedTotal, els.summaryWoundedSub, EMPTY_PLACEHOLDER, "Aktif kampanya yok", true);
        setSummary(els.summaryNonWoundedTotal, els.summaryNonWoundedSub, EMPTY_PLACEHOLDER, "Sayı − Yaralı", true);
        setSummary(els.summaryPrisonerTotal, els.summaryPrisonerSub, EMPTY_PLACEHOLDER, "Aktif kampanya yok", true);
        setTabCounts(EMPTY_PLACEHOLDER, EMPTY_PLACEHOLDER, EMPTY_PLACEHOLDER);
        return;
      }

      const rr = details.regularRoster;
      const pr = details.prisonerRoster;

      // Regular members (strictly independent of prisoners)
      if (!rr || rr.dataAvailability === "notIncludedInSchema") {
        const parentStr = formatOptionalNumber(details.parentTroopCount);
        setSummary(
          els.summaryRegularTotal,
          els.summaryRegularSub,
          parentStr,
          "Detaylı liste bu sürümde yok",
          parentStr === EMPTY_PLACEHOLDER
        );
        setSummary(els.summaryWoundedTotal, els.summaryWoundedSub, EMPTY_PLACEHOLDER, "Mevcut sürümde yok", true);
        setSummary(els.summaryNonWoundedTotal, els.summaryNonWoundedSub, EMPTY_PLACEHOLDER, "Mevcut sürümde yok", true);
      } else if (rr.captureStatus === "Unavailable") {
        const parentStr = formatOptionalNumber(details.parentTroopCount);
        setSummary(
          els.summaryRegularTotal,
          els.summaryRegularSub,
          EMPTY_PLACEHOLDER,
          parentStr !== EMPTY_PLACEHOLDER ? `Üst toplam: ${parentStr} · Liste alınamıyor` : "Birlik listesi alınamıyor",
          true
        );
        setSummary(els.summaryWoundedTotal, els.summaryWoundedSub, EMPTY_PLACEHOLDER, "Alınamıyor", true);
        setSummary(els.summaryNonWoundedTotal, els.summaryNonWoundedSub, EMPTY_PLACEHOLDER, "Alınamıyor", true);
      } else {
        const regTotalText = formatOptionalNumber(rr.capturedTotalCount);
        const regSub = rr.captureStatus === "Partial" && typeof details.parentTroopCount === "number"
          ? `Yakalanan / Toplam: ${numberFormatter.format(details.parentTroopCount)} · ${numberFormatter.format(rr.distinctTroopTypeCount)} tür`
          : `${numberFormatter.format(rr.distinctTroopTypeCount)} farklı birlik türü`;
        setSummary(els.summaryRegularTotal, els.summaryRegularSub, regTotalText, regSub, regTotalText === EMPTY_PLACEHOLDER);

        const woundedText = formatOptionalNumber(rr.capturedWoundedCount);
        const woundedSub = rr.woundedTroopTypeCount > 0
          ? `${numberFormatter.format(rr.woundedTroopTypeCount)} birlik türünde yaralı`
          : (rr.captureStatus === "Partial" ? "Kısmi yakalama" : "Yaralı kaydı yok");
        setSummary(els.summaryWoundedTotal, els.summaryWoundedSub, woundedText, woundedSub, woundedText === EMPTY_PLACEHOLDER);

        const nonWoundedText = formatOptionalNumber(rr.capturedNonWoundedCount);
        setSummary(els.summaryNonWoundedTotal, els.summaryNonWoundedSub, nonWoundedText, "Düzenli − Yaralı", nonWoundedText === EMPTY_PLACEHOLDER);
      }

      // Prisoners (strictly separate; never fabricate 0 for V1/V2 or Unavailable!)
      let prisonerTabCount = EMPTY_PLACEHOLDER;
      if (!pr || pr.dataAvailability === "notIncludedInSchema") {
        setSummary(els.summaryPrisonerTotal, els.summaryPrisonerSub, EMPTY_PLACEHOLDER, "Mevcut sürümde yok", true);
      } else if (pr.captureStatus === "Unavailable") {
        setSummary(els.summaryPrisonerTotal, els.summaryPrisonerSub, EMPTY_PLACEHOLDER, "Şu anda alınamıyor", true);
      } else {
        const prTotalText = formatOptionalNumber(pr.capturedTotalCount);
        prisonerTabCount = prTotalText;
        let prSub;
        if (pr.captureStatus === "Partial") {
          prSub = `Kısmi · ${numberFormatter.format(pr.distinctPrisonerTypeCount)} esir türü`;
        } else if (pr.capturedTotalCount === 0) {
          prSub = "Esir bulunmuyor";
        } else {
          prSub = `${numberFormatter.format(pr.distinctPrisonerTypeCount)} farklı esir türü`;
        }
        setSummary(els.summaryPrisonerTotal, els.summaryPrisonerSub, prTotalText, prSub, prTotalText === EMPTY_PLACEHOLDER);
      }

      const armyTabCount = rr && rr.dataAvailability === "included" && rr.captureStatus !== "Unavailable"
        ? formatOptionalNumber(rr.capturedTotalCount)
        : EMPTY_PLACEHOLDER;
      const woundedTabCount = rr && rr.dataAvailability === "included" && rr.captureStatus !== "Unavailable"
        ? formatOptionalNumber(rr.capturedWoundedCount)
        : EMPTY_PLACEHOLDER;

      setTabCounts(armyTabCount, woundedTabCount, prisonerTabCount);
    }

    function setSummary(valueEl, subEl, valueText, subText, muted) {
      if (valueEl) {
        valueEl.textContent = valueText;
        valueEl.classList.toggle("is-muted", Boolean(muted));
      }
      if (subEl) {
        subEl.textContent = subText;
      }
    }

    function setTabCounts(armyText, woundedText, prisonerText) {
      if (els.tabArmyCount) els.tabArmyCount.textContent = armyText;
      if (els.tabWoundedCount) els.tabWoundedCount.textContent = woundedText;
      if (els.tabPrisonersCount) els.tabPrisonersCount.textContent = prisonerText;
    }

    function renderNotices(details, tabState) {
      if (!els.notices) return;
      const notices = [];

      if (loadError) {
        notices.push({ variant: "error", text: loadError });
      }

      if (details && details.hasActiveCampaign) {
        if (details.isStale || details.dataFreshness === "stale") {
          notices.push({
            variant: "warn",
            text: `Son alınan veri — güncel değil. Yakalama zamanı: ${formatTimestamp(details.capturedAtUtc)}`
          });
        }

        if (details.isDemo || details.dataFreshness === "demo") {
          notices.push({
            variant: "info",
            text: "Sentetik demo verisi görüntüleniyor; gerçek Bannerlord bağlantısı değildir."
          });
        }

        if (details.metadataAvailable === false) {
          notices.push({
            variant: "info",
            text: "Yerel oyun veri tabanı (GameData) yüklenemedi; birlikler ham kimlikleriyle (StringId) gösteriliyor."
          });
        }
      }

      if (tabState && tabState.statusNotice) {
        notices.push(tabState.statusNotice);
      }

      els.notices.replaceChildren();
      if (notices.length === 0) {
        els.notices.hidden = true;
        return;
      }

      for (let i = 0; i < notices.length; i += 1) {
        const div = doc.createElement("div");
        div.className = `roster-notice roster-notice--${notices[i].variant}`;
        div.textContent = notices[i].text;
        els.notices.appendChild(div);
      }
      els.notices.hidden = false;
    }

    function createCell(text, label, extraClass) {
      const td = doc.createElement("td");
      td.setAttribute("data-label", label);
      if (extraClass) {
        td.className = extraClass;
      }
      td.textContent = text;
      return td;
    }

    function createTroopNameCell(entry, label) {
      const td = doc.createElement("td");
      td.setAttribute("data-label", label);
      td.className = "is-primary-cell";

      const wrap = doc.createElement("div");
      wrap.className = "roster-troop-cell";

      const nameSpan = doc.createElement("span");
      nameSpan.className = "roster-troop-name";
      nameSpan.textContent = entry.displayName || entry.troopStringId || EMPTY_PLACEHOLDER;
      wrap.appendChild(nameSpan);

      if (entry.isHero) {
        if (!entry.isRuntimeNameResolved && !entry.isMetadataResolved) {
          const badge = doc.createElement("span");
          badge.className = "roster-unresolved-pill";
          badge.textContent = "Kahraman adı alınamadı";
          wrap.appendChild(badge);
        }
      } else if (!entry.isMetadataResolved) {
        const badge = doc.createElement("span");
        badge.className = "roster-unresolved-pill";
        badge.textContent = "Tanımlanamadı";
        wrap.appendChild(badge);
      }

      td.appendChild(wrap);
      return td;
    }

    function renderTableHeaders(columns) {
      els.tableHead.replaceChildren();
      const tr = doc.createElement("tr");
      for (let i = 0; i < columns.length; i += 1) {
        const th = doc.createElement("th");
        th.setAttribute("scope", "col");
        if (columns[i].numeric) {
          th.className = "is-numeric";
        }
        th.textContent = columns[i].label;
        tr.appendChild(th);
      }
      els.tableHead.appendChild(tr);
    }

    function renderActiveTable(details, tabState) {
      if (els.capturePill) {
        els.capturePill.className = `telemetry-tag telemetry-tag--${tabState.captureTagVariant}`;
        els.capturePill.textContent = tabState.captureTagText;
      }
      if (els.tabContext) {
        els.tabContext.textContent = tabState.contextText;
      }

      if (els.analysisWrap) {
        els.analysisWrap.hidden = true;
      }

      if (isLoading && !details) {
        els.loadingState.textContent = "Birlik detayları yükleniyor…";
        els.loadingState.hidden = false;
        els.emptyState.hidden = true;
        els.tableWrap.hidden = true;
        if (els.resultMeta) els.resultMeta.textContent = "";
        return;
      }

      els.loadingState.hidden = true;

      if (!tabState.canShowRows) {
        els.tableWrap.hidden = true;
        els.emptyState.hidden = false;
        els.emptyState.textContent = tabState.emptyMessage;
        if (els.resultMeta) els.resultMeta.textContent = "";
        return;
      }

      const sortValue = sortByTab[activeTab];
      let sourceTotalTypes = 0;
      let rows = [];

      if (activeTab === "army") {
        const allRegular = details.regularRoster.entries || [];
        sourceTotalTypes = allRegular.length;
        rows = filterAndSortRegularEntries(allRegular, {
          search: searchQuery,
          role: roleFilter,
          sortBy: sortValue,
          woundedOnly: false
        });
      } else if (activeTab === "wounded") {
        const allWounded = (details.regularRoster.entries || []).filter((e) => e && e.woundedCount > 0);
        sourceTotalTypes = allWounded.length;
        rows = filterAndSortRegularEntries(details.regularRoster.entries || [], {
          search: searchQuery,
          role: roleFilter,
          sortBy: sortValue,
          woundedOnly: true
        });
      } else {
        const allPrisoners = details.prisonerRoster.entries || [];
        sourceTotalTypes = allPrisoners.length;
        rows = filterAndSortPrisonerEntries(allPrisoners, {
          search: searchQuery,
          sortBy: sortValue
        });
      }

      if (els.resultMeta) {
        els.resultMeta.textContent = rows.length === sourceTotalTypes
          ? `${numberFormatter.format(rows.length)} tür listeleniyor`
          : `${numberFormatter.format(sourceTotalTypes)} türden ${numberFormatter.format(rows.length)} sonuç`;
      }

      if (rows.length === 0) {
        els.tableWrap.hidden = true;
        els.emptyState.hidden = false;
        els.emptyState.textContent = "Arama veya filtre ölçütüne uyan birlik bulunamadı.";
        return;
      }

      els.emptyState.hidden = true;
      els.tableWrap.hidden = false;
      els.tableBody.replaceChildren();

      if (activeTab === "army") {
        renderTableHeaders([
          { label: "Birlik", numeric: false },
          { label: "Rol", numeric: false },
          { label: "Tür", numeric: false },
          { label: "Kültür", numeric: false },
          { label: "Seviye", numeric: true },
          { label: "Sayı", numeric: true },
          { label: "Yaralı", numeric: true },
          { label: "Yaralı olmayan", numeric: true }
        ]);

        for (let i = 0; i < rows.length; i += 1) {
          const entry = rows[i];
          const tr = doc.createElement("tr");
          tr.appendChild(createTroopNameCell(entry, "Birlik"));
          tr.appendChild(createCell(formatTurkishRole(entry.troopRole), "Rol"));
          tr.appendChild(createCell(formatTurkishKind(entry.troopKind), "Tür"));
          tr.appendChild(createCell(formatOptionalText(entry.cultureDisplayName), "Kültür"));
          tr.appendChild(createCell(formatTurkishTier(entry.tier), "Seviye", "is-numeric"));
          tr.appendChild(createCell(formatOptionalNumber(entry.count), "Sayı", "is-numeric roster-num--total"));
          tr.appendChild(
            createCell(
              formatOptionalNumber(entry.woundedCount),
              "Yaralı",
              entry.woundedCount > 0 ? "is-numeric roster-num--wounded" : "is-numeric is-muted"
            )
          );
          tr.appendChild(createCell(formatOptionalNumber(entry.nonWoundedCount), "Yaralı olmayan", "is-numeric"));
          els.tableBody.appendChild(tr);
        }
      } else if (activeTab === "wounded") {
        renderTableHeaders([
          { label: "Birlik", numeric: false },
          { label: "Rol", numeric: false },
          { label: "Kültür", numeric: false },
          { label: "Seviye", numeric: true },
          { label: "Toplam", numeric: true },
          { label: "Yaralı", numeric: true },
          { label: "Yaralı olmayan", numeric: true }
        ]);

        for (let i = 0; i < rows.length; i += 1) {
          const entry = rows[i];
          const tr = doc.createElement("tr");
          tr.appendChild(createTroopNameCell(entry, "Birlik"));
          tr.appendChild(createCell(formatTurkishRole(entry.troopRole), "Rol"));
          tr.appendChild(createCell(formatOptionalText(entry.cultureDisplayName), "Kültür"));
          tr.appendChild(createCell(formatTurkishTier(entry.tier), "Seviye", "is-numeric"));
          tr.appendChild(createCell(formatOptionalNumber(entry.count), "Toplam", "is-numeric roster-num--total"));
          tr.appendChild(createCell(formatOptionalNumber(entry.woundedCount), "Yaralı", "is-numeric roster-num--wounded"));
          tr.appendChild(createCell(formatOptionalNumber(entry.nonWoundedCount), "Yaralı olmayan", "is-numeric"));
          els.tableBody.appendChild(tr);
        }
      } else {
        renderTableHeaders([
          { label: "Esir", numeric: false },
          { label: "Tür", numeric: false },
          { label: "Rol", numeric: false },
          { label: "Kültür", numeric: false },
          { label: "Seviye", numeric: true },
          { label: "Esir sayısı", numeric: true }
        ]);

        for (let i = 0; i < rows.length; i += 1) {
          const entry = rows[i];
          const tr = doc.createElement("tr");
          tr.appendChild(createTroopNameCell(entry, "Esir"));
          tr.appendChild(createCell(formatTurkishKind(entry.troopKind), "Tür"));
          tr.appendChild(createCell(formatTurkishRole(entry.troopRole), "Rol"));
          tr.appendChild(createCell(formatOptionalText(entry.cultureDisplayName), "Kültür"));
          tr.appendChild(createCell(formatTurkishTier(entry.tier), "Seviye", "is-numeric"));
          tr.appendChild(createCell(formatOptionalNumber(entry.count), "Esir sayısı", "is-numeric roster-num--prisoner"));
          els.tableBody.appendChild(tr);
        }
      }
    }

    function createAnalysisBanner(variant, titleText, detailText) {
      const box = doc.createElement("div");
      box.className = `analysis-banner analysis-banner--${variant}`;
      const title = doc.createElement("strong");
      title.className = "analysis-banner__title";
      title.textContent = titleText;
      box.appendChild(title);
      if (detailText) {
        const detail = doc.createElement("span");
        detail.className = "analysis-banner__detail";
        detail.textContent = detailText;
        box.appendChild(detail);
      }
      return box;
    }

    function createAnalysisBarRow(labelText, valueText, percentage, fillModifier) {
      const row = doc.createElement("div");
      row.className = "analysis-bar-row";

      const meta = doc.createElement("div");
      meta.className = "analysis-bar-row__meta";

      const name = doc.createElement("span");
      name.className = "analysis-bar-row__name";
      name.textContent = labelText;
      meta.appendChild(name);

      const vals = doc.createElement("span");
      vals.className = "analysis-bar-row__vals";
      vals.textContent = valueText;
      meta.appendChild(vals);

      const track = doc.createElement("div");
      track.className = "analysis-bar-track";

      const fill = doc.createElement("div");
      fill.className = fillModifier ? `analysis-bar-fill analysis-bar-fill--${fillModifier}` : "analysis-bar-fill";
      const clamped = typeof percentage === "number" && Number.isFinite(percentage)
        ? Math.min(100, Math.max(0, percentage))
        : 0;
      if (fill.style) {
        fill.style.width = `${clamped}%`;
      }
      track.appendChild(fill);

      row.appendChild(meta);
      row.appendChild(track);
      return row;
    }

    function createAnalysisCard(titleText, denomText, fullWidth) {
      const card = doc.createElement("section");
      card.className = fullWidth ? "analysis-card analysis-card--full" : "analysis-card";

      const head = doc.createElement("div");
      head.className = "analysis-card__head";

      const h3 = doc.createElement("h3");
      h3.className = "analysis-card__title";
      h3.textContent = titleText;
      head.appendChild(h3);

      if (denomText) {
        const denom = doc.createElement("span");
        denom.className = "analysis-card__denom";
        denom.textContent = denomText;
        head.appendChild(denom);
      }

      card.appendChild(head);
      return card;
    }

    function renderAnalysisTab() {
      const tabState = resolveAnalysisTabState(analysisData, analysisError);

      if (els.capturePill) {
        els.capturePill.className = `telemetry-tag telemetry-tag--${tabState.captureTagVariant}`;
        els.capturePill.textContent = tabState.captureTagText;
      }
      if (els.tabContext) {
        els.tabContext.textContent = tabState.contextText;
      }
      if (els.resultMeta) {
        els.resultMeta.textContent = analysisData && analysisData.report && analysisData.report.profileState
          ? analysisData.report.profileState.descriptionTr
          : "";
      }

      els.tableWrap.hidden = true;

      if (analysisLoading && !analysisData) {
        els.loadingState.textContent = "Ordu analizi yükleniyor…";
        els.loadingState.hidden = false;
        els.emptyState.hidden = true;
        if (els.analysisWrap) els.analysisWrap.hidden = true;
        return;
      }

      els.loadingState.hidden = true;

      if (!tabState.canShowReport || !els.analysisWrap) {
        if (els.analysisWrap) els.analysisWrap.hidden = true;
        els.emptyState.hidden = false;
        els.emptyState.textContent = tabState.emptyMessage;
        return;
      }

      els.emptyState.hidden = true;
      els.analysisWrap.hidden = false;
      els.analysisWrap.replaceChildren();

      const report = analysisData.report;
      const totals = report.totals;
      const rc = analysisData.rosterContext || {};
      const gdc = analysisData.gameDataContext || {};

      // 1. Freshness, Partial, Demo, or Empty-Army status banners
      if (analysisData.isStale) {
        els.analysisWrap.appendChild(createAnalysisBanner(
          "warn",
          "Veri güncel değil",
          "Son bilinen kampanya verisi üzerinden hesaplandı; güncel Bannerlord durumu garanti edilemez."
        ));
      }

      if (analysisData.isPartial) {
        const capText = typeof rc.capturedTotalCount === "number" && typeof rc.parentTroopCount === "number"
          ? `Yakalanan ${numberFormatter.format(rc.capturedTotalCount)} / Toplam ${numberFormatter.format(rc.parentTroopCount)} üye analiz edildi.`
          : "Yalnızca yakalanabilen kayıtlar analiz edildi.";
        els.analysisWrap.appendChild(createAnalysisBanner(
          "warn",
          "Kısmi birlik verisi",
          `${capText} Tam ordu kompozisyonunu temsil etmeyebilir.`
        ));
      }

      if (totals.totalReportedMembers === 0 && !analysisData.isPartial) {
        els.analysisWrap.appendChild(createAnalysisBanner(
          "info",
          "Gerçekten boş ordu",
          "Ana birlikte 0 üye bildirildi; tüm dağılımlar gerçek sıfır olarak gösteriliyor."
        ));
      } else if (!analysisData.isPartial && !analysisData.isStale) {
        els.analysisWrap.appendChild(createAnalysisBanner(
          "ok",
          analysisData.isDemo ? "Tam demo verisi" : "Tam ve güncel veri",
          analysisData.isDemo
            ? "Sentetik demo anlık görüntüsü üzerinden deterministik analiz üretildi."
            : "Tüm düzenli birlik üyeleri eksiksiz yakalandı (yaralılar dahil, esirler hariç)."
        ));
      }

      // 2. Compact KPI Summary Grid
      const kpiGrid = doc.createElement("div");
      kpiGrid.className = "analysis-kpi-grid";

      const kpis = [
        {
          label: "Toplam Üye",
          value: formatOptionalNumber(totals.totalReportedMembers),
          sub: `Çözümlenen: ${formatOptionalNumber(totals.resolvedCount)} · Bilinmeyen: ${formatOptionalNumber(totals.unresolvedCount)}`,
          gold: false
        },
        {
          label: "Savaşçı Birlik",
          value: formatOptionalNumber(totals.combatTroopCount),
          sub: "Rol, seviye ve yetenek paydası",
          gold: false
        },
        {
          label: "Kahraman",
          value: formatOptionalNumber(totals.heroCount),
          sub: "Savaşçı paydası dışında · Kültürde dahil",
          gold: true
        },
        {
          label: "Ağırlıklı Ort. Seviye",
          value: formatOptionalDecimal(report.tierDistribution.weightedAverageCombatTier),
          sub: `Kapsam: ${formatPercentage(report.tierDistribution.tierCoveragePercentage)} (${formatOptionalNumber(report.tierDistribution.knownTierCombatTroopCount)}/${formatOptionalNumber(report.tierDistribution.combatTroopDenominator)})`,
          gold: true
        }
      ];

      for (let i = 0; i < kpis.length; i += 1) {
        const k = doc.createElement("div");
        k.className = "analysis-kpi";

        const lbl = doc.createElement("span");
        lbl.className = "analysis-kpi__label";
        lbl.textContent = kpis[i].label;
        k.appendChild(lbl);

        const val = doc.createElement("strong");
        val.className = kpis[i].gold ? "analysis-kpi__value analysis-kpi__value--gold" : "analysis-kpi__value";
        val.textContent = kpis[i].value;
        k.appendChild(val);

        const sub = doc.createElement("span");
        sub.className = "analysis-kpi__sub";
        sub.textContent = kpis[i].sub;
        k.appendChild(sub);

        kpiGrid.appendChild(k);
      }
      els.analysisWrap.appendChild(kpiGrid);

      // Secondary headcount strip if template/non-combat/obsolete exist
      if (totals.templateCount > 0 || totals.nonCombatCount > 0 || totals.obsoleteCount > 0) {
        const otherNote = doc.createElement("p");
        otherNote.className = "analysis-note";
        otherNote.textContent = `Diğer çözümlenen sınıflar — Savaş Dışı: ${formatOptionalNumber(totals.nonCombatCount)} · Şablon: ${formatOptionalNumber(totals.templateCount)} · Eski: ${formatOptionalNumber(totals.obsoleteCount)}`;
        els.analysisWrap.appendChild(otherNote);
      }

      // 3. Main 2-column analysis cards grid
      const grid = doc.createElement("div");
      grid.className = "analysis-grid";

      // 3a. Combat Role Distribution
      const roleCard = createAnalysisCard(
        "Savaşçı Rol Dağılımı",
        report.roleDistribution.denominatorLabelTr,
        false
      );
      const roleList = doc.createElement("div");
      roleList.className = "analysis-bar-list";
      const roleEntries = report.roleDistribution.entries || [];
      for (let i = 0; i < roleEntries.length; i += 1) {
        const item = roleEntries[i];
        const valueText = `${formatOptionalNumber(item.count)} · ${formatPercentage(item.percentage)}`;
        const mod = item.role === "Unknown" ? "muted" : (item.count > 0 ? "" : "muted");
        roleList.appendChild(createAnalysisBarRow(item.roleLabelTr || item.role, valueText, item.percentage, mod));
      }
      roleCard.appendChild(roleList);
      grid.appendChild(roleCard);

      // 3b. Culture Distribution
      const cultureCard = createAnalysisCard(
        "Kültür Dağılımı",
        report.cultureDistribution.primaryDenominatorLabelTr,
        false
      );
      const cultureList = doc.createElement("div");
      cultureList.className = "analysis-bar-list";
      const cultureEntries = report.cultureDistribution.entries || [];
      if (cultureEntries.length === 0) {
        const emptyCult = doc.createElement("span");
        emptyCult.className = "analysis-card__denom";
        emptyCult.textContent = "Çözümlenen kültür kaydı bulunmuyor.";
        cultureList.appendChild(emptyCult);
      } else {
        for (let i = 0; i < cultureEntries.length; i += 1) {
          const c = cultureEntries[i];
          const label = c.displayNameTr || c.cultureId || "Bilinmiyor / Eksik";
          const valueText = `${formatOptionalNumber(c.totalResolvedCount)} · ${formatPercentage(c.percentageOfResolvedMembers)}`;
          const mod = c.isUnknownOrMissing ? "muted" : "silver";
          cultureList.appendChild(createAnalysisBarRow(label, valueText, c.percentageOfResolvedMembers, mod));
        }
      }
      cultureCard.appendChild(cultureList);
      grid.appendChild(cultureCard);

      // 3c. Tier Distribution
      const tierCard = createAnalysisCard(
        "Seviye (Tier) Dağılımı",
        `Savaşçı paydası: ${formatOptionalNumber(report.tierDistribution.combatTroopDenominator)} (Kahramanlar hariç)`,
        false
      );
      const tierSummaryRow = doc.createElement("div");
      tierSummaryRow.className = "analysis-tier-summary";
      const tierStats = [
        { label: "Ağırlıklı Ortalama", value: formatOptionalDecimal(report.tierDistribution.weightedAverageCombatTier) },
        { label: "Seviye Kapsamı", value: formatPercentage(report.tierDistribution.tierCoveragePercentage) },
        { label: "Seviyesi Eksik", value: formatOptionalNumber(report.tierDistribution.missingTierCombatTroopCount) }
      ];
      for (let i = 0; i < tierStats.length; i += 1) {
        const st = doc.createElement("div");
        st.className = "analysis-mini-stat";
        const sl = doc.createElement("span");
        sl.className = "analysis-mini-stat__label";
        sl.textContent = tierStats[i].label;
        const sv = doc.createElement("strong");
        sv.className = "analysis-mini-stat__value";
        sv.textContent = tierStats[i].value;
        st.appendChild(sl);
        st.appendChild(sv);
        tierSummaryRow.appendChild(st);
      }
      tierCard.appendChild(tierSummaryRow);

      const tierList = doc.createElement("div");
      tierList.className = "analysis-bar-list";
      const tierBuckets = report.tierDistribution.countsByTier || [];
      if (tierBuckets.length === 0) {
        const noTier = doc.createElement("span");
        noTier.className = "analysis-card__denom";
        noTier.textContent = "Seviye bilgisi olan savaşçı birlik bulunmuyor.";
        tierList.appendChild(noTier);
      } else {
        for (let i = 0; i < tierBuckets.length; i += 1) {
          const b = tierBuckets[i];
          tierList.appendChild(createAnalysisBarRow(
            `Seviye ${b.tier}`,
            `${formatOptionalNumber(b.count)} · ${formatPercentage(b.percentageOfCombatTroops)}`,
            b.percentageOfCombatTroops,
            ""
          ));
        }
      }
      tierCard.appendChild(tierList);
      grid.appendChild(tierCard);

      // 3d. Equipment Capabilities (Overlapping)
      const capCard = createAnalysisCard(
        "Ekipman Yetenekleri",
        `Savaşçı paydası: ${formatOptionalNumber(report.equipmentCapabilities.combatTroopDenominator)}`,
        false
      );
      const overlapNote = doc.createElement("p");
      overlapNote.className = "analysis-note";
      overlapNote.textContent = report.equipmentCapabilities.overlapNoticeTr
        || "Bu kategoriler birbirini dışlamaz. Bir asker birden fazla ekipman yeteneğine dahil olabilir.";
      capCard.appendChild(overlapNote);

      const capGrid = doc.createElement("div");
      capGrid.className = "analysis-cap-grid";
      const capItems = report.equipmentCapabilities.items || [];
      for (let i = 0; i < capItems.length; i += 1) {
        const cap = capItems[i];
        capGrid.appendChild(createAnalysisBarRow(
          cap.labelTr || cap.key,
          `${formatOptionalNumber(cap.count)} · ${formatPercentage(cap.percentage)}`,
          cap.percentage,
          cap.count > 0 ? "silver" : "muted"
        ));
      }
      capCard.appendChild(capGrid);
      grid.appendChild(capCard);

      // 3e. Runtime Heroes & Breakdown Highlights (when Heroes present)
      const heroRows = (report.troopBreakdown || []).filter((b) => b && b.kind === "Hero");
      if (heroRows.length > 0) {
        const heroCard = createAnalysisCard(
          "Çalışma Zamanı Kahramanları",
          `${formatOptionalNumber(heroRows.length)} kahraman · Kültür dağılımına dahil, savaşçı paydası dışında`,
          true
        );
        const heroList = doc.createElement("ul");
        heroList.className = "analysis-diag-list";
        for (let i = 0; i < heroRows.length; i += 1) {
          const h = heroRows[i];
          const li = doc.createElement("li");
          li.className = "analysis-diag-item";
          const mainText = doc.createElement("span");
          const cult = h.cultureDisplayNameTr || "Bilinmiyor / Eksik";
          mainText.textContent = `${h.displayName || h.stringId} · ${h.kindLabelTr || "Kahraman"} · ${h.roleLabelTr || "Özel"} · Kültür: ${cult}`;
          const codeSpan = doc.createElement("span");
          codeSpan.className = "analysis-diag-code";
          codeSpan.textContent = h.stringId;
          li.appendChild(mainText);
          li.appendChild(codeSpan);
          heroList.appendChild(li);
        }
        heroCard.appendChild(heroList);
        grid.appendChild(heroCard);
      }

      // 3f. Data Quality & Diagnostics
      const allDiags = [];
      const capDiags = rc.captureDiagnostics || [];
      for (let i = 0; i < capDiags.length; i += 1) {
        allDiags.push({
          severity: "Warning",
          code: capDiags[i].code,
          descriptionTr: capDiags[i].descriptionTr
        });
      }
      const repDiags = report.diagnostics || [];
      for (let i = 0; i < repDiags.length; i += 1) {
        allDiags.push(repDiags[i]);
      }

      const diagCard = createAnalysisCard(
        "Veri Kalitesi ve Tanılar",
        allDiags.length === 0 ? "Sorun saptanmadı" : `${formatOptionalNumber(allDiags.length)} bildirim`,
        true
      );
      if (allDiags.length === 0) {
        const cleanMsg = doc.createElement("span");
        cleanMsg.className = "analysis-card__denom";
        cleanMsg.textContent = "Tüm yakalanan birlik kayıtları tutarlı biçimde çözümlendi.";
        diagCard.appendChild(cleanMsg);
      } else {
        const diagUl = doc.createElement("ul");
        diagUl.className = "analysis-diag-list";
        for (let i = 0; i < allDiags.length; i += 1) {
          const d = allDiags[i];
          const li = doc.createElement("li");
          const sevLower = (d.severity || "info").toLowerCase();
          li.className = sevLower === "warning"
            ? "analysis-diag-item analysis-diag-item--warning"
            : sevLower === "error"
              ? "analysis-diag-item analysis-diag-item--error"
              : "analysis-diag-item";

          const desc = doc.createElement("span");
          desc.textContent = d.descriptionTr || d.code || "";
          const codeEl = doc.createElement("span");
          codeEl.className = "analysis-diag-code";
          codeEl.textContent = d.code || "";

          li.appendChild(desc);
          li.appendChild(codeEl);
          diagUl.appendChild(li);
        }
        diagCard.appendChild(diagUl);
      }
      grid.appendChild(diagCard);

      els.analysisWrap.appendChild(grid);

      // 4. Snapshot freshness, capture completeness, and GameData provenance footer
      const footer = doc.createElement("div");
      footer.className = "analysis-meta-footer";

      const left = doc.createElement("span");
      const capturedText = analysisData.capturedAtUtc
        ? dateTimeFormatter.format(new Date(analysisData.capturedAtUtc))
        : EMPTY_PLACEHOLDER;
      left.textContent = `Şema v${analysisData.schemaVersion || "?"} · Yakalama: ${rc.captureStatus || EMPTY_PLACEHOLDER} · Analiz edilen: ${formatOptionalNumber(rc.analyzedMemberCount)} (Yaralı dahil: ${formatOptionalNumber(rc.capturedWoundedCount)}) · Zaman: ${capturedText}`;

      const right = doc.createElement("span");
      right.textContent = gdc.gameDataVersion
        ? `GameData ${gdc.gameDataVersion} · ${report.profileState.descriptionTr}`
        : report.profileState.descriptionTr;

      footer.appendChild(left);
      footer.appendChild(right);
      els.analysisWrap.appendChild(footer);
    }

    function renderViewer() {
      if (!isOpen) return;
      syncTabsUi();
      renderHeaderAndFreshness(currentDetails);
      renderSummaryMetrics(currentDetails);
      if (activeTab === "analysis") {
        renderNotices(currentDetails, null);
        renderAnalysisTab();
      } else {
        const tabState = resolveTabState(currentDetails, activeTab);
        renderNotices(currentDetails, tabState);
        renderActiveTable(currentDetails, tabState);
      }
    }

    async function refreshAnalysis() {
      if (!isOpen || activeTab !== "analysis") return;
      if (analysisInFlight) {
        analysisQueued = true;
        return;
      }

      const reqSeq = ++analysisRequestSeq;
      const requestedFingerprint = lastFingerprint;
      analysisInFlight = true;
      analysisLoading = true;
      analysisError = null;
      if (!analysisData) {
        renderViewer();
      }

      try {
        const response = await fetchFn("/api/snapshot/latest/army-analysis", { cache: "no-store" });
        if (reqSeq !== analysisRequestSeq || !isOpen) {
          return;
        }
        if (!response || !response.ok) {
          analysisError = "Analiz hazırlanamadı.";
        } else {
          const payload = await response.json();
          if (reqSeq !== analysisRequestSeq || !isOpen) {
            return;
          }
          analysisData = payload;
          analysisError = null;
          lastAnalysisFingerprint = requestedFingerprint;
        }
      } catch {
        if (reqSeq !== analysisRequestSeq || !isOpen) {
          return;
        }
        analysisError = "Analiz hazırlanamadı.";
      } finally {
        if (reqSeq === analysisRequestSeq) {
          analysisInFlight = false;
          analysisLoading = false;
          if (isOpen && activeTab === "analysis") {
            renderViewer();
          }
          if (analysisQueued && isOpen && activeTab === "analysis") {
            analysisQueued = false;
            await refreshAnalysis();
          } else {
            analysisQueued = false;
          }
        }
      }
    }

    async function refreshDetails() {
      if (!isOpen) return;
      if (fetchInFlight) {
        fetchQueued = true;
        return;
      }

      fetchInFlight = true;
      isLoading = true;
      loadError = null;
      if (!currentDetails) {
        renderViewer();
      }

      try {
        const response = await fetchFn("/api/snapshot/latest/roster-details", { cache: "no-store" });
        if (!response || !response.ok) {
          loadError = "Birlik detayları yerel sunucudan alınamadı.";
        } else {
          currentDetails = await response.json();
          loadError = null;
        }
      } catch {
        loadError = "Yerel sunucuya erişilemedi; son bilinen birlik görünümü korunuyor.";
      } finally {
        fetchInFlight = false;
        isLoading = false;
        if (isOpen) {
          renderViewer();
        }
        if (fetchQueued && isOpen) {
          fetchQueued = false;
          await refreshDetails();
        } else {
          fetchQueued = false;
        }
      }
    }

    function openModal() {
      if (isOpen) return;
      isOpen = true;
      els.backdrop.hidden = false;
      els.trigger.setAttribute("aria-expanded", "true");
      if (doc.body && doc.body.classList) {
        doc.body.classList.add("modal-open");
      }
      renderViewer();
      if (els.closeBtn && typeof els.closeBtn.focus === "function") {
        els.closeBtn.focus();
      } else if (typeof els.modal.focus === "function") {
        els.modal.focus();
      }
      void refreshDetails();
      if (activeTab === "analysis") {
        void refreshAnalysis();
      }
    }

    function closeModal() {
      if (!isOpen) return;
      isOpen = false;
      fetchQueued = false;
      analysisRequestSeq += 1;
      analysisInFlight = false;
      analysisQueued = false;
      analysisLoading = false;
      els.backdrop.hidden = true;
      els.trigger.setAttribute("aria-expanded", "false");
      if (doc.body && doc.body.classList) {
        doc.body.classList.remove("modal-open");
      }
      if (typeof els.trigger.focus === "function") {
        els.trigger.focus();
      }
    }

    function selectTab(nextTab, moveFocus) {
      if (nextTab !== "army" && nextTab !== "wounded" && nextTab !== "prisoners" && nextTab !== "analysis") {
        return;
      }
      const prevTab = activeTab;
      if (prevTab === "analysis" && nextTab !== "analysis" && analysisInFlight) {
        // Safely invalidate obsolete in-flight analysis request when leaving Analiz tab
        analysisRequestSeq += 1;
        analysisInFlight = false;
        analysisQueued = false;
        analysisLoading = false;
      }

      activeTab = nextTab;
      renderViewer();
      if (moveFocus) {
        const target = tabs.find((t) => t.getAttribute("data-tab") === nextTab);
        if (target && typeof target.focus === "function") {
          target.focus();
        }
      }

      if (isOpen && nextTab === "analysis") {
        if (!analysisData || analysisError || lastAnalysisFingerprint !== lastFingerprint) {
          void refreshAnalysis();
        }
      }
    }

    function handleKeydown(event) {
      if (!isOpen) return;
      if (event.key === "Escape") {
        event.preventDefault();
        closeModal();
        return;
      }

      if (event.key === "Tab") {
        const focusables = getFocusableElements();
        if (focusables.length === 0) return;
        const first = focusables[0];
        const last = focusables[focusables.length - 1];
        if (event.shiftKey) {
          if (doc.activeElement === first || doc.activeElement === els.modal) {
            event.preventDefault();
            last.focus();
          }
        } else if (doc.activeElement === last) {
          event.preventDefault();
          first.focus();
        }
      }
    }

    function handleTabKeydown(event) {
      const idx = tabs.indexOf(event.currentTarget);
      if (idx < 0) return;
      let nextIdx = -1;
      if (event.key === "ArrowRight") {
        nextIdx = (idx + 1) % tabs.length;
      } else if (event.key === "ArrowLeft") {
        nextIdx = (idx - 1 + tabs.length) % tabs.length;
      } else if (event.key === "Home") {
        nextIdx = 0;
      } else if (event.key === "End") {
        nextIdx = tabs.length - 1;
      }
      if (nextIdx >= 0) {
        event.preventDefault();
        selectTab(tabs[nextIdx].getAttribute("data-tab"), true);
      }
    }

    els.trigger.addEventListener("click", openModal);
    if (els.closeBtn) {
      els.closeBtn.addEventListener("click", closeModal);
    }
    els.backdrop.addEventListener("click", (event) => {
      if (event.target === els.backdrop) {
        closeModal();
      }
    });
    doc.addEventListener("keydown", handleKeydown);

    for (let i = 0; i < tabs.length; i += 1) {
      tabs[i].addEventListener("click", (event) => {
        selectTab(event.currentTarget.getAttribute("data-tab"), false);
      });
      tabs[i].addEventListener("keydown", handleTabKeydown);
    }

    if (els.searchInput) {
      els.searchInput.addEventListener("input", (event) => {
        searchQuery = event.target.value || "";
        renderViewer();
      });
    }

    if (els.roleFilter) {
      els.roleFilter.addEventListener("change", (event) => {
        roleFilter = event.target.value || "all";
        renderViewer();
      });
    }

    if (els.sortSelect) {
      els.sortSelect.addEventListener("change", (event) => {
        sortByTab[activeTab] = event.target.value;
        renderViewer();
      });
    }

    return {
      open: openModal,
      close: closeModal,
      isOpen: () => isOpen,
      getActiveTab: () => activeTab,
      selectTab: (tab) => selectTab(tab, false),
      setDetailsForRender: (details) => {
        currentDetails = details;
        loadError = null;
        isLoading = false;
        renderViewer();
      },
      notifyServerStateChanged: (serverState) => {
        const nextFingerprint = computeSnapshotFingerprint(serverState);
        const changed = nextFingerprint !== lastFingerprint;
        lastFingerprint = nextFingerprint;
        if (changed) {
          lastAnalysisFingerprint = null;
        }
        if (!isOpen) return;
        if (changed) {
          void refreshDetails();
          if (activeTab === "analysis") {
            void refreshAnalysis();
          }
        } else {
          renderHeaderAndFreshness(currentDetails);
        }
      },
      notifyTransportChanged: () => {
        if (isOpen) {
          renderHeaderAndFreshness(currentDetails);
        }
      }
    };
  }

  const exportsApi = {
    EMPTY_PLACEHOLDER,
    formatOptionalText,
    formatOptionalNumber,
    formatOptionalDecimal,
    formatPercentage,
    formatGameState,
    formatSource,
    formatSourceKind,
    formatAgeText,
    resolveDashboardPresentation,
    resolveMetricHints,
    formatTurkishRole,
    formatTurkishKind,
    formatTurkishTier,
    formatTurkishDiagnostic,
    filterAndSortRegularEntries,
    filterAndSortPrisonerEntries,
    resolveTabState,
    resolveAnalysisTabState,
    computeSnapshotFingerprint,
    createRosterViewer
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

  const rosterViewer = createRosterViewer({
    doc: document,
    win: window,
    fetchFn: window.fetch.bind(window),
    getTransportState: () => transportState
  });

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
    if (rosterViewer) {
      rosterViewer.notifyTransportChanged();
    }
  }

  function applyServerState(nextState) {
    latestServerState = nextState;
    if (transportState.status === "connected") {
      transportState = { status: "connected", awaitingStateSync: false };
    }
    render();
    if (rosterViewer) {
      rosterViewer.notifyServerStateChanged(nextState);
    }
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
