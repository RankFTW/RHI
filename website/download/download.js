// RHI Download & Patch Notes — live GitHub release hydration, search, channel filter, and accordion navigation.
(() => {
  const STABLE_API = "https://api.github.com/repos/RankFTW/RHI/releases/latest";
  const BETA_API = "https://api.github.com/repos/RankFTW/rhi-beta/releases/latest";
  const CACHE_TTL_MS = 10 * 60 * 1000;

  // ── Live GitHub release hydration (gracefully falls back to static HTML) ──
  async function fetchCachedRelease(url, cacheKey) {
    try {
      const cached = sessionStorage.getItem(cacheKey);
      if (cached) {
        const parsed = JSON.parse(cached);
        if (parsed && Date.now() - parsed.ts < CACHE_TTL_MS) return parsed.data;
      }
    } catch { /* ignore storage errors */ }

    const res = await fetch(url, { headers: { Accept: "application/vnd.github+json" } });
    if (!res.ok) return null;
    const data = await res.json();
    try {
      sessionStorage.setItem(cacheKey, JSON.stringify({ ts: Date.now(), data }));
    } catch { /* ignore storage errors */ }
    return data;
  }

  function formatDate(iso) {
    if (!iso) return "";
    const d = new Date(iso);
    if (Number.isNaN(d.getTime())) return "";
    return d.toLocaleDateString("en-GB", { day: "numeric", month: "short", year: "numeric" });
  }

  function formatSize(bytes) {
    if (!bytes || bytes <= 0) return "";
    return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
  }

  function pickInstallerAsset(release) {
    if (!release || !Array.isArray(release.assets)) return null;
    return (
      release.assets.find((a) => /setup.*\.exe$/i.test(a.name)) ||
      release.assets.find((a) => /\.exe$/i.test(a.name)) ||
      release.assets[0] ||
      null
    );
  }

  function parseVersion(str) {
    if (!str) return null;
    const m = String(str).match(/(\d+(?:\.\d+)+)/);
    if (!m) return null;
    return m[1].split(".").map((n) => parseInt(n, 10));
  }

  function compareVersions(a, b) {
    const len = Math.max(a.length, b.length);
    for (let i = 0; i < len; i++) {
      const av = a[i] || 0;
      const bv = b[i] || 0;
      if (av !== bv) return av - bv;
    }
    return 0;
  }

  function formatStableTag(tag) {
    const cleaned = String(tag || "").replace(/^RHI-/i, "").trim();
    if (!cleaned) return "";
    return /^v/i.test(cleaned) ? cleaned : `v${cleaned}`;
  }

  async function hydrateReleases() {
    const [stable, beta] = await Promise.all([
      fetchCachedRelease(STABLE_API, "rhi_dl_stable_v1").catch(() => null),
      fetchCachedRelease(BETA_API, "rhi_dl_beta_v1").catch(() => null),
    ]);

    let stableVerLabel = "";

    if (stable && stable.tag_name) {
      const verEl = document.getElementById("stable-version");
      const metaEl = document.getElementById("stable-meta");
      const btnEl = document.getElementById("stable-download-btn");
      const ghEl = document.getElementById("stable-gh-link");
      const asset = pickInstallerAsset(stable);

      stableVerLabel = formatStableTag(stable.tag_name);
      if (verEl && stableVerLabel) verEl.textContent = stableVerLabel;
      if (btnEl && asset && asset.browser_download_url) {
        btnEl.href = asset.browser_download_url;
        const size = formatSize(asset.size);
        btnEl.textContent = size ? `Download RHI-Setup.exe (${size})` : "Download RHI-Setup.exe";
      }
      if (ghEl && stable.html_url) ghEl.href = stable.html_url;
      if (metaEl) {
        const parts = [];
        const dt = formatDate(stable.published_at);
        if (dt) parts.push(`Released ${dt}`);
        parts.push("Windows 10/11 (x64)");
        parts.push(".NET 10 Desktop Runtime");
        metaEl.innerHTML = parts.map((p) => `<span>${p}</span>`).join("");
      }
    }

    if (beta && beta.tag_name) {
      const cardEl = document.getElementById("beta");
      const badgeEl = document.getElementById("beta-badge");
      const noteEl = document.getElementById("beta-older-note");
      const verEl = document.getElementById("beta-version");
      const metaEl = document.getElementById("beta-meta");
      const btnEl = document.getElementById("beta-download-btn");
      const ghEl = document.getElementById("beta-gh-link");
      const asset = pickInstallerAsset(beta);

      const cleanTitle = (beta.name || beta.tag_name).replace(/^RHI\s+/i, "v");
      if (verEl) verEl.textContent = cleanTitle;
      if (btnEl && asset && asset.browser_download_url) {
        btnEl.href = asset.browser_download_url;
        const size = formatSize(asset.size);
        btnEl.textContent = size ? `Download Beta (${size})` : "Download Beta Installer";
      }
      if (ghEl && beta.html_url) ghEl.href = beta.html_url;

      // RHI betas carry the same version number as the release they precede
      // (e.g. v2.9.7.4 Beta 7 < v2.9.7.4 stable), so beta <= stable means older.
      let isBetaOlder = false;
      if (stable && stable.tag_name) {
        const stableVer = parseVersion(stable.tag_name);
        const betaVer = parseVersion(beta.tag_name) || parseVersion(beta.name);
        if (stableVer && betaVer) {
          isBetaOlder = compareVersions(betaVer, stableVer) <= 0;
        } else if (stable.published_at && beta.published_at) {
          isBetaOlder = new Date(beta.published_at).getTime() <= new Date(stable.published_at).getTime();
        }
      }

      if (metaEl) {
        const parts = [];
        const dt = formatDate(beta.published_at);
        if (dt) parts.push(`Published ${dt}`);
        parts.push(isBetaOlder ? "Superseded by Stable" : "Early access build");
        metaEl.innerHTML = parts.map((p) => `<span>${p}</span>`).join("");
      }

      if (isBetaOlder) {
        cardEl?.classList.add("is-older");
        if (badgeEl) {
          badgeEl.textContent = "Older than Stable";
          badgeEl.classList.remove("badge-beta");
          badgeEl.classList.add("badge-muted");
        }
        if (noteEl) {
          const stableRef = stableVerLabel || "the current Stable release";
          noteEl.innerHTML = `<strong>No newer beta out yet.</strong> Stable (${stableRef}) already includes this beta and newer fixes — use the Stable download instead.`;
          noteEl.hidden = false;
        }
        if (btnEl) {
          btnEl.classList.remove("btn-beta");
          btnEl.classList.add("btn-ghost");
        }
      }
    }
  }

  hydrateReleases();

  // ── Accordion toggle ──
  const cards = Array.from(document.querySelectorAll(".release-card"));
  const navItems = Array.from(document.querySelectorAll(".ver-nav-item"));
  const toggleAllBtn = document.getElementById("toggle-all-btn");
  const countEl = document.getElementById("notes-count");
  const emptyEl = document.getElementById("empty-search");

  function setCardOpen(card, open) {
    card.classList.toggle("is-open", open);
    const toggle = card.querySelector(".release-toggle");
    if (toggle) toggle.setAttribute("aria-expanded", open ? "true" : "false");
  }

  cards.forEach((card) => {
    const toggle = card.querySelector(".release-toggle");
    if (!toggle) return;
    toggle.addEventListener("click", () => {
      setCardOpen(card, !card.classList.contains("is-open"));
      syncToggleAllLabel();
    });
  });

  function syncToggleAllLabel() {
    if (!toggleAllBtn) return;
    const visible = cards.filter((c) => !c.classList.contains("is-hidden"));
    const allOpen = visible.length > 0 && visible.every((c) => c.classList.contains("is-open"));
    toggleAllBtn.textContent = allOpen ? "Collapse all" : "Expand all";
  }

  if (toggleAllBtn) {
    toggleAllBtn.addEventListener("click", () => {
      const visible = cards.filter((c) => !c.classList.contains("is-hidden"));
      const allOpen = visible.length > 0 && visible.every((c) => c.classList.contains("is-open"));
      visible.forEach((c) => setCardOpen(c, !allOpen));
      syncToggleAllLabel();
    });
  }

  // ── Sidebar navigation + hash deep-linking ──
  const sidebar = document.getElementById("dl-sidebar");
  const backdrop = document.getElementById("sidebar-backdrop");
  const sidebarToggle = document.getElementById("sidebar-toggle");

  function closeSidebar() {
    sidebar?.classList.remove("is-open");
    backdrop?.classList.remove("is-open");
    sidebarToggle?.setAttribute("aria-expanded", "false");
  }

  sidebarToggle?.addEventListener("click", () => {
    const open = !sidebar.classList.contains("is-open");
    sidebar.classList.toggle("is-open", open);
    backdrop?.classList.toggle("is-open", open);
    sidebarToggle.setAttribute("aria-expanded", open ? "true" : "false");
  });
  backdrop?.addEventListener("click", closeSidebar);

  function jumpToVersion(id, updateHash) {
    const card = document.getElementById(id);
    if (!card) return;
    if (card.classList.contains("is-hidden")) {
      // Reset filters if jumping directly to a hidden version
      setChannel("all");
      if (searchInput && searchInput.value) {
        searchInput.value = "";
        applyFilters();
      }
    }
    setCardOpen(card, true);
    syncToggleAllLabel();
    navItems.forEach((a) => a.classList.toggle("is-active", a.getAttribute("href") === `#${id}`));
    card.scrollIntoView({ behavior: "smooth", block: "start" });
    if (updateHash) history.replaceState(null, "", `#${id}`);
    closeSidebar();
  }

  navItems.forEach((a) => {
    a.addEventListener("click", (e) => {
      const href = a.getAttribute("href") || "";
      if (!href.startsWith("#")) return;
      e.preventDefault();
      jumpToVersion(href.slice(1), true);
    });
  });

  if (location.hash && location.hash.length > 1) {
    const targetId = location.hash.slice(1);
    if (document.getElementById(targetId)?.classList.contains("release-card")) {
      setTimeout(() => jumpToVersion(targetId, false), 50);
    }
  }

  // ── Search & channel filter ──
  const searchInput = document.getElementById("dl-search");
  const searchBox = searchInput?.closest(".search-box");
  const searchClear = document.getElementById("search-clear");
  const searchMeta = document.getElementById("search-meta");
  const filterPills = Array.from(document.querySelectorAll(".filter-pill"));
  let activeChannel = "all";

  const cardTextIndex = new Map();
  cards.forEach((c) => {
    cardTextIndex.set(c, (c.textContent || "").toLowerCase());
  });

  function setChannel(ch) {
    activeChannel = ch;
    filterPills.forEach((p) => p.classList.toggle("is-active", p.dataset.channel === ch));
    applyFilters();
  }

  filterPills.forEach((p) => {
    p.addEventListener("click", () => setChannel(p.dataset.channel || "all"));
  });

  function applyFilters() {
    const q = (searchInput?.value || "").trim().toLowerCase();
    searchBox?.classList.toggle("has-query", q.length > 0);
    const terms = q ? q.split(/\s+/).filter(Boolean) : [];

    let shown = 0;
    cards.forEach((card) => {
      const ch = card.dataset.channel || "stable";
      const channelOk = activeChannel === "all" || ch === activeChannel;
      const text = cardTextIndex.get(card) || "";
      const queryOk = terms.length === 0 || terms.every((t) => text.includes(t));
      const match = channelOk && queryOk;

      card.classList.toggle("is-hidden", !match);
      const nav = navItems.find((a) => a.getAttribute("href") === `#${card.id}`);
      if (nav) nav.classList.toggle("is-hidden", !match);

      if (match) {
        shown++;
        if (terms.length > 0) setCardOpen(card, true);
      }
    });

    if (countEl) countEl.textContent = `${shown} of ${cards.length} versions`;
    if (searchMeta) {
      if (terms.length > 0) searchMeta.textContent = `${shown} matching version${shown === 1 ? "" : "s"}`;
      else if (activeChannel !== "all") searchMeta.textContent = `Showing ${shown} ${activeChannel} version${shown === 1 ? "" : "s"}`;
      else searchMeta.textContent = "";
    }
    if (emptyEl) emptyEl.classList.toggle("is-visible", shown === 0);
    syncToggleAllLabel();
  }

  searchInput?.addEventListener("input", applyFilters);
  searchClear?.addEventListener("click", () => {
    if (!searchInput) return;
    searchInput.value = "";
    applyFilters();
    searchInput.focus();
  });

  document.addEventListener("keydown", (e) => {
    if (e.key === "/" && document.activeElement !== searchInput && !e.ctrlKey && !e.metaKey && !e.altKey) {
      const tag = (document.activeElement?.tagName || "").toLowerCase();
      if (tag !== "input" && tag !== "textarea") {
        e.preventDefault();
        searchInput?.focus();
      }
    } else if (e.key === "Escape" && document.activeElement === searchInput && searchInput.value) {
      searchInput.value = "";
      applyFilters();
    }
  });

  // ── Back to top ──
  const topBtn = document.getElementById("back-to-top");
  window.addEventListener("scroll", () => {
    topBtn?.classList.toggle("is-visible", window.scrollY > 420);
  }, { passive: true });
  topBtn?.addEventListener("click", () => window.scrollTo({ top: 0, behavior: "smooth" }));

  syncToggleAllLabel();
})();
