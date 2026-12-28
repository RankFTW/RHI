#!/usr/bin/env python3
"""Generate website/guide/index.html from docs/DETAILED_GUIDE.md.

Zero external dependencies (Python 3 standard library only) so it runs identically
locally and inside .github/workflows/pages.yml.
"""

from __future__ import annotations

import html
import re
import shutil
from pathlib import Path

REPO_ROOT = Path(__file__).resolve().parent.parent
SRC_MD = REPO_ROOT / "docs" / "DETAILED_GUIDE.md"
DOCS_IMAGES = REPO_ROOT / "docs" / "images"
OUT_DIR = REPO_ROOT / "website" / "guide"
OUT_HTML = OUT_DIR / "index.html"
OUT_IMAGES = OUT_DIR / "images"

GITHUB_REPO = "https://github.com/RankFTW/RHI"


def github_slug(text: str, seen: dict[str, int]) -> str:
    """Match GitHub Flavored Markdown heading slug rules so existing #anchors work."""
    # Strip markdown formatting from heading text
    plain = re.sub(r"`([^`]*)`", r"\1", text)
    plain = re.sub(r"\[([^\]]+)\]\([^)]+\)", r"\1", plain)
    plain = re.sub(r"[*_~]", "", plain).strip().lower()
    # Keep letters, digits, spaces, hyphens; drop punctuation & symbols (⚙, etc.)
    cleaned = []
    for ch in plain:
        if ch.isalnum() or ch in (" ", "-"):
            cleaned.append(ch)
    slug = "".join(cleaned).replace(" ", "-")
    # Note: GitHub keeps consecutive hyphens (e.g. "DLSS / Streamline" -> "dlss--streamline")
    if not slug:
        slug = "section"
    count = seen.get(slug, 0)
    seen[slug] = count + 1
    return slug if count == 0 else f"{slug}-{count}"


def rewrite_href(href: str) -> str:
    if href.startswith(("http://", "https://", "#", "mailto:")):
        return href
    if href.startswith("../"):
        return f"{GITHUB_REPO}/blob/main/{href[3:]}"
    if href.endswith(".md") or ".md#" in href:
        return f"{GITHUB_REPO}/blob/main/docs/{href}"
    return href


def render_inline(text: str) -> str:
    """Render inline Markdown: code spans, images, links, bold, italic, strikethrough."""
    placeholders: list[str] = []

    def stash(html_frag: str) -> str:
        idx = len(placeholders)
        placeholders.append(html_frag)
        return f"\x00PH{idx}\x00"

    # 1. Inline code spans (protect contents from further parsing)
    def repl_code(m: re.Match[str]) -> str:
        return stash(f"<code>{html.escape(m.group(1))}</code>")

    text = re.sub(r"`([^`]+)`", repl_code, text)

    # 2. Inline images ![alt](src)
    def repl_img(m: re.Match[str]) -> str:
        alt = html.escape(m.group(1), quote=True)
        src = html.escape(m.group(2), quote=True)
        return stash(f'<img src="{src}" alt="{alt}" loading="lazy">')

    text = re.sub(r"!\[([^\]]*)\]\(([^)]+)\)", repl_img, text)

    # 3. Links [label](href)
    def repl_link(m: re.Match[str]) -> str:
        label_html = render_inline_emphasis(m.group(1))
        href = rewrite_href(m.group(2).strip())
        external = href.startswith(("http://", "https://"))
        extra = ' target="_blank" rel="noopener"' if external else ""
        return stash(f'<a href="{html.escape(href, quote=True)}"{extra}>{label_html}</a>')

    text = re.sub(r"\[([^\]]+)\]\(([^)]+)\)", repl_link, text)

    # 4. Escape remaining raw HTML and apply emphasis
    out = render_inline_emphasis(text)

    # 5. Restore stashed fragments
    for idx, frag in enumerate(placeholders):
        out = out.replace(f"\x00PH{idx}\x00", frag)
    return out


def render_inline_emphasis(text: str) -> str:
    out = html.escape(text)
    out = re.sub(r"\*\*(.+?)\*\*", r"<strong>\1</strong>", out)
    out = re.sub(r"~~(.+?)~~", r"<del>\1</del>", out)
    out = re.sub(r"(?<!\*)\*([^*]+?)\*(?!\*)", r"<em>\1</em>", out)
    return out


def split_table_row(line: str) -> list[str]:
    s = line.strip()
    if s.startswith("|"):
        s = s[1:]
    if s.endswith("|"):
        s = s[:-1]
    cells: list[str] = []
    cur: list[str] = []
    in_code = False
    i = 0
    while i < len(s):
        ch = s[i]
        if ch == "`":
            in_code = not in_code
            cur.append(ch)
        elif ch == "\\" and i + 1 < len(s) and s[i + 1] == "|":
            cur.append("|")
            i += 1
        elif ch == "|" and not in_code:
            cells.append("".join(cur).strip())
            cur = []
        else:
            cur.append(ch)
        i += 1
    cells.append("".join(cur).strip())
    return cells


def is_table_separator(line: str) -> bool:
    s = line.strip()
    if "|" not in s:
        return False
    parts = split_table_row(s)
    return bool(parts) and all(re.fullmatch(r":?-{3,}:?", p.strip()) for p in parts)


def render_markdown(md_text: str) -> tuple[str, str, str, list[dict]]:
    """Parse DETAILED_GUIDE.md into hero intro HTML, body HTML, version string, and TOC tree."""
    lines = md_text.replace("\r\n", "\n").split("\n")

    # Extract version hint from intro line if present
    ver_match = re.search(r"version\s+([0-9]+\.[0-9]+(?:\.[0-9]+)*)", "\n".join(lines[:15]), re.I)
    version_str = f"v{ver_match.group(1)}" if ver_match else "Latest"

    # Separate intro (before "## Contents") and main guide body (from "# Part 1")
    intro_lines: list[str] = []
    body_start = 0
    for idx, line in enumerate(lines):
        if line.startswith("# Part 1"):
            body_start = idx
            break
        if line.startswith("## Contents"):
            # Stop collecting hero intro before the raw markdown Contents list
            intro_lines = [l for l in lines[1:idx] if l.strip() != "---"]
            continue

    if not intro_lines and body_start > 0:
        intro_lines = lines[1:body_start]

    hero_html, _ = parse_blocks(intro_lines, {}, collect_toc=False)
    slugs: dict[str, int] = {}
    body_html, toc = parse_blocks(lines[body_start:], slugs, collect_toc=True)
    return hero_html, body_html, version_str, toc


def parse_blocks(lines: list[str], slugs: dict[str, int], collect_toc: bool) -> tuple[str, list[dict]]:
    out: list[str] = []
    toc: list[dict] = []
    current_part: dict | None = None
    i = 0
    n = len(lines)

    while i < n:
        line = lines[i]
        stripped = line.strip()

        if not stripped:
            i += 1
            continue

        # Horizontal rule
        if re.fullmatch(r"-{3,}|\*{3,}|_{3,}", stripped):
            out.append("<hr>")
            i += 1
            continue

        # Fenced code block
        if stripped.startswith("```"):
            lang = stripped[3:].strip()
            code_lines: list[str] = []
            i += 1
            while i < n and not lines[i].strip().startswith("```"):
                code_lines.append(lines[i])
                i += 1
            if i < n:
                i += 1
            code_html = html.escape("\n".join(code_lines))
            lang_cls = f' class="language-{html.escape(lang, quote=True)}"' if lang else ""
            out.append(
                '<div class="code-wrap">'
                '<button class="code-copy" type="button" aria-label="Copy code">Copy</button>'
                f"<pre><code{lang_cls}>{code_html}</code></pre>"
                "</div>"
            )
            continue

        # Headings
        hm = re.match(r"^(#{1,4})\s+(.*)$", line)
        if hm:
            level = len(hm.group(1))
            raw_title = hm.group(2).strip()
            slug = github_slug(raw_title, slugs)
            plain_title = re.sub(r"`([^`]*)`", r"\1", raw_title)
            plain_title = re.sub(r"[*_~]", "", plain_title).strip()
            title_html = render_inline(raw_title)
            cls = ' class="part-heading"' if level == 1 else ""
            anchor = f'<a class="heading-anchor" href="#{slug}" aria-label="Copy link to {html.escape(plain_title, quote=True)}">#</a>'
            out.append(
                f'<h{level}{cls} id="{slug}" data-title="{html.escape(plain_title, quote=True)}">{title_html}{anchor}</h{level}>'
            )
            if collect_toc:
                if level == 1:
                    current_part = {"id": slug, "title": plain_title, "children": []}
                    toc.append(current_part)
                elif level == 2 and current_part is not None:
                    current_part["children"].append({"id": slug, "title": plain_title})
            i += 1
            continue

        # Standalone image line -> figure with caption
        img_m = re.fullmatch(r"!\[([^\]]*)\]\(([^)]+)\)", stripped)
        if img_m:
            alt = html.escape(img_m.group(1), quote=True)
            src = html.escape(img_m.group(2), quote=True)
            cap = f"<figcaption>{alt}</figcaption>" if alt else ""
            out.append(f'<figure class="guide-figure"><img src="{src}" alt="{alt}" loading="lazy">{cap}</figure>')
            i += 1
            continue

        # Blockquote
        if stripped.startswith(">"):
            bq_lines: list[str] = []
            while i < n and lines[i].strip().startswith(">"):
                bq_lines.append(re.sub(r"^\s*>\s?", "", lines[i]))
                i += 1
            inner_html, _ = parse_blocks(bq_lines, slugs, collect_toc=False)
            out.append(f"<blockquote>{inner_html}</blockquote>")
            continue

        # Pipe table
        if "|" in line and i + 1 < n and is_table_separator(lines[i + 1]):
            headers = split_table_row(line)
            i += 2
            rows: list[list[str]] = []
            while i < n and lines[i].strip() and "|" in lines[i]:
                rows.append(split_table_row(lines[i]))
                i += 1
            thead = "".join(f"<th>{render_inline(c)}</th>" for c in headers)
            tbody_rows = []
            for r in rows:
                padded = r + [""] * max(0, len(headers) - len(r))
                tds = "".join(f"<td>{render_inline(c)}</td>" for c in padded[: len(headers)])
                tbody_rows.append(f"<tr>{tds}</tr>")
            out.append(
                '<div class="table-wrap"><table>'
                f"<thead><tr>{thead}</tr></thead>"
                f"<tbody>{''.join(tbody_rows)}</tbody>"
                "</table></div>"
            )
            continue

        # Unordered or ordered list (with nested sub-lists)
        list_m = re.match(r"^(\s*)([-*+]|\d+\.)\s+(.*)$", line)
        if list_m:
            list_html, i = parse_list(lines, i)
            out.append(list_html)
            continue

        # Paragraph
        para_lines: list[str] = []
        while i < n:
            cur = lines[i]
            cs = cur.strip()
            if (
                not cs
                or cs.startswith(("```", ">", "#"))
                or re.fullmatch(r"-{3,}|\*{3,}|_{3,}", cs)
                or re.fullmatch(r"!\[([^\]]*)\]\(([^)]+)\)", cs)
                or re.match(r"^(\s*)([-*+]|\d+\.)\s+", cur)
                or ("|" in cur and i + 1 < n and is_table_separator(lines[i + 1]))
            ):
                break
            para_lines.append(cs)
            i += 1
        out.append(f"<p>{render_inline(' '.join(para_lines))}</p>")

    return "\n".join(out), toc


def parse_list(lines: list[str], start: int) -> tuple[str, int]:
    """Parse a markdown ul/ol block including indented nested lists and continuation lines."""
    m0 = re.match(r"^(\s*)([-*+]|\d+\.)\s+(.*)$", lines[start])
    assert m0 is not None
    base_indent = len(m0.group(1))
    ordered = m0.group(2).endswith(".")
    tag = "ol" if ordered else "ul"
    items: list[str] = []
    i = start
    n = len(lines)

    while i < n:
        line = lines[i]
        if not line.strip():
            # Blank line: check if list continues at same or deeper indent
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
            # Indented continuation line of previous item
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
            # Nested list attached to previous item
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


def render_toc_html(toc: list[dict]) -> str:
    parts_html: list[str] = []
    for part in toc:
        children = part["children"]
        has_children = len(children) > 0
        chev = (
            '<button class="toc-chevron" type="button" aria-label="Toggle section" aria-expanded="false">&#9656;</button>'
            if has_children
            else '<span class="toc-chevron" aria-hidden="true"></span>'
        )
        kids_html = ""
        if has_children:
            lis = "".join(
                f'<li><a href="#{html.escape(c["id"], quote=True)}">{html.escape(c["title"])}</a></li>'
                for c in children
            )
            kids_html = f'<ul class="toc-children">{lis}</ul>'
        parts_html.append(
            '<div class="toc-part">'
            f'<div class="toc-part-head">{chev}'
            f'<a class="toc-part-link" href="#{html.escape(part["id"], quote=True)}">{html.escape(part["title"])}</a>'
            "</div>"
            f"{kids_html}"
            "</div>"
        )
    return "\n".join(parts_html)


def render_part_pills(toc: list[dict]) -> str:
    pills: list[str] = []
    for idx, part in enumerate(toc, start=1):
        short = re.sub(r"^Part\s+\d+:\s*", "", part["title"])
        pills.append(
            f'<a class="part-pill" href="#{html.escape(part["id"], quote=True)}">'
            f'<span class="part-pill-num">{idx:02d}</span>'
            f'<span>{html.escape(short)}</span>'
            "</a>"
        )
    return "\n".join(pills)


def build() -> None:
    md_text = SRC_MD.read_text(encoding="utf-8")
    hero_html, body_html, version_str, toc = render_markdown(md_text)

    OUT_DIR.mkdir(parents=True, exist_ok=True)
    if DOCS_IMAGES.exists():
        OUT_IMAGES.mkdir(parents=True, exist_ok=True)
        for img in DOCS_IMAGES.iterdir():
            if img.is_file():
                shutil.copy2(img, OUT_IMAGES / img.name)

    page = f"""<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>RHI — Detailed Guide</title>
<meta name="description" content="Complete reference guide for RHI (ReShade HDR Installer): setup, layouts, ReShade, RenoDX, Luma HDR, DLSS, Neural Rendering, OptiScaler, ReLimiter, and CLI.">
<meta name="theme-color" content="#0b0f17">
<meta property="og:title" content="RHI — Detailed Guide">
<meta property="og:description" content="Complete reference guide covering every feature in RHI (ReShade HDR Installer).">
<meta property="og:image" content="https://rankftw.github.io/RHI/assets/og-image.png?v=2">
<meta property="og:type" content="website">
<meta name="twitter:card" content="summary_large_image">
<link rel="icon" type="image/png" sizes="64x64" href="../assets/favicon.png">
<link rel="icon" href="../assets/favicon.ico">
<link rel="stylesheet" href="../styles.css">
<link rel="stylesheet" href="guide.css">
</head>
<body>
<a class="skip" href="#guide-content">Skip to guide</a>

<header class="nav">
  <div class="wrap nav-row guide-nav-row">
    <a class="brand" href="../" aria-label="RHI home">
      <img src="../assets/icon.png" alt="" width="32" height="32">
      <span>RHI</span>
      <span class="brand-sub">Detailed Guide</span>
    </a>
    <nav class="nav-links" aria-label="Site navigation">
      <a href="../">Home</a>
      <a href="../#features">Features</a>
      <a href="../#neural">Neural Rendering</a>
      <a href="./" class="is-active">Detailed Guide</a>
      <a href="https://github.com/RankFTW/RHI" target="_blank" rel="noopener">GitHub</a>
      <a href="https://discord.gg/ultraplace" target="_blank" rel="noopener">Discord</a>
    </nav>
    <div class="guide-nav-right">
      <button class="sidebar-toggle" id="sidebar-toggle" type="button" aria-expanded="false" aria-controls="guide-sidebar">Contents</button>
      <a class="btn btn-small" href="../download/">Download</a>
    </div>
  </div>
</header>

<div class="sidebar-backdrop" id="sidebar-backdrop"></div>

<div class="guide-shell">
  <aside class="guide-sidebar" id="guide-sidebar" aria-label="Guide contents">
    <div class="sidebar-search">
      <div class="search-box">
        <input id="guide-search" type="search" placeholder="Search guide..." autocomplete="off" aria-label="Search guide">
        <span class="search-kbd" aria-hidden="true">/</span>
        <button class="search-clear" id="search-clear" type="button" aria-label="Clear search">&times;</button>
      </div>
      <div class="search-meta" id="search-meta" aria-live="polite"></div>
    </div>
    <div class="search-results" id="search-results"></div>
    <nav class="toc-scroll" id="toc-scroll" aria-label="Table of contents">
{render_toc_html(toc)}
    </nav>
  </aside>

  <main class="guide-main" id="guide-content">
    <article class="guide-article">
      <header class="guide-hero">
        <div class="eyebrow">
          <span class="dot" aria-hidden="true"></span>
          <span>RHI {html.escape(version_str)} · Complete Reference</span>
        </div>
        <h1>RHI — Detailed Guide</h1>
        <div class="guide-hero-lead">
{hero_html}
        </div>
        <div class="part-pills" aria-label="Jump to part">
{render_part_pills(toc)}
        </div>
      </header>

      <div class="guide-body">
{body_html}
      </div>

      <footer class="guide-footer">
        <span>Generated automatically from <a href="{GITHUB_REPO}/blob/main/docs/DETAILED_GUIDE.md" target="_blank" rel="noopener">docs/DETAILED_GUIDE.md</a>.</span>
        <span><a href="../">Back to RHI Home</a> · <a href="../download/">Download</a> · <a href="https://discord.gg/ultraplace" target="_blank" rel="noopener">Discord</a> · <a href="{GITHUB_REPO}" target="_blank" rel="noopener">GitHub</a></span>
      </footer>
    </article>
  </main>
</div>

<div class="lightbox" id="lightbox" role="dialog" aria-label="Zoomed image"><img src="" alt=""></div>
<div class="copy-toast" id="copy-toast" role="status" aria-live="polite"></div>
<button class="back-to-top" id="back-to-top" type="button" aria-label="Back to top">&uarr; Top</button>

<script src="guide.js"></script>
</body>
</html>
"""
    OUT_HTML.write_text(page, encoding="utf-8", newline="\n")
    print(f"Built {OUT_HTML} ({len(page):,} bytes, {len(toc)} parts, {sum(len(p['children']) for p in toc)} sections)")


if __name__ == "__main__":
    build()
