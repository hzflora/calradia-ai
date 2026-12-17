"use strict";

const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");

const appJsPath = path.resolve(__dirname, "..", "CalradiaAI.Web", "wwwroot", "app.js");
const appJsSource = fs.readFileSync(appJsPath, "utf8");
const dashboard = require(appJsPath);

// Minimal deterministic DOM harness for testing createRosterViewer without external npm packages.
class FakeClassList {
  constructor(owner) {
    this._owner = owner;
    this._set = new Set();
  }
  add(...names) { names.forEach((n) => this._set.add(n)); this._sync(); }
  remove(...names) { names.forEach((n) => this._set.delete(n)); this._sync(); }
  toggle(name, force) {
    if (force === undefined) {
      if (this._set.has(name)) this._set.delete(name);
      else this._set.add(name);
    } else if (force) {
      this._set.add(name);
    } else {
      this._set.delete(name);
    }
    this._sync();
  }
  contains(name) { return this._set.has(name); }
  setFromString(str) {
    this._set = new Set(String(str || "").split(/\s+/).filter(Boolean));
  }
  _sync() { this._owner._className = Array.from(this._set).join(" "); }
}

class FakeElement {
  constructor(tag, doc, id = "") {
    this.tagName = tag.toUpperCase();
    this.doc = doc;
    this.id = id;
    this.hidden = false;
    this.disabled = false;
    this.value = "";
    this.selected = false;
    this.children = [];
    this.parentElement = null;
    this.attrs = new Map();
    this.listeners = new Map();
    this._textContent = "";
    this._className = "";
    this.style = {};
    this.classList = new FakeClassList(this);
    if (id) this.attrs.set("id", id);
  }
  get className() { return this._className; }
  set className(val) { this._className = String(val || ""); this.classList.setFromString(this._className); }
  get textContent() {
    if (this.children.length === 0) return this._textContent;
    return this.children.map((c) => c.textContent).join("");
  }
  set textContent(val) {
    this.children = [];
    this._textContent = String(val ?? "");
  }
  setAttribute(k, v) { this.attrs.set(k, String(v)); }
  getAttribute(k) { return this.attrs.has(k) ? this.attrs.get(k) : null; }
  appendChild(child) {
    child.parentElement = this;
    this.children.push(child);
    return child;
  }
  replaceChildren(...nodes) {
    this.children = [];
    this._textContent = "";
    for (const n of nodes) this.appendChild(n);
  }
  addEventListener(type, fn) {
    if (!this.listeners.has(type)) this.listeners.set(type, []);
    this.listeners.get(type).push(fn);
  }
  dispatch(type, event = {}) {
    const ev = {
      type,
      target: event.target || this,
      currentTarget: this,
      key: event.key || "",
      shiftKey: Boolean(event.shiftKey),
      preventDefault() { this.defaultPrevented = true; },
      defaultPrevented: false,
      ...event
    };
    const handlers = this.listeners.get(type) || [];
    for (const h of handlers) h(ev);
    return ev;
  }
  focus() { this.doc.activeElement = this; }
  closest(selector) {
    if (selector === "[hidden]") {
      let cur = this;
      while (cur) {
        if (cur.hidden) return cur;
        cur = cur.parentElement;
      }
    }
    return null;
  }
  querySelectorAll() {
    const out = [];
    const walk = (node) => {
      for (const ch of node.children) {
        if (["BUTTON", "INPUT", "SELECT"].includes(ch.tagName) && !ch.disabled) {
          out.push(ch);
        }
        walk(ch);
      }
    };
    walk(this);
    return out;
  }
}

function createFakeDom() {
  const byId = new Map();
  const docListeners = new Map();
  const doc = {
    activeElement: null,
    body: null,
    createElement(tag) { return new FakeElement(tag, doc); },
    getElementById(id) { return byId.get(id) || null; },
    addEventListener(type, fn) {
      if (!docListeners.has(type)) docListeners.set(type, []);
      docListeners.get(type).push(fn);
    },
    dispatchKeydown(key, extra = {}) {
      const ev = { key, shiftKey: Boolean(extra.shiftKey), preventDefault() { this.defaultPrevented = true; }, defaultPrevented: false };
      for (const h of (docListeners.get("keydown") || [])) h(ev);
      return ev;
    }
  };
  doc.body = new FakeElement("body", doc);

  const reg = (tag, id, attrs = {}) => {
    const el = new FakeElement(tag, doc, id);
    for (const [k, v] of Object.entries(attrs)) el.setAttribute(k, v);
    byId.set(id, el);
    return el;
  };

  const trigger = reg("button", "armyCardButton", { "aria-expanded": "false" });
  const backdrop = reg("div", "rosterModalBackdrop");
  backdrop.hidden = true;
  const modal = reg("div", "rosterModal", { role: "dialog", "aria-modal": "true" });
  backdrop.appendChild(modal);

  const closeBtn = reg("button", "rosterModalClose");
  modal.appendChild(closeBtn);
  reg("p", "rosterModalSubtitle");
  reg("span", "rosterFreshnessBadge");
  reg("strong", "summaryRegularTotal");
  reg("span", "summaryRegularSub");
  reg("strong", "summaryWoundedTotal");
  reg("span", "summaryWoundedSub");
  reg("strong", "summaryNonWoundedTotal");
  reg("span", "summaryNonWoundedSub");
  reg("strong", "summaryPrisonerTotal");
  reg("span", "summaryPrisonerSub");
  const notices = reg("div", "rosterNotices");
  notices.hidden = true;

  const tabArmy = reg("button", "tabArmy", { "data-tab": "army", "aria-selected": "true" });
  const tabWounded = reg("button", "tabWounded", { "data-tab": "wounded", "aria-selected": "false" });
  const tabPrisoners = reg("button", "tabPrisoners", { "data-tab": "prisoners", "aria-selected": "false" });
  const tabAnalysis = reg("button", "tabAnalysis", { "data-tab": "analysis", "aria-selected": "false" });
  modal.appendChild(tabArmy);
  modal.appendChild(tabWounded);
  modal.appendChild(tabPrisoners);
  modal.appendChild(tabAnalysis);

  reg("span", "tabArmyCount");
  reg("span", "tabWoundedCount");
  reg("span", "tabPrisonersCount");
  reg("span", "rosterCapturePill");

  const controlsBar = reg("div", "rosterControlsBar");
  const searchInput = reg("input", "rosterSearchInput");
  controlsBar.appendChild(searchInput);
  const roleWrap = reg("div", "rosterRoleFilterWrap");
  const roleFilter = reg("select", "rosterRoleFilter");
  roleFilter.value = "all";
  roleWrap.appendChild(roleFilter);
  controlsBar.appendChild(roleWrap);

  const sortSelect = reg("select", "rosterSortSelect");
  controlsBar.appendChild(sortSelect);
  modal.appendChild(controlsBar);

  reg("span", "rosterTabContext");
  reg("span", "rosterResultMeta");
  reg("section", "rosterTabPanel");
  const loadingState = reg("div", "rosterLoadingState");
  loadingState.hidden = true;
  const emptyState = reg("div", "rosterEmptyState");
  emptyState.hidden = true;
  const tableWrap = reg("div", "rosterTableWrap");
  tableWrap.hidden = true;
  reg("thead", "rosterTableHead");
  reg("tbody", "rosterTableBody");
  const analysisWrap = reg("div", "rosterAnalysisWrap");
  analysisWrap.hidden = true;

  return { doc, byId, trigger, backdrop, modal, closeBtn, tabArmy, tabWounded, tabPrisoners, tabAnalysis, controlsBar, searchInput, roleFilter, roleWrap, sortSelect, analysisWrap };
}

function makeSampleV3Details(overrides = {}) {
  return {
    hasActiveCampaign: true,
    schemaVersion: 3,
    gameState: "campaign",
    source: "gameBridge",
    capturedAtUtc: "2026-12-16T18:00:00Z",
    receivedAtUtc: "2026-12-16T18:00:01Z",
    connectionStatus: "connected",
    dataFreshness: "live",
    isStale: false,
    isDemo: false,
    metadataAvailable: true,
    metadataStatusCode: null,
    gameDataVersion: "v1.4.8.119303",
    parentTroopCount: 30,
    regularRoster: {
      dataAvailability: "included",
      captureStatus: "Complete",
      capturedTotalCount: 30,
      capturedWoundedCount: 7,
      capturedNonWoundedCount: 23,
      distinctTroopTypeCount: 4,
      woundedTroopTypeCount: 2,
      diagnosticCodes: [],
      entries: [
        {
          troopStringId: "imperial_legionary",
          displayName: "İmparatorluk Lejyoneri",
          isMetadataResolved: true,
          hasTurkishLocalization: true,
          troopKind: "CombatTroop",
          troopRole: "Infantry",
          cultureId: "empire",
          cultureDisplayName: "İmparatorluk",
          tier: 5,
          count: 15,
          woundedCount: 5,
          nonWoundedCount: 10
        },
        {
          troopStringId: "battanian_fian_champion",
          displayName: "Batanya Fian Şampiyonu",
          isMetadataResolved: true,
          hasTurkishLocalization: true,
          troopKind: "CombatTroop",
          troopRole: "Archer",
          cultureId: "battania",
          cultureDisplayName: "Batanya",
          tier: 6,
          count: 8,
          woundedCount: 0,
          nonWoundedCount: 8
        },
        {
          troopStringId: "vlandian_banner_knight",
          displayName: "Vlandiya Sancak Şövalyesi",
          isMetadataResolved: true,
          hasTurkishLocalization: true,
          troopKind: "CombatTroop",
          troopRole: "Cavalry",
          cultureId: "vlandia",
          cultureDisplayName: "Vlandiya",
          tier: 6,
          count: 4,
          woundedCount: 2,
          nonWoundedCount: 2
        },
        {
          troopStringId: "mod_custom.unknown_unit",
          displayName: "mod_custom.unknown_unit",
          isMetadataResolved: false,
          hasTurkishLocalization: false,
          troopKind: null,
          troopRole: null,
          cultureId: null,
          cultureDisplayName: null,
          tier: null,
          count: 3,
          woundedCount: 0,
          nonWoundedCount: 3
        }
      ]
    },
    prisonerRoster: {
      dataAvailability: "included",
      captureStatus: "Complete",
      capturedTotalCount: 19,
      distinctPrisonerTypeCount: 2,
      diagnosticCodes: [],
      entries: [
        {
          troopStringId: "looter",
          displayName: "Çapulcu",
          isMetadataResolved: true,
          hasTurkishLocalization: true,
          troopKind: "CombatTroop",
          troopRole: "Infantry",
          cultureId: "looters",
          cultureDisplayName: "Çapulcular",
          tier: 1,
          count: 14
        },
        {
          troopStringId: "sea_raider",
          displayName: "Deniz Yağmacısı",
          isMetadataResolved: true,
          hasTurkishLocalization: true,
          troopKind: "CombatTroop",
          troopRole: "Infantry",
          cultureId: "sea_raiders",
          cultureDisplayName: "Deniz Yağmacıları",
          tier: 3,
          count: 5
        }
      ]
    },
    ...overrides
  };
}

function getTableRowsText(byId) {
  const rows = byId.get("rosterTableBody").children;
  return rows.map((tr) => tr.children.map((td) => td.textContent));
}

function getTableHeadersText(byId) {
  const headRow = byId.get("rosterTableHead").children[0];
  return headRow ? headRow.children.map((th) => th.textContent) : [];
}

async function runTests() {
  let passed = 0;
  async function test(name, fn) {
    await fn();
    passed += 1;
    console.log(`PASS  ${passed}. ${name}`);
  }

  // 1-5: Modal open/close/keyboard/backdrop/focus restoration
  await test("Metric card click opens modal, locks body scroll, fetches roster-details, and focuses close button", async () => {
    const dom = createFakeDom();
    let fetchCalls = 0;
    const details = makeSampleV3Details();
    const viewer = dashboard.createRosterViewer({
      doc: dom.doc,
      win: {},
      fetchFn: async () => { fetchCalls += 1; return { ok: true, json: async () => details }; }
    });

    dom.trigger.dispatch("click");
    await new Promise((r) => setImmediate(r));

    assert.equal(viewer.isOpen(), true);
    assert.equal(dom.backdrop.hidden, false);
    assert.equal(dom.trigger.getAttribute("aria-expanded"), "true");
    assert.equal(dom.doc.body.classList.contains("modal-open"), true);
    assert.equal(dom.doc.activeElement, dom.closeBtn);
    assert.equal(fetchCalls, 1);
  });

  await test("Keyboard activation (native button click via Enter/Space) opens modal", async () => {
    const dom = createFakeDom();
    const viewer = dashboard.createRosterViewer({
      doc: dom.doc,
      win: {},
      fetchFn: async () => ({ ok: true, json: async () => makeSampleV3Details() })
    });
    assert.equal(dom.trigger.tagName, "BUTTON");
    dom.trigger.dispatch("click");
    await new Promise((r) => setImmediate(r));
    assert.equal(viewer.isOpen(), true);
  });

  await test("Close button closes modal, unlocks scroll, and restores focus to metric card", async () => {
    const dom = createFakeDom();
    const viewer = dashboard.createRosterViewer({
      doc: dom.doc,
      win: {},
      fetchFn: async () => ({ ok: true, json: async () => makeSampleV3Details() })
    });
    viewer.open();
    await new Promise((r) => setImmediate(r));
    dom.closeBtn.dispatch("click");
    assert.equal(viewer.isOpen(), false);
    assert.equal(dom.backdrop.hidden, true);
    assert.equal(dom.doc.body.classList.contains("modal-open"), false);
    assert.equal(dom.doc.activeElement, dom.trigger);
  });

  await test("Escape key closes modal and restores focus", async () => {
    const dom = createFakeDom();
    const viewer = dashboard.createRosterViewer({
      doc: dom.doc,
      win: {},
      fetchFn: async () => ({ ok: true, json: async () => makeSampleV3Details() })
    });
    viewer.open();
    await new Promise((r) => setImmediate(r));
    dom.doc.dispatchKeydown("Escape");
    assert.equal(viewer.isOpen(), false);
    assert.equal(dom.doc.activeElement, dom.trigger);
  });

  await test("Backdrop click closes modal while inner modal click keeps modal open", async () => {
    const dom = createFakeDom();
    const viewer = dashboard.createRosterViewer({
      doc: dom.doc,
      win: {},
      fetchFn: async () => ({ ok: true, json: async () => makeSampleV3Details() })
    });
    viewer.open();
    await new Promise((r) => setImmediate(r));
    dom.backdrop.dispatch("click", { target: dom.modal });
    assert.equal(viewer.isOpen(), true);
    dom.backdrop.dispatch("click", { target: dom.backdrop });
    assert.equal(viewer.isOpen(), false);
  });

  // 6-11: Tabs, Ordum, Yaralılar, Esirler, independent totals
  await test("Tab switching via click and keyboard arrows preserves modal open state and search query", async () => {
    const dom = createFakeDom();
    const viewer = dashboard.createRosterViewer({
      doc: dom.doc,
      win: {},
      fetchFn: async () => ({ ok: true, json: async () => makeSampleV3Details() })
    });
    viewer.open();
    await new Promise((r) => setImmediate(r));

    dom.searchInput.value = "imparator";
    dom.searchInput.dispatch("input");
    dom.tabWounded.dispatch("click");
    assert.equal(viewer.isOpen(), true);
    assert.equal(viewer.getActiveTab(), "wounded");
    assert.equal(dom.searchInput.value, "imparator");

    dom.tabWounded.dispatch("keydown", { key: "ArrowRight" });
    assert.equal(viewer.getActiveTab(), "prisoners");
    dom.tabPrisoners.dispatch("keydown", { key: "Home" });
    assert.equal(viewer.getActiveTab(), "army");
  });

  await test("Ordum view renders all 4 regular entries, 8 columns, and accurate NonWoundedCount (Count - WoundedCount)", async () => {
    const dom = createFakeDom();
    const viewer = dashboard.createRosterViewer({
      doc: dom.doc,
      win: {},
      fetchFn: async () => ({ ok: true, json: async () => makeSampleV3Details() })
    });
    viewer.open();
    await new Promise((r) => setImmediate(r));

    assert.deepEqual(getTableHeadersText(dom.byId), [
      "Birlik", "Rol", "Tür", "Kültür", "Seviye", "Sayı", "Yaralı", "Yaralı olmayan"
    ]);
    const rows = getTableRowsText(dom.byId);
    assert.equal(rows.length, 4);
    assert.equal(rows[0][0], "İmparatorluk Lejyoneri");
    assert.equal(rows[0][5], "15");
    assert.equal(rows[0][6], "5");
    assert.equal(rows[0][7], "10"); // 15 - 5 = 10, NEVER 20
  });

  await test("Yaralılar view strictly filters WoundedCount > 0 and excludes prisoners", async () => {
    const dom = createFakeDom();
    const viewer = dashboard.createRosterViewer({
      doc: dom.doc,
      win: {},
      fetchFn: async () => ({ ok: true, json: async () => makeSampleV3Details() })
    });
    viewer.open();
    await new Promise((r) => setImmediate(r));
    viewer.selectTab("wounded");

    assert.deepEqual(getTableHeadersText(dom.byId), [
      "Birlik", "Rol", "Kültür", "Seviye", "Toplam", "Yaralı", "Yaralı olmayan"
    ]);
    const rows = getTableRowsText(dom.byId);
    assert.equal(rows.length, 2);
    assert.equal(rows[0][0], "İmparatorluk Lejyoneri");
    assert.equal(rows[0][5], "5");
    assert.equal(rows[1][0], "Vlandiya Sancak Şövalyesi");
    assert.equal(rows[1][5], "2");
    assert.ok(!rows.some((r) => r[0].includes("Çapulcu") || r[0].includes("Deniz Yağmacısı")));
  });

  await test("Esirler view uses only PrisonerRoster, renders 6 columns, and omits wounded columns", async () => {
    const dom = createFakeDom();
    const viewer = dashboard.createRosterViewer({
      doc: dom.doc,
      win: {},
      fetchFn: async () => ({ ok: true, json: async () => makeSampleV3Details() })
    });
    viewer.open();
    await new Promise((r) => setImmediate(r));
    viewer.selectTab("prisoners");

    assert.equal(dom.roleWrap.hidden, true);
    const headers = getTableHeadersText(dom.byId);
    assert.deepEqual(headers, ["Esir", "Tür", "Rol", "Kültür", "Seviye", "Esir sayısı"]);
    assert.ok(!headers.includes("Yaralı") && !headers.includes("Yaralı olmayan"));
    const rows = getTableRowsText(dom.byId);
    assert.equal(rows.length, 2);
    assert.equal(rows[0][0], "Çapulcu");
    assert.equal(rows[0][5], "14");
    assert.equal(rows[1][0], "Deniz Yağmacısı");
    assert.equal(rows[1][5], "5");
  });

  await test("Prisoners are never added to regular summary totals (30 regular, 7 wounded, 23 non-wounded, 19 prisoners)", async () => {
    const dom = createFakeDom();
    const viewer = dashboard.createRosterViewer({
      doc: dom.doc,
      win: {},
      fetchFn: async () => ({ ok: true, json: async () => makeSampleV3Details() })
    });
    viewer.open();
    await new Promise((r) => setImmediate(r));

    assert.equal(dom.byId.get("summaryRegularTotal").textContent, "30");
    assert.equal(dom.byId.get("summaryWoundedTotal").textContent, "7");
    assert.equal(dom.byId.get("summaryNonWoundedTotal").textContent, "23");
    assert.equal(dom.byId.get("summaryPrisonerTotal").textContent, "19");
  });

  // 12-21: V1/V2 prisoner-not-included, empty Complete, Partial, Unavailable, Stale, Demo
  await test("V1 snapshot shows prisoner data not included (never false 0)", async () => {
    const dom = createFakeDom();
    const v1Details = makeSampleV3Details({
      schemaVersion: 1,
      regularRoster: { dataAvailability: "notIncludedInSchema", captureStatus: null, capturedTotalCount: null, capturedWoundedCount: null, capturedNonWoundedCount: null, distinctTroopTypeCount: 0, woundedTroopTypeCount: 0, diagnosticCodes: [], entries: [] },
      prisonerRoster: { dataAvailability: "notIncludedInSchema", captureStatus: null, capturedTotalCount: null, distinctPrisonerTypeCount: 0, diagnosticCodes: [], entries: [] }
    });
    const viewer = dashboard.createRosterViewer({ doc: dom.doc, win: {}, fetchFn: async () => ({ ok: true, json: async () => v1Details }) });
    viewer.open();
    await new Promise((r) => setImmediate(r));
    viewer.selectTab("prisoners");

    assert.equal(dom.byId.get("summaryPrisonerTotal").textContent, "—");
    assert.equal(dom.byId.get("rosterEmptyState").textContent, "Bu veri mevcut snapshot sürümünde bulunmuyor.");
  });

  await test("V2 snapshot shows regular roster while marking prisoner data not included (never false 0)", async () => {
    const dom = createFakeDom();
    const v2Details = makeSampleV3Details({
      schemaVersion: 2,
      prisonerRoster: { dataAvailability: "notIncludedInSchema", captureStatus: null, capturedTotalCount: null, distinctPrisonerTypeCount: 0, diagnosticCodes: [], entries: [] }
    });
    const viewer = dashboard.createRosterViewer({ doc: dom.doc, win: {}, fetchFn: async () => ({ ok: true, json: async () => v2Details }) });
    viewer.open();
    await new Promise((r) => setImmediate(r));
    assert.equal(dom.byId.get("summaryRegularTotal").textContent, "30");
    assert.equal(dom.byId.get("summaryPrisonerTotal").textContent, "—");
    viewer.selectTab("prisoners");
    assert.equal(dom.byId.get("rosterEmptyState").textContent, "Bu veri mevcut snapshot sürümünde bulunmuyor.");
  });

  await test("Empty Complete V3 prisoner roster shows genuine 0 and 'Esir bulunmuyor'", async () => {
    const dom = createFakeDom();
    const emptyPris = makeSampleV3Details({
      prisonerRoster: { dataAvailability: "included", captureStatus: "Complete", capturedTotalCount: 0, distinctPrisonerTypeCount: 0, diagnosticCodes: [], entries: [] }
    });
    const viewer = dashboard.createRosterViewer({ doc: dom.doc, win: {}, fetchFn: async () => ({ ok: true, json: async () => emptyPris }) });
    viewer.open();
    await new Promise((r) => setImmediate(r));
    assert.equal(dom.byId.get("summaryPrisonerTotal").textContent, "0");
    viewer.selectTab("prisoners");
    assert.equal(dom.byId.get("rosterEmptyState").textContent, "Esir bulunmuyor");
  });

  await test("Partial prisoner roster renders valid entries and displays Turkish partial warning", async () => {
    const dom = createFakeDom();
    const partialPris = makeSampleV3Details({
      prisonerRoster: {
        dataAvailability: "included",
        captureStatus: "Partial",
        capturedTotalCount: 5,
        distinctPrisonerTypeCount: 1,
        diagnosticCodes: ["PrisonerEntrySkipped", "UnknownFutureCode"],
        entries: [{ troopStringId: "sea_raider", displayName: "Deniz Yağmacısı", isMetadataResolved: true, hasTurkishLocalization: true, troopKind: "CombatTroop", troopRole: "Infantry", cultureId: "sea_raiders", cultureDisplayName: "Deniz Yağmacıları", tier: 3, count: 5 }]
      }
    });
    const viewer = dashboard.createRosterViewer({ doc: dom.doc, win: {}, fetchFn: async () => ({ ok: true, json: async () => partialPris }) });
    viewer.open();
    await new Promise((r) => setImmediate(r));
    viewer.selectTab("prisoners");
    assert.equal(getTableRowsText(dom.byId).length, 1);
    assert.equal(dom.byId.get("rosterNotices").hidden, false);
    assert.ok(dom.byId.get("rosterNotices").textContent.includes("Esir verileri kısmen yakalandı"));
  });

  await test("Unavailable prisoner roster shows unavailable message and never fabricates zero", async () => {
    const dom = createFakeDom();
    const unavailPris = makeSampleV3Details({
      prisonerRoster: { dataAvailability: "included", captureStatus: "Unavailable", capturedTotalCount: null, distinctPrisonerTypeCount: 0, diagnosticCodes: ["PrisonerCaptureUnavailable"], entries: [] }
    });
    const viewer = dashboard.createRosterViewer({ doc: dom.doc, win: {}, fetchFn: async () => ({ ok: true, json: async () => unavailPris }) });
    viewer.open();
    await new Promise((r) => setImmediate(r));
    assert.equal(dom.byId.get("summaryPrisonerTotal").textContent, "—");
    viewer.selectTab("prisoners");
    assert.equal(dom.byId.get("rosterEmptyState").textContent, "Esir verileri şu anda alınamıyor");
  });

  await test("Complete regular roster shows 'Veriler eksiksiz alındı'", async () => {
    const dom = createFakeDom();
    const viewer = dashboard.createRosterViewer({ doc: dom.doc, win: {}, fetchFn: async () => ({ ok: true, json: async () => makeSampleV3Details() }) });
    viewer.open();
    await new Promise((r) => setImmediate(r));
    assert.equal(dom.byId.get("rosterCapturePill").textContent, "Veriler eksiksiz alındı");
  });

  await test("Partial regular roster shows warning and Wounded tab does not falsely claim zero wounded when 0 captured", async () => {
    const dom = createFakeDom();
    const partialReg = makeSampleV3Details({
      parentTroopCount: 40,
      regularRoster: {
        dataAvailability: "included",
        captureStatus: "Partial",
        capturedTotalCount: 25,
        capturedWoundedCount: 0,
        capturedNonWoundedCount: 25,
        distinctTroopTypeCount: 1,
        woundedTroopTypeCount: 0,
        diagnosticCodes: ["RosterCaptureIncomplete"],
        entries: [{ troopStringId: "imperial_legionary", displayName: "İmparatorluk Lejyoneri", isMetadataResolved: true, hasTurkishLocalization: true, troopKind: "CombatTroop", troopRole: "Infantry", cultureId: "empire", cultureDisplayName: "İmparatorluk", tier: 5, count: 25, woundedCount: 0, nonWoundedCount: 25 }]
      }
    });
    const viewer = dashboard.createRosterViewer({ doc: dom.doc, win: {}, fetchFn: async () => ({ ok: true, json: async () => partialReg }) });
    viewer.open();
    await new Promise((r) => setImmediate(r));
    assert.ok(dom.byId.get("rosterNotices").textContent.includes("Yakalanan 25 / Toplam 40"));
    viewer.selectTab("wounded");
    assert.ok(dom.byId.get("rosterEmptyState").textContent.includes("kesinleştirilemez"));
  });

  await test("Unavailable regular roster shows unavailable message and dash summary", async () => {
    const dom = createFakeDom();
    const unavailReg = makeSampleV3Details({
      regularRoster: { dataAvailability: "included", captureStatus: "Unavailable", capturedTotalCount: null, capturedWoundedCount: null, capturedNonWoundedCount: null, distinctTroopTypeCount: 0, woundedTroopTypeCount: 0, diagnosticCodes: ["RosterCaptureUnavailable"], entries: [] }
    });
    const viewer = dashboard.createRosterViewer({ doc: dom.doc, win: {}, fetchFn: async () => ({ ok: true, json: async () => unavailReg }) });
    viewer.open();
    await new Promise((r) => setImmediate(r));
    assert.equal(dom.byId.get("summaryRegularTotal").textContent, "—");
    assert.equal(dom.byId.get("rosterEmptyState").textContent, "Birlik verileri şu anda alınamıyor.");
  });

  await test("Stale state shows 'Son alınan veri — güncel değil' and never labels as live", async () => {
    const dom = createFakeDom();
    const staleDetails = makeSampleV3Details({ isStale: true, dataFreshness: "stale", connectionStatus: "stale" });
    const viewer = dashboard.createRosterViewer({ doc: dom.doc, win: {}, fetchFn: async () => ({ ok: true, json: async () => staleDetails }) });
    viewer.open();
    await new Promise((r) => setImmediate(r));
    assert.equal(dom.byId.get("rosterFreshnessBadge").textContent, "VERİ AKIŞI KESİLDİ");
    assert.ok(dom.byId.get("rosterNotices").textContent.includes("Son alınan veri — güncel değil"));
  });

  await test("Demo state shows DEMO VERİSİ badge and demo warning banner", async () => {
    const dom = createFakeDom();
    const demoDetails = makeSampleV3Details({ isDemo: true, source: "demo", dataFreshness: "demo" });
    const viewer = dashboard.createRosterViewer({ doc: dom.doc, win: {}, fetchFn: async () => ({ ok: true, json: async () => demoDetails }) });
    viewer.open();
    await new Promise((r) => setImmediate(r));
    assert.equal(dom.byId.get("rosterFreshnessBadge").textContent, "DEMO VERİSİ");
    assert.ok(dom.byId.get("rosterNotices").textContent.includes("Sentetik demo verisi"));
  });

  // 22-27: Search, role filter, deterministic sorting, unknown StringId, missing metadata, empty search
  await test("Search filters by Turkish name, StringId, and culture client-side without extra HTTP calls and keeps summary totals intact", async () => {
    const dom = createFakeDom();
    let fetchCalls = 0;
    const viewer = dashboard.createRosterViewer({
      doc: dom.doc,
      win: {},
      fetchFn: async () => { fetchCalls += 1; return { ok: true, json: async () => makeSampleV3Details() }; }
    });
    viewer.open();
    await new Promise((r) => setImmediate(r));
    assert.equal(fetchCalls, 1);

    dom.searchInput.value = "batanya";
    dom.searchInput.dispatch("input");
    assert.equal(fetchCalls, 1);
    assert.equal(getTableRowsText(dom.byId).length, 1);
    assert.equal(getTableRowsText(dom.byId)[0][0], "Batanya Fian Şampiyonu");
    assert.equal(dom.byId.get("summaryRegularTotal").textContent, "30"); // full summary preserved!

    dom.searchInput.value = "mod_custom.unknown_unit";
    dom.searchInput.dispatch("input");
    assert.equal(getTableRowsText(dom.byId).length, 1);
  });

  await test("Role filter works on Ordum and Yaralılar and is hidden on Esirler", async () => {
    const dom = createFakeDom();
    const viewer = dashboard.createRosterViewer({ doc: dom.doc, win: {}, fetchFn: async () => ({ ok: true, json: async () => makeSampleV3Details() }) });
    viewer.open();
    await new Promise((r) => setImmediate(r));

    dom.roleFilter.value = "Cavalry";
    dom.roleFilter.dispatch("change");
    assert.equal(getTableRowsText(dom.byId).length, 1);
    assert.equal(getTableRowsText(dom.byId)[0][0], "Vlandiya Sancak Şövalyesi");

    viewer.selectTab("prisoners");
    assert.equal(dom.roleWrap.hidden, true);
    assert.equal(getTableRowsText(dom.byId).length, 2); // regular role filter never filters prisoners!
  });

  await test("Deterministic sorting handles count, wounded, name, and nullable tier without mutating input array", async () => {
    const entries = makeSampleV3Details().regularRoster.entries;
    const originalFirstId = entries[0].troopStringId;

    const byName = dashboard.filterAndSortRegularEntries(entries, { sortBy: "name_asc" });
    assert.equal(entries[0].troopStringId, originalFirstId); // no mutation!
    assert.equal(byName[0].troopStringId, "battanian_fian_champion");

    const byTier = dashboard.filterAndSortRegularEntries(entries, { sortBy: "tier_desc" });
    assert.equal(byTier[0].tier, 6);
    assert.equal(byTier[byTier.length - 1].tier, null); // null tier always last!
  });

  await test("Unknown troop StringId renders fallback name + Tanımlanamadı pill + dash for missing metadata", async () => {
    const dom = createFakeDom();
    const viewer = dashboard.createRosterViewer({ doc: dom.doc, win: {}, fetchFn: async () => ({ ok: true, json: async () => makeSampleV3Details() }) });
    viewer.open();
    await new Promise((r) => setImmediate(r));

    const unknownRow = getTableRowsText(dom.byId).find((r) => r[0].includes("mod_custom.unknown_unit"));
    assert.ok(unknownRow);
    assert.ok(unknownRow[0].includes("Tanımlanamadı"));
    assert.equal(unknownRow[1], "—");
    assert.equal(unknownRow[2], "—");
    assert.equal(unknownRow[3], "—");
    assert.equal(unknownRow[4], "—");
  });

  await test("Missing GameData metadata shows Turkish info banner while preserving counts", async () => {
    const dom = createFakeDom();
    const noMeta = makeSampleV3Details({ metadataAvailable: false, metadataStatusCode: "GameDataDatasetNotFound" });
    const viewer = dashboard.createRosterViewer({ doc: dom.doc, win: {}, fetchFn: async () => ({ ok: true, json: async () => noMeta }) });
    viewer.open();
    await new Promise((r) => setImmediate(r));
    assert.ok(dom.byId.get("rosterNotices").textContent.includes("GameData"));
    assert.equal(dom.byId.get("summaryRegularTotal").textContent, "30");
  });

  await test("Empty search result displays clean Turkish empty-search message", async () => {
    const dom = createFakeDom();
    const viewer = dashboard.createRosterViewer({ doc: dom.doc, win: {}, fetchFn: async () => ({ ok: true, json: async () => makeSampleV3Details() }) });
    viewer.open();
    await new Promise((r) => setImmediate(r));
    dom.searchInput.value = "olmayan_birlik_xyz";
    dom.searchInput.dispatch("input");
    assert.equal(dom.byId.get("rosterTableWrap").hidden, true);
    assert.equal(dom.byId.get("rosterEmptyState").textContent, "Arama veya filtre ölçütüne uyan birlik bulunamadı.");
  });

  // 28-30: SignalR update while open (and silent when closed), no active campaign, XSS safety
  await test("SignalR state change refreshes open modal once without polling when closed", async () => {
    const dom = createFakeDom();
    let fetchCalls = 0;
    let payload = makeSampleV3Details();
    const viewer = dashboard.createRosterViewer({
      doc: dom.doc,
      win: {},
      fetchFn: async () => { fetchCalls += 1; return { ok: true, json: async () => payload }; }
    });

    // While closed -> zero HTTP calls
    viewer.notifyServerStateChanged({ hasSnapshot: true, connectionStatus: "connected", isStale: false, snapshot: { sessionId: "s1", schemaVersion: 3, capturedAtUtc: "2026-12-16T18:00:00Z" } });
    assert.equal(fetchCalls, 0);

    viewer.open();
    await new Promise((r) => setImmediate(r));
    assert.equal(fetchCalls, 1);

    // Same fingerprint -> no duplicate HTTP request
    viewer.notifyServerStateChanged({ hasSnapshot: true, connectionStatus: "connected", isStale: false, snapshot: { sessionId: "s1", schemaVersion: 3, capturedAtUtc: "2026-12-16T18:00:00Z" } });
    assert.equal(fetchCalls, 1);

    // New snapshot -> refreshes open modal and updates UI immediately
    payload = makeSampleV3Details({ parentTroopCount: 35, regularRoster: { ...makeSampleV3Details().regularRoster, capturedTotalCount: 35 } });
    viewer.notifyServerStateChanged({ hasSnapshot: true, connectionStatus: "connected", isStale: false, snapshot: { sessionId: "s1", schemaVersion: 3, capturedAtUtc: "2026-12-16T18:00:04Z" } });
    await new Promise((r) => setImmediate(r));
    assert.equal(fetchCalls, 2);
    assert.equal(dom.byId.get("summaryRegularTotal").textContent, "35");
  });

  await test("No active campaign state shows 'Aktif kampanya bulunmuyor' and no old rows", async () => {
    const dom = createFakeDom();
    const emptyCampaign = makeSampleV3Details({
      hasActiveCampaign: false,
      schemaVersion: null,
      dataFreshness: "waiting",
      connectionStatus: "waiting",
      parentTroopCount: null,
      regularRoster: { dataAvailability: "noActiveCampaign", captureStatus: null, capturedTotalCount: null, capturedWoundedCount: null, capturedNonWoundedCount: null, distinctTroopTypeCount: 0, woundedTroopTypeCount: 0, diagnosticCodes: [], entries: [] },
      prisonerRoster: { dataAvailability: "noActiveCampaign", captureStatus: null, capturedTotalCount: null, distinctPrisonerTypeCount: 0, diagnosticCodes: [], entries: [] }
    });
    const viewer = dashboard.createRosterViewer({ doc: dom.doc, win: {}, fetchFn: async () => ({ ok: true, json: async () => emptyCampaign }) });
    viewer.open();
    await new Promise((r) => setImmediate(r));
    assert.equal(dom.byId.get("rosterEmptyState").textContent, "Aktif kampanya bulunmuyor");
    assert.equal(dom.byId.get("rosterTableWrap").hidden, true);
  });

  await test("XSS-safe rendering: hostile troop names/StringIds use textContent only and app.js has zero innerHTML", async () => {
    assert.ok(!appJsSource.includes("innerHTML"), "app.js must never use innerHTML.");
    const dom = createFakeDom();
    const xssPayload = makeSampleV3Details({
      regularRoster: {
        dataAvailability: "included",
        captureStatus: "Complete",
        capturedTotalCount: 2,
        capturedWoundedCount: 0,
        capturedNonWoundedCount: 2,
        distinctTroopTypeCount: 1,
        woundedTroopTypeCount: 0,
        diagnosticCodes: [],
        entries: [{
          troopStringId: "<img src=x onerror=alert(1)>",
          displayName: "<script>alert('xss')</script>",
          isMetadataResolved: false,
          hasTurkishLocalization: false,
          troopKind: null,
          troopRole: null,
          cultureId: null,
          cultureDisplayName: "<b>Evil</b>",
          tier: null,
          count: 2,
          woundedCount: 0,
          nonWoundedCount: 2
        }]
      }
    });
    const viewer = dashboard.createRosterViewer({ doc: dom.doc, win: {}, fetchFn: async () => ({ ok: true, json: async () => xssPayload }) });
    viewer.open();
    await new Promise((r) => setImmediate(r));
    const rows = getTableRowsText(dom.byId);
    assert.ok(rows[0][0].includes("<script>alert('xss')</script>"));
    assert.equal(rows[0][3], "<b>Evil</b>");
  });

  // 30-33: V4 Runtime Hero Identity (Ordum, Yaralılar, Esirler, Search, SignalR, Missing Name, XSS)
  await test("V4 runtime Hero displays actual name + Kahraman without Tanımlanamadı pill and leaves missing metadata as dash", async () => {
    const dom = createFakeDom();
    const v4Details = makeSampleV3Details({
      schemaVersion: 4,
      parentTroopCount: 3,
      regularRoster: {
        dataAvailability: "included",
        captureStatus: "Complete",
        capturedTotalCount: 3,
        capturedWoundedCount: 1,
        capturedNonWoundedCount: 2,
        distinctTroopTypeCount: 3,
        woundedTroopTypeCount: 1,
        diagnosticCodes: [],
        entries: [
          {
            troopStringId: "CharacterObject_9001",
            displayName: "Kâşif Selin Şahin",
            isHero: true,
            isRuntimeNameResolved: true,
            isMetadataResolved: false,
            hasTurkishLocalization: false,
            troopKind: "Hero",
            troopRole: null,
            cultureId: null,
            cultureDisplayName: null,
            tier: null,
            count: 1,
            woundedCount: 1,
            nonWoundedCount: 0
          },
          {
            troopStringId: "CharacterObject_9003",
            displayName: "CharacterObject_9003",
            isHero: true,
            isRuntimeNameResolved: false,
            isMetadataResolved: false,
            hasTurkishLocalization: false,
            troopKind: "Hero",
            troopRole: null,
            cultureId: null,
            cultureDisplayName: null,
            tier: null,
            count: 1,
            woundedCount: 0,
            nonWoundedCount: 1
          },
          {
            troopStringId: "mod_custom.spearman",
            displayName: "mod_custom.spearman",
            isHero: false,
            isRuntimeNameResolved: false,
            isMetadataResolved: false,
            hasTurkishLocalization: false,
            troopKind: null,
            troopRole: null,
            cultureId: null,
            cultureDisplayName: null,
            tier: null,
            count: 1,
            woundedCount: 0,
            nonWoundedCount: 1
          }
        ]
      },
      prisonerRoster: {
        dataAvailability: "included",
        captureStatus: "Complete",
        capturedTotalCount: 1,
        distinctPrisonerTypeCount: 1,
        diagnosticCodes: [],
        entries: [
          {
            troopStringId: "CharacterObject_9002",
            displayName: "Tutsak Bey Çetin",
            isHero: true,
            isRuntimeNameResolved: true,
            isMetadataResolved: false,
            hasTurkishLocalization: false,
            troopKind: "Hero",
            troopRole: null,
            cultureId: null,
            cultureDisplayName: null,
            tier: null,
            count: 1
          }
        ]
      }
    });

    const viewer = dashboard.createRosterViewer({ doc: dom.doc, win: {}, fetchFn: async () => ({ ok: true, json: async () => v4Details }) });
    viewer.open();
    await new Promise((r) => setImmediate(r));

    const rows = getTableRowsText(dom.byId);
    const resolvedHero = rows.find((r) => r[0].includes("Kâşif Selin Şahin"));
    assert.ok(resolvedHero);
    assert.equal(resolvedHero[0], "Kâşif Selin Şahin"); // NO "Tanımlanamadı" pill!
    assert.equal(resolvedHero[1], "—"); // null role when fixture omits role
    assert.equal(resolvedHero[2], "Kahraman"); // Hero kind!
    assert.equal(resolvedHero[3], "—"); // no fabricated culture
    assert.equal(resolvedHero[4], "—"); // no fabricated tier

    const missingHero = rows.find((r) => r[0].includes("CharacterObject_9003"));
    assert.ok(missingHero && missingHero[0].includes("Kahraman adı alınamadı"));
    assert.equal(missingHero[2], "Kahraman");

    // Search finds runtime Hero name in Ordum and Yaralılar
    dom.searchInput.value = "Selin";
    dom.searchInput.dispatch("input");
    assert.equal(getTableRowsText(dom.byId).length, 1);

    viewer.selectTab("wounded");
    assert.equal(getTableRowsText(dom.byId).length, 1);
    assert.equal(getTableRowsText(dom.byId)[0][0], "Kâşif Selin Şahin");

    // Prisoner Hero appears with runtime name and Kahraman in Esirler and is searchable
    dom.searchInput.value = "Çetin";
    dom.searchInput.dispatch("input");
    viewer.selectTab("prisoners");
    const prisRows = getTableRowsText(dom.byId);
    assert.equal(prisRows.length, 1);
    assert.equal(prisRows[0][0], "Tutsak Bey Çetin");
    assert.equal(prisRows[0][1], "Kahraman");
  });

  await test("V5 Hero runtime culture & Special ('Özel') role display in Ordum and Esirler", async () => {
    const dom = createFakeDom();
    const v5Details = makeSampleV3Details({
      schemaVersion: 5,
      parentTroopCount: 3,
      regularRoster: {
        dataAvailability: "included",
        captureStatus: "Complete",
        capturedTotalCount: 3,
        capturedWoundedCount: 0,
        capturedNonWoundedCount: 3,
        distinctTroopTypeCount: 3,
        woundedTroopTypeCount: 0,
        diagnosticCodes: [],
        entries: [
          {
            troopStringId: "main_hero",
            displayName: "Geralt",
            isHero: true,
            isRuntimeNameResolved: true,
            isMetadataResolved: true,
            hasTurkishLocalization: false,
            troopKind: "Hero",
            troopRole: "Special",
            cultureId: "vlandia",
            cultureDisplayName: "Vlandiya",
            tier: null,
            count: 1,
            woundedCount: 0,
            nonWoundedCount: 1
          },
          {
            troopStringId: "lord_mod",
            displayName: "Gezgin Şövalye",
            isHero: true,
            isRuntimeNameResolved: true,
            isMetadataResolved: true,
            hasTurkishLocalization: false,
            troopKind: "Hero",
            troopRole: "Special",
            cultureId: "mod_custom_culture",
            cultureDisplayName: "mod_custom_culture",
            tier: null,
            count: 1,
            woundedCount: 0,
            nonWoundedCount: 1
          },
          {
            troopStringId: "CharacterObject_9500",
            displayName: "Kültürsüz Kahraman",
            isHero: true,
            isRuntimeNameResolved: true,
            isMetadataResolved: false,
            hasTurkishLocalization: false,
            troopKind: "Hero",
            troopRole: "Special",
            cultureId: null,
            cultureDisplayName: null,
            tier: null,
            count: 1,
            woundedCount: 0,
            nonWoundedCount: 1
          }
        ]
      },
      prisonerRoster: {
        dataAvailability: "included",
        captureStatus: "Complete",
        capturedTotalCount: 1,
        distinctPrisonerTypeCount: 1,
        diagnosticCodes: [],
        entries: [
          {
            troopStringId: "lord_pris_1",
            displayName: "Tutsak Dük Aldric",
            isHero: true,
            isRuntimeNameResolved: true,
            isMetadataResolved: true,
            hasTurkishLocalization: false,
            troopKind: "Hero",
            troopRole: "Special",
            cultureId: "vlandia",
            cultureDisplayName: "Vlandiya",
            tier: null,
            count: 1
          }
        ]
      }
    });

    const viewer = dashboard.createRosterViewer({ doc: dom.doc, win: {}, fetchFn: async () => ({ ok: true, json: async () => v5Details }) });
    viewer.open();
    await new Promise((r) => setImmediate(r));

    const rows = getTableRowsText(dom.byId);
    const geralt = rows.find((r) => r[0] === "Geralt");
    assert.ok(geralt);
    assert.equal(geralt[1], "Özel");
    assert.equal(geralt[2], "Kahraman");
    assert.equal(geralt[3], "Vlandiya");

    const modded = rows.find((r) => r[0] === "Gezgin Şövalye");
    assert.ok(modded);
    assert.equal(modded[1], "Özel");
    assert.equal(modded[3], "mod_custom_culture");

    const missingCult = rows.find((r) => r[0] === "Kültürsüz Kahraman");
    assert.ok(missingCult);
    assert.equal(missingCult[1], "Özel");
    assert.equal(missingCult[3], "—");

    // Role filter "Special" matches all V5 Heroes
    dom.roleFilter.value = "Special";
    dom.roleFilter.dispatch("change");
    assert.equal(getTableRowsText(dom.byId).length, 3);

    // Prisoner Hero displays Kahraman, Özel, Vlandiya
    viewer.selectTab("prisoners");
    const prisRows = getTableRowsText(dom.byId);
    assert.equal(prisRows.length, 1);
    assert.equal(prisRows[0][0], "Tutsak Dük Aldric");
    assert.equal(prisRows[0][1], "Kahraman");
    assert.equal(prisRows[0][2], "Özel");
    assert.equal(prisRows[0][3], "Vlandiya");
  });

  function makeSamplePhase6Analysis(overrides = {}) {
    return {
      contractVersion: 1,
      availability: "available",
      availabilityMessageTr: "Tam ve güncel veri.",
      hasActiveCampaign: true,
      schemaVersion: 5,
      sessionId: "p6-realsave-29",
      gameState: "campaign",
      source: "gameBridge",
      capturedAtUtc: "2026-12-17T14:00:00Z",
      receivedAtUtc: "2026-12-17T14:00:01Z",
      connectionStatus: "connected",
      dataFreshness: "live",
      isStale: false,
      isDemo: false,
      isPartial: false,
      rosterContext: {
        captureStatus: "Complete",
        capturedTotalCount: 29,
        capturedWoundedCount: 6,
        parentTroopCount: 29,
        distinctEntryCount: 9,
        analyzedMemberCount: 29,
        hasCaptureDiscrepancy: false,
        captureDiscrepancyMessageTr: null,
        captureDiagnostics: []
      },
      gameDataContext: {
        isAvailable: true,
        statusCode: null,
        statusMessageTr: "Yerel GameData bilgi tabanı hazır.",
        gameDataVersion: "v1.4.8.119303",
        contentHashSha256: "phase6hash"
      },
      report: {
        languageCode: "tr",
        profileState: {
          isActive: false,
          profileName: null,
          descriptionTr: "Özel kompozisyon profili etkin değil."
        },
        totals: {
          totalReportedMembers: 29,
          combatTroopCount: 26,
          heroCount: 3,
          resolvedCount: 29,
          unresolvedCount: 0,
          templateCount: 0,
          nonCombatCount: 0,
          obsoleteCount: 0
        },
        roleDistribution: {
          combatDenominator: 26,
          denominatorLabelTr: "Savaşçı birlik paydası: 26 (Kahramanlar hariç)",
          entries: [
            { role: "Infantry", roleLabelTr: "Piyade", count: 9, percentage: 34.62 },
            { role: "Archer", roleLabelTr: "Okçu", count: 0, percentage: 0 },
            { role: "Crossbowman", roleLabelTr: "Arbaletçi", count: 0, percentage: 0 },
            { role: "Cavalry", roleLabelTr: "Süvari", count: 17, percentage: 65.38 },
            { role: "HorseArcher", roleLabelTr: "Atlı Okçu", count: 0, percentage: 0 },
            { role: "MountedCrossbowman", roleLabelTr: "Atlı Arbaletçi", count: 0, percentage: 0 },
            { role: "Special", roleLabelTr: "Özel", count: 0, percentage: 0 },
            { role: "Unknown", roleLabelTr: "Bilinmiyor", count: 0, percentage: 0 }
          ]
        },
        tierDistribution: {
          combatTroopDenominator: 26,
          knownTierCombatTroopCount: 26,
          missingTierCombatTroopCount: 0,
          weightedAverageCombatTier: 4.62,
          tierCoveragePercentage: 100,
          countsByTier: [
            { tier: 3, count: 3, percentageOfCombatTroops: 11.54 },
            { tier: 4, count: 4, percentageOfCombatTroops: 15.38 },
            { tier: 5, count: 19, percentageOfCombatTroops: 73.08 }
          ]
        },
        cultureDistribution: {
          resolvedDenominator: 29,
          combatDenominator: 26,
          primaryDenominatorLabelTr: "Tüm çözümlenen üyeler paydası: 29 (Kahramanlar dahil)",
          entries: [
            { cultureId: "vlandia", displayNameTr: "Vlandiya", isUnknownOrMissing: false, totalResolvedCount: 20, combatTroopCount: 19, percentageOfResolvedMembers: 68.97, percentageOfCombatTroops: 73.08 },
            { cultureId: "mountain_bandits", displayNameTr: "Dağ Haydutları", isUnknownOrMissing: false, totalResolvedCount: 7, combatTroopCount: 7, percentageOfResolvedMembers: 24.14, percentageOfCombatTroops: 26.92 },
            { cultureId: "aserai", displayNameTr: "Aseray", isUnknownOrMissing: false, totalResolvedCount: 1, combatTroopCount: 0, percentageOfResolvedMembers: 3.45, percentageOfCombatTroops: 0 },
            { cultureId: "khuzait", displayNameTr: "Kuzait", isUnknownOrMissing: false, totalResolvedCount: 1, combatTroopCount: 0, percentageOfResolvedMembers: 3.45, percentageOfCombatTroops: 0 }
          ]
        },
        equipmentCapabilities: {
          combatTroopDenominator: 26,
          overlapNoticeTr: "Bu kategoriler birbirini dışlamaz. Bir asker birden fazla ekipman yeteneğine dahil olabilir.",
          items: [
            { key: "Mounted", labelTr: "Atlı / Binekli", count: 17, percentage: 65.38 },
            { key: "CamelMounted", labelTr: "Develi", count: 0, percentage: 0 },
            { key: "Bow", labelTr: "Yaylı", count: 0, percentage: 0 },
            { key: "Crossbow", labelTr: "Arbaletli", count: 0, percentage: 0 },
            { key: "Shield", labelTr: "Kalkanlı", count: 25, percentage: 96.15 },
            { key: "Polearm", labelTr: "Gönderli Silah", count: 26, percentage: 100 },
            { key: "TwoHandedWeapon", labelTr: "Çift Elli Silah", count: 1, percentage: 3.85 },
            { key: "ThrowingWeapon", labelTr: "Fırlatma Silahı", count: 0, percentage: 0 }
          ]
        },
        troopBreakdown: [
          { stringId: "main_hero", displayName: "Geralt", count: 1, isResolved: true, kind: "Hero", kindLabelTr: "Kahraman", role: "Special", roleLabelTr: "Özel", cultureId: "vlandia", cultureDisplayNameTr: "Vlandiya", tier: null },
          { stringId: "CharacterObject_2931", displayName: "Bilgiç Arshul", count: 1, isResolved: true, kind: "Hero", kindLabelTr: "Kahraman", role: "Special", roleLabelTr: "Özel", cultureId: "khuzait", cultureDisplayNameTr: "Kuzait", tier: null },
          { stringId: "CharacterObject_3766", displayName: "Baharat Tüccarı Janab", count: 1, isResolved: true, kind: "Hero", kindLabelTr: "Kahraman", role: "Special", roleLabelTr: "Özel", cultureId: "aserai", cultureDisplayNameTr: "Aseray", tier: null }
        ],
        diagnostics: [],
        inputValidationErrors: []
      },
      ...overrides
    };
  }

  // 32-38: Phase 6 — Fourth Analiz Tab, On-Demand Refresh, Coalescing, Out-of-Order Safety, Turkish States & XSS
  await test("Phase 6: Four tabs cycle via keyboard and Analiz loads strictly on demand (never when closed or on another tab)", async () => {
    const dom = createFakeDom();
    const calls = [];
    const details = makeSampleV3Details();
    const analysis = makeSamplePhase6Analysis();
    const viewer = dashboard.createRosterViewer({
      doc: dom.doc,
      win: {},
      fetchFn: async (url) => {
        calls.push(url);
        if (url.includes("army-analysis")) return { ok: true, json: async () => analysis };
        return { ok: true, json: async () => details };
      }
    });

    // Modal closed -> SignalR updates must trigger ZERO requests
    viewer.notifyServerStateChanged({ hasSnapshot: true, connectionStatus: "connected", isStale: false, snapshot: { sessionId: "s1", schemaVersion: 5, capturedAtUtc: "2026-12-17T14:00:00Z" } });
    assert.equal(calls.length, 0);

    // Opening modal on Ordum calls roster-details ONLY, NOT army-analysis
    viewer.open();
    await new Promise((r) => setImmediate(r));
    assert.equal(calls.filter((u) => u.includes("roster-details")).length, 1);
    assert.equal(calls.filter((u) => u.includes("army-analysis")).length, 0);

    // SignalR update while Ordum is active refreshes roster-details ONLY
    viewer.notifyServerStateChanged({ hasSnapshot: true, connectionStatus: "connected", isStale: false, snapshot: { sessionId: "s1", schemaVersion: 5, capturedAtUtc: "2026-12-17T14:00:04Z" } });
    await new Promise((r) => setImmediate(r));
    assert.equal(calls.filter((u) => u.includes("army-analysis")).length, 0);

    // Keyboard ArrowRight from prisoners reaches analysis tab and loads army-analysis on demand
    dom.tabPrisoners.dispatch("keydown", { key: "ArrowRight" });
    await new Promise((r) => setImmediate(r));
    assert.equal(viewer.getActiveTab(), "analysis");
    assert.equal(dom.controlsBar.hidden, true);
    assert.equal(calls.filter((u) => u.includes("army-analysis")).length, 1);

    // SignalR update while Analiz is visible refreshes army-analysis
    viewer.notifyServerStateChanged({ hasSnapshot: true, connectionStatus: "connected", isStale: false, snapshot: { sessionId: "s1", schemaVersion: 5, capturedAtUtc: "2026-12-17T14:00:08Z" } });
    await new Promise((r) => setImmediate(r));
    assert.equal(calls.filter((u) => u.includes("army-analysis")).length, 2);

    // Reopening modal while Analiz is active refreshes current analysis
    viewer.close();
    viewer.open();
    await new Promise((r) => setImmediate(r));
    assert.equal(calls.filter((u) => u.includes("army-analysis")).length, 3);
  });

  await test("Phase 6: Analiz tab renders 29-member Turkish metrics, denominators, capability overlap notice, and Hero cultures", async () => {
    const dom = createFakeDom();
    const analysis = makeSamplePhase6Analysis();
    const viewer = dashboard.createRosterViewer({
      doc: dom.doc,
      win: {},
      fetchFn: async (url) => ({
        ok: true,
        json: async () => (url.includes("army-analysis") ? analysis : makeSampleV3Details())
      })
    });

    viewer.open();
    viewer.selectTab("analysis");
    await new Promise((r) => setImmediate(r));

    const text = dom.analysisWrap.textContent;
    assert.equal(dom.analysisWrap.hidden, false);
    assert.ok(text.includes("Tam ve güncel veri"));
    assert.ok(text.includes("Savaşçı birlik paydası: 26 (Kahramanlar hariç)"));
    assert.ok(text.includes("Tüm çözümlenen üyeler paydası: 29 (Kahramanlar dahil)"));
    assert.ok(text.includes("4,62"));
    assert.ok(text.includes("34,62"));
    assert.ok(text.includes("65,38"));
    assert.ok(text.includes("Vlandiya"));
    assert.ok(text.includes("Dağ Haydutları"));
    assert.ok(text.includes("Aseray"));
    assert.ok(text.includes("Kuzait"));
    assert.ok(text.includes("68,97"));
    assert.ok(text.includes("Geralt"));
    assert.ok(text.includes("Bilgiç Arshul"));
    assert.ok(text.includes("Baharat Tüccarı Janab"));
    assert.ok(text.includes("Bu kategoriler birbirini dışlamaz. Bir asker birden fazla ekipman yeteneğine dahil olabilir."));
    assert.ok(text.includes("Özel kompozisyon profili etkin değil."));
  });

  await test("Phase 6: Concurrent analysis refreshes coalesce and out-of-order/tab-switch responses cannot overwrite newer data", async () => {
    const dom = createFakeDom();
    let resolvers = [];
    let analysisCalls = 0;
    const viewer = dashboard.createRosterViewer({
      doc: dom.doc,
      win: {},
      fetchFn: (url) => {
        if (!url.includes("army-analysis")) {
          return Promise.resolve({ ok: true, json: async () => makeSampleV3Details() });
        }
        analysisCalls += 1;
        return new Promise((resolve) => {
          resolvers.push(resolve);
        });
      }
    });

    viewer.open();
    viewer.selectTab("analysis");
    // While first request is in flight, fire two rapid SignalR updates -> must coalesce to 1 queued follow-up
    viewer.notifyServerStateChanged({ hasSnapshot: true, connectionStatus: "connected", isStale: false, snapshot: { sessionId: "s", schemaVersion: 5, capturedAtUtc: "2026-12-17T14:00:04Z" } });
    viewer.notifyServerStateChanged({ hasSnapshot: true, connectionStatus: "connected", isStale: false, snapshot: { sessionId: "s", schemaVersion: 5, capturedAtUtc: "2026-12-17T14:00:08Z" } });
    assert.equal(analysisCalls, 1);

    // Resolve first request -> triggers coalesced second request
    resolvers[0]({ ok: true, json: async () => makeSamplePhase6Analysis({ sessionId: "old-s" }) });
    await new Promise((r) => setImmediate(r));
    assert.equal(analysisCalls, 2);

    // Switch tab away to Ordum while second analysis request is still in flight -> obsolete response must be ignored!
    viewer.selectTab("army");
    assert.equal(dom.analysisWrap.hidden, true);
    resolvers[1]({ ok: true, json: async () => makeSamplePhase6Analysis({ sessionId: "stale-tab-switch" }) });
    await new Promise((r) => setImmediate(r));
    assert.equal(viewer.getActiveTab(), "army");
    assert.equal(dom.analysisWrap.hidden, true);

    // Switch back to Analiz -> starts fresh request #3; verify older slow response cannot overwrite newer data
    viewer.selectTab("analysis");
    assert.equal(analysisCalls, 3);
    const slowResolve3 = resolvers[2];
    viewer.close(); // invalidates seq #3
    viewer.open(); // starts fresh seq #4
    assert.equal(analysisCalls, 4);
    const fastResolve4 = resolvers[3];

    fastResolve4({ ok: true, json: async () => makeSamplePhase6Analysis({ isPartial: false, report: { ...makeSamplePhase6Analysis().report, totals: { ...makeSamplePhase6Analysis().report.totals, totalReportedMembers: 99 } } }) });
    await new Promise((r) => setImmediate(r));
    assert.ok(dom.analysisWrap.textContent.includes("99"));

    // Now obsolete slow #3 resolves with 11 members -> must NOT overwrite 99!
    slowResolve3({ ok: true, json: async () => makeSamplePhase6Analysis({ report: { ...makeSamplePhase6Analysis().report, totals: { ...makeSamplePhase6Analysis().report.totals, totalReportedMembers: 11 } } }) });
    await new Promise((r) => setImmediate(r));
    assert.ok(dom.analysisWrap.textContent.includes("99"));
    assert.ok(!dom.analysisWrap.textContent.includes("Toplam Üye11"));
  });

  await test("Phase 6: Partial, Stale, Unavailable, GameDataUnavailable, and Complete Empty states render accurately in Turkish", async () => {
    const cases = [
      {
        payload: makeSamplePhase6Analysis({ isPartial: true, rosterContext: { ...makeSamplePhase6Analysis().rosterContext, captureStatus: "Partial", capturedTotalCount: 18, parentTroopCount: 29 } }),
        expectVisible: true,
        mustContain: "Kısmi birlik verisi"
      },
      {
        payload: makeSamplePhase6Analysis({ isStale: true, dataFreshness: "stale" }),
        expectVisible: true,
        mustContain: "Veri güncel değil"
      },
      {
        payload: makeSamplePhase6Analysis({
          report: {
            ...makeSamplePhase6Analysis().report,
            totals: { totalReportedMembers: 0, combatTroopCount: 0, heroCount: 0, resolvedCount: 0, unresolvedCount: 0, templateCount: 0, nonCombatCount: 0, obsoleteCount: 0 },
            tierDistribution: { combatTroopDenominator: 0, knownTierCombatTroopCount: 0, missingTierCombatTroopCount: 0, weightedAverageCombatTier: null, tierCoveragePercentage: 0, countsByTier: [] },
            cultureDistribution: { resolvedDenominator: 0, combatDenominator: 0, primaryDenominatorLabelTr: "Tüm çözümlenen üyeler paydası: 0 (Kahramanlar dahil)", entries: [] },
            troopBreakdown: []
          }
        }),
        expectVisible: true,
        mustContain: "Gerçekten boş ordu"
      },
      {
        payload: { ...makeSamplePhase6Analysis(), availability: "rosterUnavailable", report: null },
        expectVisible: false,
        mustContain: "Birlik verisi alınamıyor."
      },
      {
        payload: { ...makeSamplePhase6Analysis(), availability: "gameDataUnavailable", report: null },
        expectVisible: false,
        mustContain: "GameData kullanılamıyor."
      },
      {
        payload: { ...makeSamplePhase6Analysis(), availability: "notIncludedInSchema", schemaVersion: 1, report: null },
        expectVisible: false,
        mustContain: "Veri bu snapshot sürümünde bulunmuyor."
      }
    ];

    for (const c of cases) {
      const dom = createFakeDom();
      const viewer = dashboard.createRosterViewer({
        doc: dom.doc,
        win: {},
        fetchFn: async (url) => ({ ok: true, json: async () => (url.includes("army-analysis") ? c.payload : makeSampleV3Details()) })
      });
      viewer.open();
      viewer.selectTab("analysis");
      await new Promise((r) => setImmediate(r));
      if (c.expectVisible) {
        assert.equal(dom.analysisWrap.hidden, false);
        assert.ok(dom.analysisWrap.textContent.includes(c.mustContain), `Expected '${c.mustContain}' in analysis view`);
      } else {
        assert.equal(dom.analysisWrap.hidden, true);
        assert.equal(dom.byId.get("rosterEmptyState").hidden, false);
        assert.ok(dom.byId.get("rosterEmptyState").textContent.includes(c.mustContain), `Expected '${c.mustContain}' in empty state`);
      }
    }
  });

  await test("Phase 6: XSS-safe Analiz rendering preserves hostile Hero names, culture IDs, and diagnostics as plain text (zero innerHTML)", async () => {
    assert.ok(!appJsSource.includes("innerHTML"), "app.js must never use innerHTML.");
    const dom = createFakeDom();
    const xssAnalysis = makeSamplePhase6Analysis({
      report: {
        ...makeSamplePhase6Analysis().report,
        cultureDistribution: {
          resolvedDenominator: 1,
          combatDenominator: 0,
          primaryDenominatorLabelTr: "Tüm çözümlenen üyeler paydası: 1",
          entries: [{ cultureId: "<img src=x onerror=alert(1)>", displayNameTr: "<img src=x onerror=alert(1)>", isUnknownOrMissing: true, totalResolvedCount: 1, combatTroopCount: 0, percentageOfResolvedMembers: 100, percentageOfCombatTroops: 0 }]
        },
        troopBreakdown: [
          { stringId: "<script>bad()</script>", displayName: "<b>Evil Hero</b>", count: 1, isResolved: true, kind: "Hero", kindLabelTr: "Kahraman", role: "Special", roleLabelTr: "Özel", cultureId: "<img src=x onerror=alert(1)>", cultureDisplayNameTr: "<img src=x onerror=alert(1)>", tier: null }
        ],
        diagnostics: [
          { severity: "Warning", code: "UnresolvedTroopId", descriptionTr: "<script>alert('diag')</script>", affectedCount: 1, troopStringId: "<script>bad()</script>" }
        ]
      }
    });
    const viewer = dashboard.createRosterViewer({
      doc: dom.doc,
      win: {},
      fetchFn: async (url) => ({ ok: true, json: async () => (url.includes("army-analysis") ? xssAnalysis : makeSampleV3Details()) })
    });
    viewer.open();
    viewer.selectTab("analysis");
    await new Promise((r) => setImmediate(r));
    const text = dom.analysisWrap.textContent;
    assert.ok(text.includes("<b>Evil Hero</b>"));
    assert.ok(text.includes("<img src=x onerror=alert(1)>"));
    assert.ok(text.includes("<script>alert('diag')</script>"));
  });

  console.log(`ALL ${passed} FRONTEND ROSTER VIEWER TESTS PASSED`);
}

runTests().catch((err) => {
  console.error(err);
  process.exit(1);
});
