#!/usr/bin/env python3
"""RHI translations tool (docs/localization-plan.md, docs/translating.md).

  python tools/i18n.py extract        Write RenoDXCommander/Languages/en.json (every UI string in the code)
                                      and Languages/STATUS.md (how far each language is). Run by CI on main.
  python tools/i18n.py check          Check the code and every language file. Exit 1 on errors (CI runs this).
  python tools/i18n.py sync <code>    Bring Languages/<code>.json up to date: add new English strings (empty, to
                                      translate), remove ones RHI no longer uses. Keeps your translations.
  python tools/i18n.py missing <code> List the English strings <code>.json doesn't translate yet.

UI text in the code is English inside L("..."), Lc("context", "..."), Plural(n, "...", "...") or N("...").
The English text is the key; a language file maps it to the translation. "_language" and "_translators" describe the
file (only those two: UI text may itself start with "_"). Lc() keys are "context|English".
"""

import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
APP = os.path.join(ROOT, "RenoDXCommander")
LANG_DIR = os.path.join(APP, "Languages")
TEMPLATE = os.path.join(LANG_DIR, "en.json")
STATUS = os.path.join(LANG_DIR, "STATUS.md")
GLOSSARY = os.path.join(LANG_DIR, "glossary.txt")
XAML_FILES = [os.path.join(APP, "MainWindow.xaml")]
# XAML attributes holding UI text (MainWindow's own text is translated at startup by Localization.Xaml.cs)
XAML_ATTRS = ("Text", "Content", "Header", "PlaceholderText", "ToolTipService.ToolTip", "OnContent", "OffContent")
FUNCS = {"L", "Lc", "Plural", "N"}
SKIP_DIRS = {"obj", "bin"}
META = ("_language", "_translators")
FORMAT_ITEM = re.compile(r"(\d+)\s*(,\s*-?\d+\s*)?(:[^{}]*)?")


# ── C# scanning ──────────────────────────────────────────────────────────────

class Lexer:
    """Just enough C# to find calls with string literal arguments, skipping comments and other strings."""

    def __init__(self, text, path):
        self.t, self.i, self.path = text, 0, path

    def line(self, pos=None):
        return self.t.count("\n", 0, self.i if pos is None else pos) + 1

    def peek(self, k=0):
        j = self.i + k
        return self.t[j] if j < len(self.t) else ""

    def skip_ws(self):
        while self.i < len(self.t):
            c = self.t[self.i]
            if c.isspace():
                self.i += 1
            elif self.t.startswith("//", self.i):
                e = self.t.find("\n", self.i)
                self.i = len(self.t) if e < 0 else e + 1
            elif self.t.startswith("/*", self.i):
                e = self.t.find("*/", self.i + 2)
                self.i = len(self.t) if e < 0 else e + 2
            else:
                return

    def string_kind(self):
        """'' if no string literal starts here, else its prefix: '"', '@"', '$"', '$@"', '@$"', '\"\"\"'."""
        for p in ('"""', '$@"', '@$"', '$"', '@"', '"'):
            if self.t.startswith(p, self.i):
                return p
        if self.t.startswith("$$", self.i) or self.t.startswith('$"""', self.i):
            return "$raw"
        return ""

    def read_string(self):
        """Reads the literal at i. Returns (value or None if interpolated / raw, ok)."""
        k = self.string_kind()
        if k == '"':
            self.i += 1
            out = []
            while self.i < len(self.t):
                c = self.t[self.i]
                if c == "\\":
                    n = self.peek(1)
                    esc = {"n": "\n", "t": "\t", "r": "\r", "0": "\0", "\\": "\\", '"': '"', "'": "'", "a": "\a", "b": "\b", "f": "\f", "v": "\v"}
                    if n in esc:
                        out.append(esc[n]); self.i += 2
                    elif n == "u":
                        out.append(chr(int(self.t[self.i + 2:self.i + 6], 16))); self.i += 6
                    elif n == "x":
                        m = re.match(r"[0-9a-fA-F]{1,4}", self.t[self.i + 2:])
                        out.append(chr(int(m.group(0), 16))); self.i += 2 + len(m.group(0))
                    else:
                        out.append(n); self.i += 2
                elif c == '"':
                    self.i += 1
                    return "".join(out), True
                elif c == "\n":
                    raise SyntaxError(f"{self.path}:{self.line()}: unterminated string")
                else:
                    out.append(c); self.i += 1
            raise SyntaxError(f"{self.path}:{self.line()}: unterminated string")
        if k == '@"':
            self.i += 2
            out = []
            while self.i < len(self.t):
                if self.t.startswith('""', self.i):
                    out.append('"'); self.i += 2
                elif self.t[self.i] == '"':
                    self.i += 1
                    return "".join(out), True
                else:
                    out.append(self.t[self.i]); self.i += 1
            raise SyntaxError(f"{self.path}:{self.line()}: unterminated verbatim string")
        # Interpolated or raw: skip it (not a usable key)
        self.skip_other_string(k)
        return None, False

    def skip_other_string(self, k, holes=None):
        """Skips an interpolated / raw literal. holes, if given, gets the (start, end) of each top-level {...}
        of a $"..." string, so the calls inside them can be scanned too."""
        if k in ('"""', "$raw"):
            start = self.t.find('"""', self.i)
            end = self.t.find('"""', start + 3)
            self.i = len(self.t) if end < 0 else end + 3
            return
        verbatim = "@" in k
        self.i += len(k)
        depth = 0
        while self.i < len(self.t):
            c = self.t[self.i]
            if depth == 0:
                if c == "{" and self.peek(1) == "{":
                    self.i += 2; continue
                if c == "{":
                    depth = 1; self.i += 1
                    hole_start = self.i
                    continue
                if verbatim and c == '"' and self.peek(1) == '"':
                    self.i += 2; continue
                if not verbatim and c == "\\":
                    self.i += 2; continue
                if c == '"':
                    self.i += 1; return
                self.i += 1
            else:
                # inside a hole: nested strings / braces
                sk = self.string_kind()
                if sk:
                    if sk in ('"', '@"'):
                        self.read_string()
                    else:
                        self.skip_other_string(sk)
                    continue
                if c == "{":
                    depth += 1
                elif c == "}":
                    depth -= 1
                    if depth == 0 and holes is not None:
                        holes.append((hole_start, self.i))
                self.i += 1

    def skip_char_literal(self):
        # 'x', '\n', '\''
        self.i += 1
        while self.i < len(self.t) and self.t[self.i] != "'":
            self.i += 2 if self.t[self.i] == "\\" else 1
        self.i += 1

    def literal_expr(self):
        """A string literal, or literals joined with +. Returns (value, kind) kind: 'ok' | 'interp' | 'other'."""
        self.skip_ws()
        if not self.string_kind():
            return None, "other"
        parts = []
        while True:
            self.skip_ws()
            k = self.string_kind()
            if not k:
                return None, "other"
            v, ok = self.read_string()
            if not ok:
                return None, "interp"
            parts.append(v)
            self.skip_ws()
            if self.peek() == "+":
                self.i += 1
                continue
            if self.peek() in (",", ")"):
                return "".join(parts), "ok"
            return None, "other"

    def skip_arg(self):
        """Skips one argument expression up to the next top-level ',' or ')'."""
        depth = 0
        while self.i < len(self.t):
            self.skip_ws()
            c = self.peek()
            k = self.string_kind()
            if k:
                if k in ('"', '@"'):
                    self.read_string()
                else:
                    self.skip_other_string(k)
                continue
            if c == "'":
                self.skip_char_literal(); continue
            if c in "([{":
                depth += 1
            elif c in ")]}":
                if depth == 0:
                    return
                depth -= 1
            elif c == "," and depth == 0:
                return
            self.i += 1

    def expect_comma(self):
        self.skip_ws()
        if self.peek() == ",":
            self.i += 1
            return True
        return False


IDENT = re.compile(r"[A-Za-z_][A-Za-z0-9_]*")


def scan_cs(path, found, errors, lc):
    text = open(path, encoding="utf-8-sig").read()
    lx = Lexer(text, os.path.relpath(path, ROOT))
    scan_code(lx, len(text), found, errors, lc)


def scan_code(lx, stop, found, errors, lc):
    """Finds the calls in lx.t[lx.i:stop], including those inside the {...} holes of $"..." strings
    ($"{name} ({L("nothing set")})" has a translatable string too)."""
    text, ident = lx.t, IDENT
    while lx.i < stop:
        c = text[lx.i]
        if text.startswith("//", lx.i) or text.startswith("/*", lx.i):
            lx.skip_ws(); continue
        k = lx.string_kind()
        if k:
            if k in ('"', '@"'):
                lx.read_string()
            elif k in ('$"', '$@"', '@$"'):
                holes = []
                lx.skip_other_string(k, holes)
                end = lx.i
                for start, hole_end in holes:
                    lx.i = start
                    scan_code(lx, hole_end, found, errors, lc)
                lx.i = end
            else:
                lx.skip_other_string(k)
            continue
        if c == "'":
            lx.skip_char_literal(); continue
        m = ident.match(text, lx.i)
        if not m:
            lx.i += 1; continue
        name = m.group(0)
        prev = text[lx.i - 1] if lx.i > 0 else " "
        lx.i = m.end()
        if name not in FUNCS or prev.isalnum() or prev == "_":
            continue
        if prev == "." and not text[:m.start()].rstrip(".").endswith("Localization"):
            continue  # someone else's .L( / .N(
        # a declaration ("string L(", "public static string N(") is not a call
        before = text[max(0, m.start() - 40):m.start()]
        if re.search(r"\b(string|void|static|object|bool|int)\s*$", before):
            continue
        save = lx.i
        lx.skip_ws()
        if lx.peek() != "(":
            lx.i = save; continue
        lx.i += 1
        where = f"{lx.path}:{lx.line(m.start())}"
        if name == "Plural":
            lx.skip_arg()
            if not lx.expect_comma():
                continue
            for _ in range(2):
                v, kind = lx.literal_expr()
                if kind == "ok":
                    found.setdefault(v, where)
                elif kind == "interp":
                    errors.append(f"{where}: Plural() takes \"...{{0}}...\" literals, not $\"...\"")
                if not lx.expect_comma():
                    break
            continue
        v, kind = lx.literal_expr()
        if kind == "interp":
            errors.append(f"{where}: {name}($\"...\") can't be translated: use {name}(\"... {{0}} ...\", value)")
            continue
        if kind != "ok":
            continue  # a variable: translated text decided elsewhere (mark the values with N("..."))
        if name == "Lc":
            ctx = v
            if not lx.expect_comma():
                continue
            v2, kind2 = lx.literal_expr()
            if kind2 == "ok":
                found.setdefault(ctx + "|" + v2, where)
                lc[ctx + "|" + v2] = v2
            elif kind2 == "interp":
                errors.append(f"{where}: Lc() takes a \"...\" literal, not $\"...\"")
            continue
        found.setdefault(v, where)


def scan_xaml(path, found):
    import html
    text = open(path, encoding="utf-8-sig").read()
    attr = re.compile(r'\s(' + "|".join(re.escape(a) for a in XAML_ATTRS) + r')="([^"]*)"')
    for m in attr.finditer(text):
        raw = m.group(2)
        if not raw or raw.startswith("{"):
            continue
        v = html.unescape(raw)
        if not re.search(r"[A-Za-z]{2}", v):
            continue  # glyphs, numbers, symbols
        found.setdefault(v, f"{os.path.relpath(path, ROOT)}:{text.count(chr(10), 0, m.start()) + 1}")


def collect():
    """(found: key -> where, errors, lc: Lc() key -> its English). Only Lc() keys have a context part: plain text
    can contain "|" ("... < > |.")."""
    found, errors, lc = {}, [], {}
    for dirpath, dirnames, filenames in os.walk(APP):
        dirnames[:] = [d for d in dirnames if d not in SKIP_DIRS]
        for f in filenames:
            if f.endswith(".cs"):
                try:
                    scan_cs(os.path.join(dirpath, f), found, errors, lc)
                except SyntaxError as e:
                    errors.append(f"could not read {e}")
    for x in XAML_FILES:
        scan_xaml(x, found)
    return found, errors, lc


# ── Language files ───────────────────────────────────────────────────────────

def load_lang(path):
    dupes = []

    def hook(pairs):
        seen = {}
        for k, v in pairs:
            if k in seen:
                dupes.append(k)
            seen[k] = v
        return seen

    with open(path, encoding="utf-8-sig") as fh:
        data = json.load(fh, object_pairs_hook=hook)
    return data, dupes


def lang_files():
    if not os.path.isdir(LANG_DIR):
        return []
    return sorted(f[:-5] for f in os.listdir(LANG_DIR) if f.endswith(".json") and f != "en.json")


def write_json(path, data):
    with open(path, "w", encoding="utf-8", newline="\n") as fh:
        json.dump(data, fh, ensure_ascii=False, indent=2)
        fh.write("\n")


def english_of(key, lc):
    return lc.get(key, key)


def format_items(s):
    """The {0} / {1,5} / {0:P0} items in a .NET format string, as written (spaces removed), sorted; None when
    string.Format would throw (a lone { or }, or a {...} that isn't a format item)."""
    items, i = [], 0
    while i < len(s):
        c = s[i]
        if c == "{":
            if s.startswith("{{", i):
                i += 2; continue
            end = s.find("}", i + 1)
            if end < 0:
                return None
            body = s[i + 1:end]
            if not FORMAT_ITEM.fullmatch(body):
                return None
            items.append(re.sub(r"\s+", "", body))
            i = end + 1
        elif c == "}":
            if s.startswith("}}", i):
                i += 2; continue
            return None
        else:
            i += 1
    return sorted(items)


def glossary():
    if not os.path.exists(GLOSSARY):
        return []
    with open(GLOSSARY, encoding="utf-8") as fh:
        return [l.strip() for l in fh if l.strip() and not l.startswith("#")]


def template_keys():
    if not os.path.exists(TEMPLATE):
        return set()
    data, _ = load_lang(TEMPLATE)
    return {k for k in data if k not in META}


# ── Commands ─────────────────────────────────────────────────────────────────

def cmd_extract():
    found, errors, lc = collect()
    for e in errors:
        print("ERROR", e)
    os.makedirs(LANG_DIR, exist_ok=True)
    data = {"_language": "", "_translators": []}
    for k in sorted(found, key=lambda s: (s.lower(), s)):
        data[k] = english_of(k, lc)
    write_json(TEMPLATE, data)
    keys = set(found)
    rows = []
    for code in lang_files():
        try:
            d, _ = load_lang(os.path.join(LANG_DIR, code + ".json"))
        except (json.JSONDecodeError, UnicodeDecodeError) as ex:
            rows.append(f"| {code} | (unreadable: {ex.__class__.__name__}) | | | |")
            continue
        done = sum(1 for k in keys if isinstance(d.get(k), str) and d.get(k))
        unused = sum(1 for k in d if k not in META and k not in keys)
        pct = round(100 * done / len(keys)) if keys else 0
        rows.append(f"| {code} | {d.get('_language') or '?'} | {pct}% ({done} of {len(keys)}) | {len(keys) - done} | {unused} |")
    with open(STATUS, "w", encoding="utf-8", newline="\n") as fh:
        fh.write("# Translation status\n\n")
        fh.write("Written by `python tools/i18n.py extract` (CI runs it on every push to main). "
                 "See [docs/translating.md](../../docs/translating.md) to help.\n\n")
        fh.write(f"English strings: {len(keys)}\n\n")
        fh.write("| File | Language | Translated | To do | No longer used |\n|---|---|---|---|---|\n")
        fh.write("\n".join(rows) + ("\n" if rows else "| (none yet) | | | | |\n"))
    print(f"en.json: {len(keys)} strings; {len(lang_files())} language file(s)")
    return 1 if errors else 0


def cmd_check():
    errors, warnings = [], []
    found, code_errors, lc = collect()
    errors += code_errors
    keys = set(found)  # this checkout's code, not en.json (which CI only rewrites after the push)
    terms = glossary()
    for code in lang_files():
        path = os.path.join(LANG_DIR, code + ".json")
        name = f"Languages/{code}.json"
        try:
            d, dupes = load_lang(path)
        except (json.JSONDecodeError, UnicodeDecodeError) as ex:
            errors.append(f"{name}: not valid JSON ({ex})")
            continue
        if not isinstance(d, dict):
            errors.append(f"{name}: must be one JSON object"); continue
        for k in dupes:
            errors.append(f"{name}: \"{k}\" is in the file twice")
        if not isinstance(d.get("_language"), str) or not d["_language"].strip():
            errors.append(f"{name}: \"_language\" must be the language's own name, e.g. \"Français\"")
        if "_translators" in d and not (isinstance(d["_translators"], list) and all(isinstance(x, str) for x in d["_translators"])):
            errors.append(f"{name}: \"_translators\" must be a list of names")
        for k, v in d.items():
            if k in META:
                continue
            if not isinstance(v, str):
                errors.append(f"{name}: the value for \"{k}\" must be text"); continue
            if k not in keys:
                warnings.append(f"{name}: \"{k}\" isn't used by RHI any more (python tools/i18n.py sync {code} removes it)")
                continue
            if not v:
                continue
            en = english_of(k, lc)
            en_items = format_items(en)
            if en_items:  # formatted with string.Format: the translation must format the same way
                yours = format_items(v)
                if yours is None:
                    errors.append(f"{name}: \"{k}\": a {{ or }} that isn't part of {{0}} {{1}}... (write {{{{ or }}}} for a brace)")
                elif yours != en_items:
                    errors.append(f"{name}: \"{k}\": keep the same {{0}} {{1}}... as the English, including anything after : "
                                  f"(English {en_items}, yours {yours}; the order may change)")
            elif en_items is not None and format_items(v):
                errors.append(f"{name}: \"{k}\": the English has no {{0}} {{1}}..., so the translation can't have them either")
            for term in terms:
                if re.search(r"(?<![A-Za-z])" + re.escape(term) + r"(?![A-Za-z])", en) and term not in v:
                    errors.append(f"{name}: \"{k}\": keep \"{term}\" as it is (see Languages/glossary.txt)")
    for w in warnings:
        print("warning:", w)
    for e in errors:
        print("ERROR", e)
    print(f"{len(errors)} error(s), {len(warnings)} warning(s)")
    return 1 if errors else 0


def cmd_sync(code):
    keys = template_keys()
    if not keys:
        print("Languages/en.json is missing: run python tools/i18n.py extract first"); return 1
    path = os.path.join(LANG_DIR, code + ".json")
    d = {}
    if os.path.exists(path):
        d, _ = load_lang(path)
    out = {"_language": d.get("_language", ""), "_translators": d.get("_translators", [])}
    added = 0
    for k in sorted(keys, key=lambda s: (s.lower(), s)):
        v = d.get(k)
        if not isinstance(v, str):
            v = ""; added += 1
        out[k] = v
    removed = sum(1 for k in d if k not in META and k not in keys)
    write_json(path, out)
    print(f"{code}.json: {added} new string(s) to translate, {removed} removed")
    return 0


def cmd_missing(code):
    keys = template_keys()
    d, _ = load_lang(os.path.join(LANG_DIR, code + ".json"))
    todo = [k for k in sorted(keys, key=str.lower) if not (isinstance(d.get(k), str) and d.get(k))]
    for k in todo:
        print(k)
    print(f"-- {len(todo)} to translate", file=sys.stderr)
    return 0


def main(argv):
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8")  # Windows consoles otherwise mangle "Français", "简体中文"
        except (AttributeError, ValueError):
            pass
    if len(argv) < 2 or argv[1] not in ("extract", "check", "sync", "missing"):
        print(__doc__); return 2
    if argv[1] in ("sync", "missing"):
        if len(argv) < 3:
            print(f"usage: python tools/i18n.py {argv[1]} <code>   (e.g. fr, zh-CN)"); return 2
        return cmd_sync(argv[2]) if argv[1] == "sync" else cmd_missing(argv[2])
    return cmd_extract() if argv[1] == "extract" else cmd_check()


if __name__ == "__main__":
    sys.exit(main(sys.argv))
