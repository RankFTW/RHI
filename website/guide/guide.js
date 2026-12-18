(() => {
  const sidebar = document.getElementById("guide-sidebar");
  const backdrop = document.getElementById("sidebar-backdrop");
  const toggleBtn = document.getElementById("sidebar-toggle");
  const searchInput = document.getElementById("guide-search");
  const searchBox = searchInput?.closest(".search-box");
  const searchClear = document.getElementById("search-clear");
  const searchMeta = document.getElementById("search-meta");
  const searchResults = document.getElementById("search-results");
  const tocScroll = document.getElementById("toc-scroll");
  const toast = document.getElementById("copy-toast");
  const backToTop = document.getElementById("back-to-top");
  const lightbox = document.getElementById("lightbox");
  const lightboxImg = lightbox?.querySelector("img");

  // ── Mobile sidebar drawer ──
  function setSidebarOpen(open) {
    if (!sidebar || !backdrop) return;
    sidebar.classList.toggle("is-open", open);
    backdrop.classList.toggle("is-open", open);
    if (toggleBtn) toggleBtn.setAttribute("aria-expanded", String(open));
  }
  toggleBtn?.addEventListener("click", () => {
    setSidebarOpen(!sidebar.classList.contains("is-open"));
  });
  backdrop?.addEventListener("click", () => setSidebarOpen(false));

  // ── Collapsible TOC parts ──
  document.querySelectorAll(".toc-chevron").forEach((btn) => {
    btn.addEventListener("click", () => {
      const part = btn.closest(".toc-part");
      if (!part) return;
      const open = part.classList.toggle("is-open");
      btn.setAttribute("aria-expanded", String(open));
    });
  });

  // Close mobile drawer when clicking a TOC or search link
  sidebar?.addEventListener("click", (e) => {
    const a = e.target.closest("a[href^='#']");
    if (a && window.innerWidth <= 980) setSidebarOpen(false);
  });

  // ── Scroll spy ──
  const tocLinks = Array.from(document.querySelectorAll("#toc-scroll a[href^='#']"));
  const linkById = new Map();
  tocLinks.forEach((a) => {
    const id = a.getAttribute("href").slice(1);
    if (id && !linkById.has(id)) linkById.set(id, a);
  });

  const observedHeadings = Array.from(
    document.querySelectorAll(".guide-body h1[id], .guide-body h2[id]")
  );

  let activeLink = null;
  function setActive(id) {
    const next = linkById.get(id);
    if (!next || next === activeLink) return;
    if (activeLink) activeLink.classList.remove("is-active");
    next.classList.add("is-active");
    activeLink = next;

    const part = next.closest(".toc-part");
    if (part && !part.classList.contains("is-open")) {
      part.classList.add("is-open");
      const chev = part.querySelector(".toc-chevron");
      if (chev) chev.setAttribute("aria-expanded", "true");
    }
  }

  if (observedHeadings.length > 0 && "IntersectionObserver" in window) {
    const visible = new Set();
    const observer = new IntersectionObserver(
      (entries) => {
        entries.forEach((entry) => {
          if (entry.isIntersecting) visible.add(entry.target);
          else visible.delete(entry.target);
        });
        if (visible.size > 0) {
          const topMost = observedHeadings.find((h) => visible.has(h));
          if (topMost) setActive(topMost.id);
        }
      },
      { rootMargin: "-76px 0px -70% 0px", threshold: 0 }
    );
    observedHeadings.forEach((h) => observer.observe(h));
  }

  // Open Part 1 by default (or the part matching location.hash)
  function openPartForHash() {
    const id = decodeURIComponent((location.hash || "").replace(/^#/, ""));
    const targetLink = id ? linkById.get(id) : null;
    if (targetLink) {
      setActive(id);
    } else {
      const firstPart = document.querySelector(".toc-part");
      if (firstPart) {
        firstPart.classList.add("is-open");
        const chev = firstPart.querySelector(".toc-chevron");
        if (chev) chev.setAttribute("aria-expanded", "true");
      }
    }
  }
  openPartForHash();
  window.addEventListener("hashchange", openPartForHash);

  // ── Build client-side search index from DOM sections ──
  const sections = [];
  const allHeadings = Array.from(
    document.querySelectorAll(".guide-body h1[id], .guide-body h2[id], .guide-body h3[id]")
  );
  let currentPartTitle = "Overview";
  allHeadings.forEach((h, idx) => {
    const title = h.dataset.title || h.textContent.replace(/#$/, "").trim();
    if (h.tagName === "H1") currentPartTitle = title;
    const chunks = [];
    let el = h.nextElementSibling;
    const nextH = allHeadings[idx + 1];
    while (el && el !== nextH) {
      chunks.push(el.textContent || "");
      el = el.nextElementSibling;
    }
    const body = chunks.join(" ").replace(/\s+/g, " ").trim();
    sections.push({
      id: h.id,
      part: currentPartTitle,
      title,
      titleLower: title.toLowerCase(),
      body,
      bodyLower: body.toLowerCase(),
      level: h.tagName,
    });
  });

  function escapeHtml(s) {
    return s.replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
  }

  function highlight(text, terms) {
    let out = escapeHtml(text);
    terms.forEach((t) => {
      if (!t) return;
      const re = new RegExp(`(${t.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")})`, "gi");
      out = out.replace(re, "<mark>$1</mark>");
    });
    return out;
  }

  function runSearch(raw) {
    const q = raw.trim().toLowerCase();
    searchBox?.classList.toggle("has-query", q.length > 0);
    if (!q) {
      searchResults.classList.remove("is-open");
      tocScroll.classList.remove("is-hidden");
      searchMeta.textContent = "";
      searchResults.innerHTML = "";
      return;
    }

    const terms = q.split(/\s+/).filter(Boolean);
    const hits = [];
    for (const sec of sections) {
      const hay = sec.titleLower + " " + sec.bodyLower;
      if (!terms.every((t) => hay.includes(t))) continue;
      let score = 0;
      if (sec.titleLower === q) score += 100;
      else if (sec.titleLower.includes(q)) score += 60;
      else if (terms.every((t) => sec.titleLower.includes(t))) score += 40;
      else score += 10;
      if (sec.level === "H2") score += 4;
      hits.push({ sec, score });
    }
    hits.sort((a, b) => b.score - a.score);

    tocScroll.classList.add("is-hidden");
    searchResults.classList.add("is-open");

    if (hits.length === 0) {
      searchMeta.textContent = "No matching sections";
      searchResults.innerHTML = "";
      return;
    }

    const shown = hits.slice(0, 40);
    searchMeta.textContent = hits.length === 1 ? "1 matching section" : `${hits.length} matching sections`;
    searchResults.innerHTML = shown
      .map(({ sec }) => {
        let snippet = sec.body.slice(0, 150);
        const pos = sec.bodyLower.indexOf(terms[0]);
        if (pos > 40) {
          const start = Math.max(0, pos - 40);
          snippet = "…" + sec.body.slice(start, start + 150);
        }
        if (sec.body.length > 150) snippet += "…";
        return `
          <a class="search-hit" href="#${encodeURIComponent(sec.id)}">
            <div class="search-hit-part">${escapeHtml(sec.part)}</div>
            <div class="search-hit-title">${highlight(sec.title, terms)}</div>
            ${snippet ? `<div class="search-hit-snippet">${highlight(snippet, terms)}</div>` : ""}
          </a>`;
      })
      .join("");
  }

  searchInput?.addEventListener("input", () => runSearch(searchInput.value));
  searchClear?.addEventListener("click", () => {
    searchInput.value = "";
    runSearch("");
    searchInput.focus();
  });

  // "/" keyboard shortcut focuses search; Escape clears or closes drawer
  document.addEventListener("keydown", (e) => {
    if (e.key === "/" && document.activeElement !== searchInput && !e.ctrlKey && !e.metaKey && !e.altKey) {
      const tag = document.activeElement?.tagName;
      if (tag !== "INPUT" && tag !== "TEXTAREA") {
        e.preventDefault();
        if (window.innerWidth <= 980) setSidebarOpen(true);
        searchInput?.focus();
      }
    } else if (e.key === "Escape") {
      if (lightbox?.classList.contains("is-open")) {
        lightbox.classList.remove("is-open");
      } else if (document.activeElement === searchInput && searchInput.value) {
        searchInput.value = "";
        runSearch("");
      } else if (sidebar?.classList.contains("is-open")) {
        setSidebarOpen(false);
      }
    }
  });

  // ── Toast helper ──
  let toastTimer = null;
  function showToast(msg) {
    if (!toast) return;
    toast.textContent = msg;
    toast.classList.add("is-shown");
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => toast.classList.remove("is-shown"), 1800);
  }

  // ── Heading anchor copy ──
  document.querySelectorAll(".heading-anchor").forEach((a) => {
    a.addEventListener("click", (e) => {
      e.preventDefault();
      const href = a.getAttribute("href");
      if (!href) return;
      history.replaceState(null, "", href);
      const url = location.href;
      navigator.clipboard?.writeText(url).then(() => showToast("Section link copied"));
      const target = document.getElementById(href.slice(1));
      target?.scrollIntoView({ behavior: "smooth" });
    });
  });

  // ── Code copy buttons ──
  document.querySelectorAll(".code-copy").forEach((btn) => {
    btn.addEventListener("click", () => {
      const code = btn.closest(".code-wrap")?.querySelector("pre code")?.textContent || "";
      navigator.clipboard?.writeText(code).then(() => {
        const orig = btn.textContent;
        btn.textContent = "Copied";
        setTimeout(() => { btn.textContent = orig; }, 1400);
      });
    });
  });

  // ── Image lightbox ──
  document.querySelectorAll(".guide-figure img").forEach((img) => {
    img.addEventListener("click", () => {
      if (!lightbox || !lightboxImg) return;
      lightboxImg.src = img.src;
      lightboxImg.alt = img.alt;
      lightbox.classList.add("is-open");
    });
  });
  lightbox?.addEventListener("click", () => lightbox.classList.remove("is-open"));

  // ── Back to top ──
  window.addEventListener("scroll", () => {
    backToTop?.classList.toggle("is-visible", window.scrollY > 500);
  }, { passive: true });
  backToTop?.addEventListener("click", () => {
    window.scrollTo({ top: 0, behavior: "smooth" });
  });
})();
