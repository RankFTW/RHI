#!/usr/bin/env python3
"""Generate website/download/index.html from RenoDXCommander/RHI_PatchNotes.md.

Zero external dependencies (Python 3 standard library only) so it runs identically
locally and inside .github/workflows/pages.yml.
"""

from __future__ import annotations

import html
import re
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent
PATCH_NOTES_MD = REPO_ROOT / "RenoDXCommander" / "RHI_PatchNotes.md"
CSPROJ_PATH = REPO_ROOT / "RenoDXCommander" / "RenoDXCommander.csproj"
OUT_DIR = REPO_ROOT / "website" / "download"
OUT_HTML = OUT_DIR / "index.html"

GITHUB_REPO = "https://github.com/RankFTW/RHI"
GITHUB_BETA_REPO = "https://github.com/RankFTW/rhi-beta"


def version_slug(title: str, seen: dict[str, int]) -> str:
    plain = re.sub(r"[^a-zA-Z0-9]+", "-", title.strip().lower()).strip("-")
    if not plain:
        plain = "release"
    count = seen.get(plain, 0)
    seen[plain] = count + 1
    return plain if count == 0 else f"{plain}-{count}"


def render_inline_emphasis(text: str) -> str:
    out = html.escape(text)
    out = re.sub(r"\*\*(.+?)\*\*", r"<strong>\1</strong>", out)
    out = re.sub(r"~~(.+?)~~", r"<del>\1</del>", out)
    out = re.sub(r"(?<!\*)\*([^*]+?)\*(?!\*)", r"<em>\1</em>", out)
    return out


def render_inline(text: str) -> str:
    placeholders: list[str] = []

    def stash(frag: str) -> str:
        idx = len(placeholders)
        placeholders.append(frag)
        return f"\x00PH{idx}\x00"

    text = re.sub(r"`([^`]+)`", lambda m: stash(f"<code>{html.escape(m.group(1))}</code>"), text)

    def repl_link(m: re.Match[str]) -> str:
        label = render_inline_emphasis(m.group(1))
        href = m.group(2).strip()
        extra = ' target="_blank" rel="noopener"' if href.startswith(("http://", "https://")) else ""
        return stash(f'<a href="{html.escape(href, quote=True)}"{extra}>{label}</a>')

    text = re.sub(r"\[([^\]]+)\]\(([^)]+)\)", repl_link, text)
    out = render_inline_emphasis(text)
    for idx, frag in enumerate(placeholders):
        out = out.replace(f"\x00PH{idx}\x00", frag)
    return out


def category_class(heading: str) -> str:
    low = heading.lower()
    if "announcement" in low or "spotlight" in low:
        return "cat-announcement"
    if low.startswith("new"):
        return "cat-new"
    if "change" in low or "improv" in low:
        return "cat-changes"
    if "fix" in low or "bug" in low:
        return "cat-fixes"
    if "manifest" in low:
        return "cat-manifest"
    return ""


def parse_list(lines: list[str], start: int) -> tuple[str, int]:
    first = re.match(r"^(\s*)([-*+]|\d+\.)\s+(.*)$", lines[start])
    assert first is not None
    base_indent = len(first.group(1))
    ordered = first.group(2).endswith(".")
    tag = "ol" if ordered else "ul"
    items: list[str] = []
    i = start
    n = len(lines)

    while i < n:
        line = lines[i]
        if not line.strip():
            j = i + 1
            while j < n and not lines[j].strip():
                j += 1
            if j < n:
                nm = re.match(r"^(\s*)([-*+]|\d+\.)\s+", lines[j])
                if nm and len(nm.group(1)) >= base_indent:
                    i = j
                    continue
            break

        m = re.match(r"^(\s*)([-*+]|\d+\.)\s+(.*)$", line)
        if not m:
            if items and len(line) - len(line.lstrip(" ")) > base_indent:
                items[-1] += " " + render_inline(line.strip())
                i += 1
                continue
            break

        indent = len(m.group(1))
        is_ord = m.group(2).endswith(".")
        if indent < base_indent:
            break
        if indent > base_indent:
            sub_html, i = parse_list(lines, i)
            if items:
                items[-1] += "\n" + sub_html
            else:
                items.append(sub_html)
            continue
        if is_ord != ordered:
            break

        items.append(render_inline(m.group(3).strip()))
        i += 1

    lis = "".join(f"<li>{item}</li>" for item in items)
    return f"<{tag}>{lis}</{tag}>", i


def render_section_body(lines: list[str]) -> tuple[str, int]:
    """Render markdown lines inside a single release section and count bullet highlights."""
    out: list[str] = []
    bullet_count = 0
    i = 0
    n = len(lines)

    while i < n:
        line = lines[i]
        stripped = line.strip()
        if not stripped or re.fullmatch(r"-{3,}|\*{3,}|_{3,}", stripped):
            i += 1
            continue

        if stripped.startswith("```"):
            code_lines: list[str] = []
            i += 1
            while i < n and not lines[i].strip().startswith("```"):
                code_lines.append(lines[i])
                i += 1
            if i < n:
                i += 1
            out.append(f"<pre><code>{html.escape(chr(10).join(code_lines))}</code></pre>")
            continue

        hm = re.match(r"^(#{3,4})\s+(.*)$", line)
        if hm:
            lvl = len(hm.group(1))
            raw = hm.group(2).strip()
            if lvl == 3:
                cls = category_class(raw)
                cls_attr = f' class="{cls}"' if cls else ""
                out.append(f"<h3{cls_attr}>{render_inline(raw)}</h3>")
            else:
                out.append(f"<h4>{render_inline(raw)}</h4>")
            i += 1
            continue

        if re.match(r"^\s*([-*+]|\d+\.)\s+", line):
            list_html, next_i = parse_list(lines, i)
            bullet_count += list_html.count("<li>")
            out.append(list_html)
            i = next_i
            continue

        # Paragraph
        para: list[str] = []
        while i < n:
            cur = lines[i]
            s = cur.strip()
            if not s or re.match(r"^#{2,4}\s+", cur) or re.match(r"^\s*([-*+]|\d+\.)\s+", cur) or s.startswith("```"):
                break
            para.append(s)
            i += 1
        out.append(f"<p>{render_inline(' '.join(para))}</p>")

    return "\n".join(out), bullet_count


def parse_patch_notes(md_text: str) -> list[dict]:
    lines = md_text.replace("\r\n", "\n").split("\n")
    sections: list[dict] = []
    seen_slugs: dict[str, int] = {}
    current_title: str | None = None
    current_lines: list[str] = []

    def flush() -> None:
        if current_title is None:
            return
        body_html, count = render_section_body(current_lines)
        is_beta = "beta" in current_title.lower()
        ver_match = re.search(r"v?(\d+(?:\.\d+)+)", current_title)
        ver_num = ver_match.group(1) if ver_match else ""
        sections.append({
            "title": current_title,
            "slug": version_slug(current_title, seen_slugs),
            "is_beta": is_beta,
            "ver_num": ver_num,
            "body_html": body_html,
            "item_count": count,
        })

    for line in lines:
        m = re.match(r"^##\s+(.+?)\s*$", line)
        if m:
            flush()
            current_title = m.group(1).strip()
            current_lines = []
        elif current_title is not None:
            current_lines.append(line)
    flush()
    return sections


def read_csproj_version() -> tuple[str, str]:
    if not CSPROJ_PATH.exists():
        return "", ""
    txt = CSPROJ_PATH.read_text(encoding="utf-8")
    vm = re.search(r"<AssemblyVersion>([^<]+)</AssemblyVersion>", txt)
    bm = re.search(r"<RhiBeta>([^<]*)</RhiBeta>", txt)
    return (vm.group(1).strip() if vm else ""), (bm.group(1).strip() if bm else "")


def build() -> None:
    md_text = PATCH_NOTES_MD.read_text(encoding="utf-8")
    sections = parse_patch_notes(md_text)
    if not sections:
        raise RuntimeError(f"No release sections found in {PATCH_NOTES_MD}")

    asm_ver, beta_num = read_csproj_version()

    latest_stable = next((s for s in sections if not s["is_beta"]), sections[0])
    latest_beta = next((s for s in sections if s["is_beta"]), None)

    stable_label = latest_stable["title"]
    if latest_beta:
        beta_label = latest_beta["title"]
    elif asm_ver and beta_num:
        beta_label = f"v{asm_ver} Beta {beta_num}"
    else:
        beta_label = "Latest Beta"

    # Build sidebar nav items and release cards
    nav_rows: list[str] = []
    card_blocks: list[str] = []

    for idx, sec in enumerate(sections):
        is_latest_stable = sec is latest_stable
        is_latest_beta = sec is latest_beta
        is_open = is_latest_stable or (is_latest_beta and idx == 0)
        channel = "beta" if sec["is_beta"] else "stable"

        badge_html = ""
        if is_latest_stable:
            badge_html = '<span class="badge badge-latest">Latest</span>'
        elif sec["is_beta"]:
            badge_html = '<span class="badge badge-beta">Beta</span>'

        active_cls = " is-active" if is_latest_stable else ""
        nav_rows.append(
            f'<a class="ver-nav-item{active_cls}" href="#{sec["slug"]}" data-channel="{channel}">'
            f'<span>{html.escape(sec["title"])}</span>{badge_html}</a>'
        )

        # Link to the GitHub release page for this tag
        if sec["is_beta"]:
            gh_href = f"{GITHUB_BETA_REPO}/releases"
            gh_label = "Beta Releases ↗"
        elif sec["ver_num"]:
            gh_href = f"{GITHUB_REPO}/releases/tag/v{sec['ver_num']}"
            gh_label = "GitHub Release ↗"
        else:
            gh_href = f"{GITHUB_REPO}/releases"
            gh_label = "Releases ↗"

        card_cls = "release-card"
        if is_latest_stable:
            card_cls += " is-latest"
        if is_open:
            card_cls += " is-open"

        summary = f'{sec["item_count"]} change{"s" if sec["item_count"] != 1 else ""}' if sec["item_count"] else ""
        summary_html = f'<span class="release-summary">{summary}</span>' if summary else ""

        card_blocks.append(f"""      <section class="{card_cls}" id="{sec['slug']}" data-channel="{channel}">
        <div class="release-head">
          <button class="release-toggle" type="button" aria-expanded="{'true' if is_open else 'false'}">
            <span class="release-chevron" aria-hidden="true">&#9656;</span>
            <span class="release-title">{html.escape(sec['title'])}</span>
            {badge_html}
            {summary_html}
          </button>
          <div class="release-head-right">
            <a class="release-gh-link" href="{html.escape(gh_href, quote=True)}" target="_blank" rel="noopener">{gh_label}</a>
          </div>
        </div>
        <div class="release-body">
{sec['body_html']}
        </div>
      </section>""")

    OUT_DIR.mkdir(parents=True, exist_ok=True)
    page = f"""<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>Download RHI — Latest Release &amp; Patch Notes</title>
<meta name="description" content="Download the latest RHI (ReShade HDR Installer) for Windows 10 &amp; 11, browse the Beta channel, and search full patch notes across every release.">
<meta name="theme-color" content="#0b0f17">
<meta property="og:title" content="Download RHI — Latest Release &amp; Patch Notes">
<meta property="og:description" content="Download the latest RHI installer for Windows and browse complete version history and patch notes.">
<meta property="og:image" content="https://rankftw.github.io/RHI/assets/og-image.png?v=2">
<meta property="og:type" content="website">
<meta name="twitter:card" content="summary_large_image">
<link rel="icon" type="image/png" sizes="64x64" href="../assets/favicon.png">
<link rel="icon" href="../assets/favicon.ico">
<link rel="stylesheet" href="../styles.css">
<link rel="stylesheet" href="download.css">
</head>
<body>
<a class="skip" href="#download-main">Skip to downloads</a>

<header class="nav">
  <div class="wrap nav-row dl-nav-row">
    <a class="brand" href="../" aria-label="RHI home">
      <img src="../assets/icon.png" alt="" width="32" height="32">
      <span>RHI</span>
      <span class="brand-sub">Download &amp; Patch Notes</span>
    </a>
    <nav class="nav-links" aria-label="Site navigation">
      <a href="../">Home</a>
      <a href="../#features">Features</a>
      <a href="../guide/">Detailed Guide</a>
      <a href="./" class="is-active">Download</a>
      <a href="{GITHUB_REPO}" target="_blank" rel="noopener">GitHub</a>
      <a href="https://discord.gg/ultraplace" target="_blank" rel="noopener">Discord</a>
    </nav>
    <div class="dl-nav-right">
      <button class="sidebar-toggle" id="sidebar-toggle" type="button" aria-expanded="false" aria-controls="dl-sidebar">Versions</button>
      <a class="btn btn-small" href="{GITHUB_REPO}/releases/latest" target="_blank" rel="noopener">Latest Setup</a>
    </div>
  </div>
</header>

<div class="sidebar-backdrop" id="sidebar-backdrop"></div>

<div class="dl-shell">
  <aside class="dl-sidebar" id="dl-sidebar" aria-label="Version history">
    <div class="sidebar-top">
      <div class="search-box">
        <input id="dl-search" type="search" placeholder="Search patch notes..." autocomplete="off" aria-label="Search patch notes">
        <span class="search-kbd" aria-hidden="true">/</span>
        <button class="search-clear" id="search-clear" type="button" aria-label="Clear search">&times;</button>
      </div>
      <div class="filter-pills" role="group" aria-label="Filter by channel">
        <button class="filter-pill is-active" type="button" data-channel="all">All</button>
        <button class="filter-pill" type="button" data-channel="stable">Stable</button>
        <button class="filter-pill" type="button" data-channel="beta">Beta</button>
      </div>
      <div class="search-meta" id="search-meta" aria-live="polite"></div>
    </div>
    <nav class="version-list" id="version-list" aria-label="Releases">
{chr(10).join("      " + r for r in nav_rows)}
    </nav>
  </aside>

  <main class="dl-main" id="download-main">
    <header class="dl-hero">
      <div class="eyebrow">
        <span class="dot" aria-hidden="true"></span>
        <span>Free &amp; Open Source · Windows 10 &amp; 11 (x64) · .NET 10</span>
      </div>
      <h1>Download RHI</h1>
      <p class="dl-hero-sub">
        Grab the latest Windows installer or opt into the Beta channel for early features.
        Browse every release's full changelog below.
      </p>

      <div class="dl-cards">
        <article class="dl-card dl-card-primary" id="stable">
          <div class="dl-card-head">
            <span class="dl-card-label">Recommended · Stable Channel</span>
            <span class="badge badge-latest">Latest</span>
          </div>
          <h2 class="dl-card-version" id="stable-version">{html.escape(stable_label)}</h2>
          <div class="dl-card-meta" id="stable-meta">
            <span>Windows 10/11 (x64)</span>
            <span>.NET 10 Desktop Runtime</span>
            <span>Installer or Portable</span>
          </div>
          <p class="dl-card-desc">
            Tested release with automatic updates, clean sentinel backups, and all 8 storefronts.
          </p>
          <div class="dl-card-actions">
            <a class="btn" id="stable-download-btn" href="{GITHUB_REPO}/releases/latest" target="_blank" rel="noopener">Download RHI-Setup.exe</a>
            <a class="btn btn-ghost" id="stable-gh-link" href="{GITHUB_REPO}/releases/latest" target="_blank" rel="noopener">GitHub Release</a>
          </div>
        </article>

        <article class="dl-card dl-card-beta" id="beta">
          <div class="dl-card-head">
            <span class="dl-card-label">Early Access · Beta Channel</span>
            <span class="badge badge-beta" id="beta-badge">Beta</span>
          </div>
          <h2 class="dl-card-version" id="beta-version">{html.escape(beta_label)}</h2>
          <div class="dl-card-meta" id="beta-meta">
            <span>Preview build</span>
            <span>In-app opt-in available</span>
          </div>
          <div class="beta-older-note" id="beta-older-note" hidden></div>
          <p class="dl-card-desc">
            Try upcoming features and fixes early. You can also switch on <strong>Get beta updates</strong> under <strong>Settings &rsaquo; General</strong> inside RHI.
          </p>
          <div class="dl-card-actions">
            <a class="btn btn-beta" id="beta-download-btn" href="{GITHUB_BETA_REPO}/releases/latest" target="_blank" rel="noopener">Download Beta Installer</a>
            <a class="btn btn-ghost" id="beta-gh-link" href="{GITHUB_BETA_REPO}/releases" target="_blank" rel="noopener">All Betas</a>
          </div>
        </article>
      </div>

      <div class="setup-strip" aria-label="Quick setup tips">
        <div class="setup-item">
          <span class="setup-num">1</span>
          <div>
            <strong>Run RHI-Setup.exe</strong>
            Checks for .NET 10 automatically. Choose AppData or self-contained Portable mode on first launch.
          </div>
        </div>
        <div class="setup-item">
          <span class="setup-num">2</span>
          <div>
            <strong>Add a free GitHub token</strong>
            Create a <a href="https://github.com/settings/tokens" target="_blank" rel="noopener">classic token</a> (no boxes ticked) and paste it in <em>Settings &rsaquo; Accounts &amp; Data</em> for 5,000 req/hr.
          </div>
        </div>
        <div class="setup-item">
          <span class="setup-num">3</span>
          <div>
            <strong>Need a walkthrough?</strong>
            Read the full <a href="../guide/">Detailed Guide</a> or jump into <a href="https://discord.gg/ultraplace" target="_blank" rel="noopener">Discord</a> for help.
          </div>
        </div>
      </div>
    </header>

    <div class="notes-toolbar">
      <h2>Patch Notes</h2>
      <div class="notes-toolbar-right">
        <span class="notes-count" id="notes-count">{len(sections)} of {len(sections)} versions</span>
        <button class="btn btn-ghost btn-small" id="toggle-all-btn" type="button">Expand all</button>
      </div>
    </div>

    <div class="empty-search" id="empty-search">
      No patch notes matched your search. Try a different keyword or switch back to <strong>All</strong>.
    </div>

    <div class="releases-list" id="releases-list">
{chr(10).join(card_blocks)}
    </div>

    <footer class="dl-footer">
      <span>Generated automatically from <a href="{GITHUB_REPO}/blob/main/RenoDXCommander/RHI_PatchNotes.md" target="_blank" rel="noopener">RHI_PatchNotes.md</a>.</span>
      <span><a href="../">Home</a> · <a href="../guide/">Detailed Guide</a> · <a href="https://discord.gg/ultraplace" target="_blank" rel="noopener">Discord</a> · <a href="{GITHUB_REPO}" target="_blank" rel="noopener">GitHub</a></span>
    </footer>
  </main>
</div>

<button class="back-to-top" id="back-to-top" type="button" aria-label="Back to top">&uarr; Top</button>

<script src="download.js"></script>
</body>
</html>
"""
    OUT_HTML.write_text(page, encoding="utf-8", newline="\n")
    print(f"Built {OUT_HTML} ({len(page):,} bytes, {len(sections)} releases, latest stable={stable_label})")


if __name__ == "__main__":
    build()
