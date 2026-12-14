(() => {
  "use strict";

  // 1. Mobile navigation drawer
  const navToggle = document.getElementById("navToggle");
  const mobileNav = document.getElementById("mobileNav");

  function setMobileNavOpen(open) {
    if (!navToggle || !mobileNav) return;
    navToggle.setAttribute("aria-expanded", String(open));
    mobileNav.hidden = !open;
  }

  if (navToggle && mobileNav) {
    navToggle.addEventListener("click", () => {
      const isOpen = navToggle.getAttribute("aria-expanded") === "true";
      setMobileNavOpen(!isOpen);
    });

    mobileNav.querySelectorAll("a").forEach((link) => {
      link.addEventListener("click", () => setMobileNavOpen(false));
    });

    document.addEventListener("keydown", (event) => {
      if (event.key === "Escape" && navToggle.getAttribute("aria-expanded") === "true") {
        setMobileNavOpen(false);
        navToggle.focus();
      }
    });
  }

  // 2. Interactive static Dashboard Preview (Demo Preview only)
  const scenarios = {
    connected: {
      modeClass: "mock-mode--demo",
      modeText: "DEMO VERİSİ",
      statusKey: "connected",
      statusLabel: "Bağlı.",
      bannerDetail: "Sentetik demo kaynağı aktif. Yeni veriler SignalR ile anlık yansıtılıyor.",
      transport: "SignalR canlı",
      player: "Ayla",
      clan: "Bozkır",
      culture: "Khuzaits",
      gold: "12.400",
      goldHint: "Dinar (doğrulanmış)",
      troops: "76",
      troopsHint: "Ana birlik toplamı",
      updated: "14.12.2026 15:18:42",
      source: "Sentetik Demo (demo)",
      kind: "Demo verisi",
      gameState: "Sefer (Campaign)",
      session: "demo-20261214-1518"
    },
    zero: {
      modeClass: "mock-mode--demo",
      modeText: "DEMO VERİSİ",
      statusKey: "connected",
      statusLabel: "Bağlı.",
      bannerDetail: "Gerçek 0 değerleri sıfır olarak korunur; mevcut olmayan klan ve kültür alanları uydurulmaz.",
      transport: "SignalR canlı",
      player: "Ayla",
      clan: null,
      culture: null,
      gold: "0",
      goldHint: "Dinar (gerçek sıfır korundu)",
      troops: "0",
      troopsHint: "Ana birlik toplamı (gerçek sıfır)",
      updated: "14.12.2026 15:19:04",
      source: "Sentetik Demo (demo)",
      kind: "Demo verisi",
      gameState: "Sefer (Campaign)",
      session: "demo-zero-check"
    },
    stale: {
      modeClass: "mock-mode--demo",
      modeText: "DEMO VERİSİ",
      statusKey: "stale",
      statusLabel: "Veri güncel değil.",
      bannerDetail: "Son 10 saniye içinde yeni geçerli veri gelmedi. Gösterilen değerler güncel olmayabilir.",
      transport: "SignalR canlı",
      player: "Ayla",
      clan: "Bozkır",
      culture: "Khuzaits",
      gold: "3.100",
      goldHint: "Son alınan değer (güncel değil)",
      troops: "28",
      troopsHint: "Son alınan değer (güncel değil)",
      updated: "14.12.2026 15:17:10",
      source: "Sentetik Demo (demo)",
      kind: "Demo verisi",
      gameState: "Sefer (Campaign)",
      session: "demo-stale-test"
    },
    disconnected: {
      modeClass: "mock-mode--none",
      modeText: "VERİ YOK",
      statusKey: "disconnected",
      statusLabel: "Bağlantı kesildi.",
      bannerDetail: "Oyun oturumu sonlandırıldı veya aktif bir kampanya oturumu yok. Sahte değer gösterilmez.",
      transport: "SignalR canlı",
      player: null,
      clan: null,
      culture: null,
      gold: null,
      goldHint: "Geçerli veri bekleniyor",
      troops: null,
      troopsHint: "Geçerli veri bekleniyor",
      updated: "—",
      source: "—",
      kind: "—",
      gameState: "—",
      session: "—"
    }
  };

  const mock = {
    modeBadge: document.getElementById("mockModeBadge"),
    statusPill: document.getElementById("mockStatusPill"),
    statusText: document.getElementById("mockStatusText"),
    banner: document.getElementById("mockBanner"),
    bannerTitle: document.getElementById("mockBannerTitle"),
    bannerDetail: document.getElementById("mockBannerDetail"),
    transport: document.getElementById("mockTransport"),
    player: document.getElementById("mockPlayer"),
    clan: document.getElementById("mockClan"),
    cultureRow: document.getElementById("mockCultureRow"),
    culture: document.getElementById("mockCulture"),
    gold: document.getElementById("mockGold"),
    goldHint: document.getElementById("mockGoldHint"),
    troops: document.getElementById("mockTroops"),
    troopsHint: document.getElementById("mockTroopsHint"),
    updated: document.getElementById("mockUpdated"),
    source: document.getElementById("mockSource"),
    kind: document.getElementById("mockKind"),
    gameState: document.getElementById("mockGameState"),
    session: document.getElementById("mockSession")
  };

  function setNullableText(el, value, highlightClass) {
    if (!el) return;
    if (value === null || value === undefined || value === "") {
      el.textContent = "—";
      el.classList.add("is-muted");
      if (highlightClass) el.classList.remove(highlightClass);
    } else {
      el.textContent = value;
      el.classList.remove("is-muted");
      if (highlightClass) el.classList.add(highlightClass);
    }
  }

  function applyScenario(key) {
    const s = scenarios[key];
    if (!s || !mock.modeBadge) return;

    mock.modeBadge.className = `mock-mode ${s.modeClass}`;
    mock.modeBadge.textContent = s.modeText;

    mock.statusPill.className = `mock-pill mock-pill--${s.statusKey}`;
    mock.statusText.textContent = s.statusLabel;

    mock.banner.className = `mock-banner mock-banner--${s.statusKey}`;
    mock.bannerTitle.textContent = s.statusLabel;
    mock.bannerDetail.textContent = s.bannerDetail;
    mock.transport.textContent = s.transport;

    setNullableText(mock.player, s.player, "mock-gold");
    setNullableText(mock.clan, s.clan);

    if (s.culture) {
      mock.cultureRow.hidden = false;
      mock.culture.textContent = s.culture;
    } else {
      mock.cultureRow.hidden = true;
      mock.culture.textContent = "—";
    }

    setNullableText(mock.gold, s.gold, "mock-gold");
    mock.goldHint.textContent = s.goldHint;

    setNullableText(mock.troops, s.troops);
    mock.troopsHint.textContent = s.troopsHint;

    mock.updated.textContent = s.updated;
    mock.source.textContent = s.source;
    mock.kind.textContent = s.kind;
    mock.gameState.textContent = s.gameState;
    mock.session.textContent = s.session;
  }

  const tabs = Array.from(document.querySelectorAll(".preview-tab"));
  tabs.forEach((tab, index) => {
    tab.addEventListener("click", () => {
      tabs.forEach((item) => {
        const active = item === tab;
        item.classList.toggle("is-active", active);
        item.setAttribute("aria-selected", String(active));
      });
      applyScenario(tab.getAttribute("data-scenario"));
    });

    tab.addEventListener("keydown", (event) => {
      if (event.key !== "ArrowRight" && event.key !== "ArrowLeft") return;
      event.preventDefault();
      const delta = event.key === "ArrowRight" ? 1 : -1;
      const next = tabs[(index + delta + tabs.length) % tabs.length];
      next.focus();
      next.click();
    });
  });

  // 3. Copy command buttons
  document.querySelectorAll(".copy-btn").forEach((button) => {
    button.addEventListener("click", async () => {
      const text = button.getAttribute("data-copy") || "";
      if (!text) return;
      const original = button.textContent;
      try {
        if (navigator.clipboard && navigator.clipboard.writeText) {
          await navigator.clipboard.writeText(text);
        } else {
          const area = document.createElement("textarea");
          area.value = text;
          area.setAttribute("readonly", "");
          area.style.position = "fixed";
          area.style.opacity = "0";
          document.body.appendChild(area);
          area.select();
          document.execCommand("copy");
          document.body.removeChild(area);
        }
        button.textContent = "Kopyalandı";
      } catch {
        button.textContent = "Seçip kopyala";
      }
      window.setTimeout(() => {
        button.textContent = original;
      }, 1800);
    });
  });
})();
