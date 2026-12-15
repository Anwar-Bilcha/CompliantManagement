#!/usr/bin/env python3
"""Translation workbooks for GCMP.

  export  Writes a JSON workbook with every translatable text of a tenant: interface (ui), server messages,
          office configuration, notification templates and the language name. Translators fill in the
          target-language field of each entry.
  import  Applies the filled-in translations of a workbook to the repository.

Examples (Python 3.10 or later, from the repository root):

  python scripts/translations.py export --tenant harari-ag --source am --target har --reference en --out GCMS-har.json
  python scripts/translations.py export --tenant harari-ag --source am --target har --out GCMS-har-v2.json --previous GCMS-har.json
  python scripts/translations.py import --workbook GCMS-har-filled.json --dry-run
  python scripts/translations.py import --workbook GCMS-har-filled.json

Both commands accept --root to work on another copy of the repository. See docs/translations.md.
"""
from __future__ import annotations

import argparse
import datetime as _dt
import json
import re
import sys
from json.decoder import scanstring
from pathlib import Path

SECTIONS = ("ui", "server", "office-configuration", "notification-templates", "language-name")

# {{interpolation}} (interface) or {Placeholder} / {min} (templates, configuration, server messages).
TOKEN_RE = re.compile(r"\{\{\s*[^{}\s]+\s*\}\}|\{[A-Za-z][A-Za-z0-9]*\}")
TEMPLATE_PLACEHOLDER_RE = re.compile(r"\{([A-Za-z][A-Za-z0-9]*)\}")

UI_LOCALES = "src/frontend/src/locales"
I18N_FILE = "src/frontend/src/core/localization/i18n.ts"
PLATFORM_FILE = "configuration/platform/platform.json"
CATALOG_FILE = "configuration/platform/notification-catalog.json"
SERVER_TRANSLATIONS_DIR = "configuration/platform/server-translations"
SERVER_SOURCES = {
    "messages": "src/backend/Gcmp.Application/Localization/ServerMessages.cs",
    "navigation": "src/backend/Gcmp.Application/Administration/ClientServices.cs",
    "identity": "src/backend/Gcmp.Application/Complaints/ComplaintSubmissionService.cs",
}
# ServerMessages keys use these prefixes; the workbook uses clearer group names (see docs/translations.md).
SERVER_PREFIXES = (("event.", "caseHistory."), ("col.", "reportColumns."), ("export.", "exportHeadings."))

SCRIPT_NAMES = {"Ethi": "Ethiopic", "Latn": "Latin", "Arab": "Arabic"}
# Language names written in Amharic, for the Amharic instructions and the language-name entry.
AMHARIC_NAMES = {"am": "አማርኛ", "en": "እንግሊዝኛ", "har": "ሐረሪ", "om": "ኦሮምኛ", "ti": "ትግርኛ", "so": "ሶማሊኛ", "ar": "ዓረብኛ"}
CHANNEL_ORDER = {"sms": 0, "email": 1, "in-app": 2}


class ToolError(Exception):
    """A problem the user must fix (bad arguments, missing files, unreadable workbook)."""


# --------------------------------------------------------------------------------------------------
# Small helpers
# --------------------------------------------------------------------------------------------------

def read_text(path: Path) -> str:
    with open(path, encoding="utf-8-sig", newline="") as f:
        return f.read()


def write_text(path: Path, text: str) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="") as f:
        f.write(text)


def load_json(path: Path):
    try:
        return json.loads(read_text(path))
    except FileNotFoundError:
        raise ToolError(f"File not found: {path}") from None
    except ValueError as e:
        raise ToolError(f"{path} is not valid JSON: {e}") from None


def dumps(value) -> str:
    return json.dumps(value, ensure_ascii=False)


def tokens(text: str | None) -> list[str]:
    """Distinct placeholder tokens in order of appearance, with spaces inside {{ }} removed."""
    found: list[str] = []
    for m in TOKEN_RE.finditer(text or ""):
        t = re.sub(r"\s+", "", m.group(0))
        if t not in found:
            found.append(t)
    return found


def stray_braces(text: str) -> bool:
    rest = TOKEN_RE.sub("", text)
    return "{" in rest or "}" in rest


def token_problem(translation: str, source: str) -> str | None:
    """Why a translation's placeholders do not match its source text, or None."""
    want, got = tokens(source), tokens(translation)
    missing = [t for t in want if t not in got]
    extra = [t for t in got if t not in want]
    parts = []
    if missing:
        parts.append("missing " + " ".join(missing))
    if extra:
        parts.append("unexpected " + " ".join(extra))
    if parts:
        return "placeholders differ from the source text: " + "; ".join(parts)
    if stray_braces(translation) and not stray_braces(source):
        return "contains a brace that is not part of a placeholder"
    return None


def line_ending_of(path: Path, default: str = "\r\n") -> str:
    try:
        text = read_text(path)
    except FileNotFoundError:
        return default
    return "\r\n" if "\r\n" in text else "\n" if "\n" in text else default


def flatten(tree: dict, prefix: str = ""):
    for key, value in tree.items():
        if isinstance(value, dict):
            yield from flatten(value, f"{prefix}{key}.")
        elif isinstance(value, str):
            yield f"{prefix}{key}", value


def resolve_dotted(tree: dict, dotted: str) -> list[str] | None:
    """Splits a dotted interface key into the keys of `tree` (keys may themselves contain dots)."""
    if dotted in tree and isinstance(tree[dotted], str):
        return [dotted]
    for key, value in tree.items():
        if isinstance(value, dict) and dotted.startswith(key + "."):
            rest = resolve_dotted(value, dotted[len(key) + 1:])
            if rest is not None:
                return [key] + rest
    return None


# --------------------------------------------------------------------------------------------------
# JSON with source positions: lets the import change values without reformatting hand-written files.
# --------------------------------------------------------------------------------------------------

class Node:
    __slots__ = ("kind", "start", "end", "value", "members", "items")

    def __init__(self, kind: str, start: int, end: int | None = None, value=None):
        self.kind, self.start, self.end, self.value = kind, start, end, value
        self.members: list | None = None  # objects: [(key, key_start, Node)]
        self.items: list | None = None    # arrays: [Node]

    def member(self, key: str) -> "Node | None":
        for k, _, v in reversed(self.members or []):
            if k == key:
                return v
        return None


_NUMBER_RE = re.compile(r"-?(?:0|[1-9]\d*)(?:\.\d+)?(?:[eE][-+]?\d+)?")


class _Parser:
    def __init__(self, text: str):
        self.t, self.n = text, len(text)
        self.i = 1 if text.startswith("\ufeff") else 0

    def fail(self, message: str):
        line = self.t.count("\n", 0, self.i) + 1
        raise ValueError(f"{message} (line {line})")

    def ws(self):
        t, i, n = self.t, self.i, self.n
        while i < n and t[i] in " \t\r\n":
            i += 1
        self.i = i

    def parse(self) -> Node:
        node = self.value()
        self.ws()
        if self.i != self.n:
            self.fail("unexpected text after the JSON value")
        return node

    def value(self) -> Node:
        self.ws()
        if self.i >= self.n:
            self.fail("unexpected end of file")
        c = self.t[self.i]
        if c == "{":
            return self.obj()
        if c == "[":
            return self.arr()
        if c == '"':
            start = self.i
            s, self.i = scanstring(self.t, self.i + 1, True)
            return Node("string", start, self.i, s)
        for literal, val in (("true", True), ("false", False), ("null", None)):
            if self.t.startswith(literal, self.i):
                start = self.i
                self.i += len(literal)
                return Node(literal, start, self.i, val)
        m = _NUMBER_RE.match(self.t, self.i)
        if m and m.end() > self.i:
            start, self.i = self.i, m.end()
            return Node("number", start, self.i, json.loads(m.group(0)))
        self.fail("invalid JSON value")

    def obj(self) -> Node:
        node = Node("object", self.i, value={})
        node.members = []
        self.i += 1
        self.ws()
        if self.t.startswith("}", self.i):
            self.i += 1
            node.end = self.i
            return node
        while True:
            self.ws()
            if not self.t.startswith('"', self.i):
                self.fail("expected a property name")
            key_start = self.i
            key, self.i = scanstring(self.t, self.i + 1, True)
            self.ws()
            if not self.t.startswith(":", self.i):
                self.fail("expected ':'")
            self.i += 1
            v = self.value()
            node.members.append((key, key_start, v))
            node.value[key] = v.value
            self.ws()
            if self.t.startswith(",", self.i):
                self.i += 1
                continue
            if self.t.startswith("}", self.i):
                self.i += 1
                node.end = self.i
                return node
            self.fail("expected ',' or '}'")

    def arr(self) -> Node:
        node = Node("array", self.i, value=[])
        node.items = []
        self.i += 1
        self.ws()
        if self.t.startswith("]", self.i):
            self.i += 1
            node.end = self.i
            return node
        while True:
            v = self.value()
            node.items.append(v)
            node.value.append(v.value)
            self.ws()
            if self.t.startswith(",", self.i):
                self.i += 1
                continue
            if self.t.startswith("]", self.i):
                self.i += 1
                node.end = self.i
                return node
            self.fail("expected ',' or ']'")


class JsonDoc:
    """A JSON file edited in place: only the changed values are rewritten; everything else stays byte for byte.

    `root.value` mirrors the content including the pending changes, so the result can be verified to be
    exactly the original data plus the intended changes."""

    def __init__(self, path: Path):
        self.path = path
        self.original = read_text(path)
        self.nl = "\r\n" if "\r\n" in self.original else "\n"
        try:
            self.root = _Parser(self.original).parse()
        except ValueError as e:
            raise ToolError(f"{path} is not valid JSON: {e}") from None
        self._edits: list[tuple[int, int, int, str]] = []

    # -- rendering --------------------------------------------------------------------------------
    def indent_at(self, pos: int) -> str:
        line_start = self.original.rfind("\n", 0, pos) + 1
        return re.match(r"[ \t]*", self.original[line_start:]).group(0)

    def render(self, value, indent: str, inline: bool) -> str:
        if isinstance(value, dict):
            if not value:
                return "{}"
            if inline:
                return "{ " + ", ".join(f"{dumps(k)}: {self.render(v, indent, True)}" for k, v in value.items()) + " }"
            inner = indent + "  "
            body = ("," + self.nl).join(f"{inner}{dumps(k)}: {self.render(v, inner, False)}" for k, v in value.items())
            return "{" + self.nl + body + self.nl + indent + "}"
        if isinstance(value, list):
            return "[" + ", ".join(self.render(v, indent, True) for v in value) + "]"
        return dumps(value)

    # -- edits ------------------------------------------------------------------------------------
    def _replace(self, start: int, end: int, text: str):
        self._edits.append((start, end, len(self._edits), text))

    def set_member(self, obj: Node, key: str, value) -> bool:
        """Sets a scalar member (adds it at the end of the object when missing). True when something changes."""
        existing = obj.member(key)
        if existing is not None:
            if existing.kind in ("object", "array"):
                raise ToolError(f"{self.path}: '{key}' is an object or a list, not a text")
            if existing.value == value and type(existing.value) is type(value):
                return False
            self._replace(existing.start, existing.end, self.render(value, self.indent_at(existing.start), True))
            obj.value[key] = value
            return True
        self.add_members(obj, {key: value})
        return True

    def add_members(self, obj: Node, members: dict, inline: bool | None = None):
        """Appends members after the last member, in the object's own style (one line or one member per line)."""
        if inline is None:
            inline = "\n" not in self.original[obj.start:obj.end]
        if not obj.members:
            indent = self.indent_at(obj.start)
            self._replace(obj.start, obj.end, self.render(members, indent, inline))
        else:
            last = obj.members[-1][2]
            if inline:
                text = "".join(f", {dumps(k)}: {self.render(v, '', True)}" for k, v in members.items())
            else:
                indent = self.indent_at(obj.members[-1][1])
                text = "".join(f",{self.nl}{indent}{dumps(k)}: {self.render(v, indent, False)}" for k, v in members.items())
            self._replace(last.end, last.end, text)
        obj.value.update(json.loads(json.dumps(members)))

    def append_raw_items(self, arr: Node, raw_items: list[str], values: list):
        """Appends pre-rendered array items (each starting with its own indentation) after the last item."""
        if not raw_items:
            return
        if not arr.items:
            raise ToolError(f"{self.path}: cannot append to an empty list")
        self._replace(arr.items[-1].end, arr.items[-1].end, "".join("," + self.nl + item for item in raw_items))
        arr.value.extend(values)

    @property
    def changed(self) -> bool:
        return self.result() != self.original

    def result(self) -> str:
        edits = sorted(self._edits, key=lambda e: (e[0], e[2]))
        for a, b in zip(edits, edits[1:]):
            if b[0] < a[1]:
                raise ToolError(f"{self.path}: overlapping edits (internal error)")
        text = self.original
        for start, end, _, replacement in reversed(edits):
            text = text[:start] + replacement + text[end:]
        return text

    def verify(self) -> str:
        """Returns the new text after checking it parses to exactly the expected data."""
        text = self.result()
        try:
            data = json.loads(text)
        except ValueError as e:
            raise ToolError(f"{self.path}: the edited file is not valid JSON ({e}); nothing was written") from None
        if data != self.root.value:
            raise ToolError(f"{self.path}: the edited file does not match the expected content; nothing was written")
        return text


# --------------------------------------------------------------------------------------------------
# Localized text objects in configuration files
# --------------------------------------------------------------------------------------------------

def is_localized(node: Node, languages: set[str]) -> bool:
    return node.kind == "object" and bool(node.members) and all(
        k in languages and v.kind == "string" for k, _, v in node.members)


def item_label(item: Node, index: int) -> str:
    if item.kind == "object":
        for key in ("code", "key", "date"):
            m = item.member(key)
            if m is not None and m.kind in ("string", "number"):
                return f"[{m.value}]"
    return f"[{index}]"


def iter_localized(node: Node, languages: set[str], path: str = ""):
    """Yields (path, node) for every localized text object, addressing list items by code/key/date or index."""
    if is_localized(node, languages):
        yield path, node
    elif node.kind == "object":
        for key, _, value in node.members:
            yield from iter_localized(value, languages, f"{path}.{key}" if path else key)
    elif node.kind == "array":
        for index, item in enumerate(node.items):
            yield from iter_localized(item, languages, path + item_label(item, index))


# --------------------------------------------------------------------------------------------------
# Server texts written in C# (ServerMessages.cs, ClientServices.cs, ComplaintSubmissionService.cs)
# --------------------------------------------------------------------------------------------------

_CS_ESCAPES = {"n": "\n", "r": "\r", "t": "\t", "0": "\0", "\\": "\\", '"': '"', "'": "'", "a": "\a", "b": "\b", "f": "\f", "v": "\v"}


def cs_string(src: str, i: int) -> tuple[str, int]:
    """Parses a C# string literal starting at src[i]; returns (value, index after it)."""
    if src.startswith('@"', i):
        j, out = i + 2, []
        while True:
            if src.startswith('""', j):
                out.append('"')
                j += 2
            elif src[j] == '"':
                return "".join(out), j + 1
            else:
                out.append(src[j])
                j += 1
    if src[i] != '"':
        raise ValueError("not a string literal")
    j, out = i + 1, []
    while True:
        c = src[j]
        if c == "\\":
            n = src[j + 1]
            if n == "u":
                out.append(chr(int(src[j + 2:j + 6], 16)))
                j += 6
            elif n == "x":
                m = re.match(r"[0-9A-Fa-f]{1,4}", src[j + 2:])
                out.append(chr(int(m.group(0), 16)))
                j += 2 + len(m.group(0))
            else:
                out.append(_CS_ESCAPES.get(n, n))
                j += 2
        elif c == '"':
            return "".join(out), j + 1
        elif c == "\n":
            raise ValueError("unterminated string literal")
        else:
            out.append(c)
            j += 1


def cs_string_args(src: str, i: int) -> tuple[list[str], int] | None:
    """Parses `"a", "b", ...)` (string literals only) starting at src[i]; None if an argument is not a literal."""
    args = []
    while True:
        while src[i] in " \t\r\n":
            i += 1
        if src[i] == ")":
            return args, i + 1
        if src[i] not in '"@':
            return None
        value, i = cs_string(src, i)
        args.append(value)
        while src[i] in " \t\r\n":
            i += 1
        if src[i] == ",":
            i += 1
        elif src[i] != ")":
            return None


def cs_localized_initializer(src: str, i: int) -> dict[str, str]:
    """Parses `{ ["en"] = "...", ["am"] = "..." }` starting at the brace."""
    end = src.index("}", i)
    texts = {}
    for m in re.finditer(r'\["(\w+)"\]\s*=\s*', src[i:end]):
        value, _ = cs_string(src, i + m.end())
        texts[m.group(1)] = value
    return texts


def server_message_id(key: str) -> str:
    for prefix, group in SERVER_PREFIXES:
        if key.startswith(prefix):
            return group + key[len(prefix):]
    return "messages." + key


def read_server_texts(root: Path, warnings: list[str]) -> list[tuple[str, dict[str, str], str | None]]:
    """[(workbook id, {language: text}, note)] for the texts the server produces, in source order."""
    result: list[tuple[str, dict[str, str], str | None]] = []

    def source(kind: str) -> str | None:
        path = root / SERVER_SOURCES[kind]
        try:
            return read_text(path)
        except FileNotFoundError:
            warnings.append(f"server: {SERVER_SOURCES[kind]} not found; its texts are not included")
            return None

    def t_languages(src: str) -> list[str] | None:
        m = re.search(r"LocalizedText\s+T\(([^)]*)\)\s*=>\s*new\s*\(\s*\)\s*(\{[^}]*\})", src)
        if not m:
            return None
        params = [p.split()[-1] for p in m.group(1).split(",")]
        mapping = {var: lang for lang, var in re.findall(r'\["(\w+)"\]\s*=\s*(\w+)', m.group(2))}
        return [mapping.get(p, p) for p in params]

    src = source("messages")
    if src is not None:
        langs = t_languages(src)
        for m in re.finditer(r'\["([^"\\]+)"\]\s*=\s*T\(', src):
            parsed = cs_string_args(src, m.end())
            if langs is None or parsed is None or len(parsed[0]) != len(langs):
                warnings.append(f"server: could not read the text of message '{m.group(1)}'")
                continue
            result.append((server_message_id(m.group(1)), dict(zip(langs, parsed[0])), None))

    src = source("navigation")
    if src is not None:
        langs = t_languages(src)
        start = src.find("Navigation =")
        end = src.find("];", start)
        for m in re.finditer(r'new\(\s*"([^"]+)"', src[start:end] if start >= 0 else ""):
            line_end = src.find("\n", start + m.end())
            t = re.compile(r"(?<![\w.])T\(").search(src, start + m.end(), line_end)
            parsed = cs_string_args(src, t.end()) if t else None
            if langs is None or parsed is None or len(parsed[0]) != len(langs):
                warnings.append(f"server: could not read the menu label '{m.group(1)}'")
                continue
            result.append((f"navigation.{m.group(1)}", dict(zip(langs, parsed[0])), "Main menu item."))

    src = source("identity")
    if src is not None:
        definition = re.search(r"\bConfidentialityLabel\(\s*string\b", src)
        start = definition.start() if definition else -1
        end = src.find("};", start)
        if start < 0:
            warnings.append("server: ConfidentialityLabel not found; identity choices are not included")
        else:
            for m in re.finditer(r'(?:"([\w-]+)"|\b_)\s*=>\s*l\.T\(\s*new\s+LocalizedText\s*(?=\{)', src[start:end]):
                texts = cs_localized_initializer(src, start + m.end())
                result.append((f"identityMode.{m.group(1) or 'standard'}", texts,
                               "How the complainant chose to share their identity."))
    return result


# --------------------------------------------------------------------------------------------------
# Repository access
# --------------------------------------------------------------------------------------------------

class Repo:
    def __init__(self, root: Path, tenant: str):
        self.root = root
        self.platform = load_json(root / PLATFORM_FILE)
        self.languages = {lang["code"]: lang for lang in self.platform.get("languages", [])}
        self.tenant_id = tenant
        self.tenant_dir = root / "configuration" / "tenants" / tenant
        if not self.tenant_dir.is_dir():
            raise ToolError(f"Tenant folder not found: {self.tenant_dir}")
        self.tenant = load_json(self.tenant_dir / "tenant.json")
        loc = self.tenant_dir / "localization.json"
        self.localization = load_json(loc) if loc.exists() else {}
        self.catalog = load_json(root / CATALOG_FILE)
        self.notifications_path = self.tenant_dir / "notifications.json"
        self.notifications = load_json(self.notifications_path)

    def name(self, code: str) -> str:
        return self.languages.get(code, {}).get("name", code)

    def chain(self, code: str) -> list[str]:
        chain = [code] + list(self.localization.get("fallback", {}).get(code, []))
        for extra in (self.tenant.get("defaultLanguage"), "en"):
            if extra and extra not in chain:
                chain.append(extra)
        return chain

    def resolve(self, text: dict | None, code: str) -> str:
        for lang in self.chain(code):
            if isinstance(text, dict) and text.get(lang):
                return text[lang]
        return ""

    def ui_file(self, lang: str) -> Path:
        return self.root / UI_LOCALES / lang / "common.json"

    def server_file(self, lang: str) -> Path:
        return self.root / SERVER_TRANSLATIONS_DIR / f"{lang}.json"

    def config_files(self) -> list[Path]:
        return sorted(self.tenant_dir.glob("*.json"), key=lambda p: p.name)

    # -- notification templates -------------------------------------------------------------------
    def templates(self) -> list[dict]:
        return list(self.notifications.get("templates", []))

    def event_order(self) -> dict[str, int]:
        codes = [e["code"] for e in self.notifications.get("events", [])]
        codes += [e["code"] for e in self.catalog.get("events", []) if e["code"] not in codes]
        return {c: i for i, c in enumerate(codes)}

    def placeholders_for(self, event: str) -> dict[str, dict]:
        ev = next((e for e in self.catalog.get("events", []) if e["code"] == event), None)
        if ev is None:
            return {}
        groups = {g["code"]: g for g in self.catalog.get("placeholderGroups", [])}
        return {p["key"]: p for g in ev.get("placeholderGroups", []) for p in groups.get(g, {}).get("placeholders", [])}

    def template_issues(self, event: str, channel: str, language: str, subject: str | None, body: str) -> list[str]:
        """The checks of ConfigurationValidator.ValidateTemplate."""
        ev = next((e for e in self.catalog.get("events", []) if e["code"] == event), None)
        ch = next((c for c in self.catalog.get("channels", []) if c["code"] == channel), None)
        if ev is None:
            return [f"event '{event}' is not in the notification catalog"]
        if ch is None:
            return [f"channel '{channel}' is not in the notification catalog"]
        issues = []
        if language not in self.tenant.get("supportedLanguages", []):
            issues.append(f"language '{language}' is not enabled for the tenant (tenant.json supportedLanguages)")
        if not body.strip():
            issues.append("the message text is empty")
        if ch.get("requiresSubject") and not (subject or "").strip():
            issues.append(f"{channel} messages need a subject")
        allowed = self.placeholders_for(event)
        rules = self.catalog.get("sensitivityRules", {})
        text = f"{subject or ''} {body}"
        used = list(dict.fromkeys(TEMPLATE_PLACEHOLDER_RE.findall(text)))
        for key in used:
            p = allowed.get(key)
            if p is None:
                issues.append(f"{{{key}}} is not available for event {event}")
            elif channel not in rules.get(p.get("sensitivity", "public"), []):
                issues.append(f"{{{key}}} ({p.get('sensitivity')}) cannot be sent by {channel}")
        for key in ev.get("mandatoryPlaceholders", []):
            p = allowed.get(key)
            if key not in used and p is not None and channel in rules.get(p.get("sensitivity", "public"), []):
                issues.append(f"{{{key}}} must be included")
        if text.count("{") != text.count("}"):
            issues.append("braces are not balanced")
        return issues

    def sms_segments(self, body: str, language: str) -> tuple[int, int, str]:
        """(segments, characters, encoding) of the body rendered with the catalog samples, like the template editor."""
        samples = {p["key"]: p.get("sample", "") for g in self.catalog.get("placeholderGroups", []) for p in g.get("placeholders", [])}
        samples["InstitutionName"] = self.resolve(self.tenant.get("name"), language) or samples.get("InstitutionName", "")
        rendered = TEMPLATE_PLACEHOLDER_RE.sub(lambda m: samples.get(m.group(1), ""), body)
        return measure_sms(rendered, self.catalog.get("sms", {}))

    def sms_max_segments(self) -> int:
        return int(self.notifications.get("delivery", {}).get("smsMaxSegments", 4))


GSM7_BASIC = ("@£$¥èéùìòÇ\nØø\rÅåΔ_ΦΓΛΩΠΨΣΘΞÆæßÉ !\"#¤%&'()*+,-./0123456789:;<=>?¡ABCDEFGHIJKLMNOPQRSTUVWXYZÄÖÑÜ§¿"
              "abcdefghijklmnopqrstuvwxyzäöñüà")
GSM7_EXTENDED = "^{}\\[~]|€"


def measure_sms(text: str, limits: dict) -> tuple[int, int, str]:
    """Same computation as SmsCalculator.Measure in the backend."""
    if all(c in GSM7_BASIC or c in GSM7_EXTENDED for c in text):
        units = sum(2 if c in GSM7_EXTENDED else 1 for c in text)
        single, multi = limits.get("gsm7SingleSegment", 160), limits.get("gsm7MultiSegment", 153)
        segments = 1 if units <= single else -(-units // multi)
        return max(segments, 1), units, "GSM-7"
    single, multi = limits.get("ucs2SingleSegment", 70), limits.get("ucs2MultiSegment", 67)
    segments = 1 if len(text) <= single else -(-len(text) // multi)
    return max(segments, 1), len(text), "UCS-2"


def template_code_for(code: str, code_language: str, target: str) -> str:
    suffix = "-" + code_language
    return (code[:-len(suffix)] if code.endswith(suffix) else code) + "-" + target


def template_name_for(name: str, source_name: str, target_name: str) -> str:
    replaced, n = re.subn(r",\s*" + re.escape(source_name) + r"\)\s*$", f", {target_name})", name)
    if n:
        return replaced
    replaced, n = re.subn(r"\(\s*" + re.escape(source_name) + r"\)\s*$", f"({target_name})", name)
    return replaced if n else f"{name} ({target_name})"


def same_recipients(a: dict, b: dict) -> bool:
    return sorted(a.get("recipients", [])) == sorted(b.get("recipients", []))


# --------------------------------------------------------------------------------------------------
# Export
# --------------------------------------------------------------------------------------------------

class Entry:
    __slots__ = ("id", "source", "target", "reference", "notes", "alt_ids")

    def __init__(self, id_: str, source: str, target: str, reference: str, notes: list[str] | None = None, alt_ids=()):
        self.id, self.source, self.target, self.reference = id_, source or "", target or "", reference or ""
        self.notes = [n for n in (notes or []) if n]
        self.alt_ids = tuple(alt_ids)


def placeholder_notes(text: str, order_hint: str = "") -> list[str]:
    toks = tokens(text)
    if not toks:
        return []
    hint = tokens(order_hint)
    if all(t in hint for t in toks):  # list them in the order of the reference text (usually English)
        toks.sort(key=hint.index)
    return ["Keep unchanged: " + " ".join(toks)]


def multiline_note(text: str) -> list[str]:
    return ["Multi-line text: keep the \\n line breaks."] if "\n" in text else []


def export_ui(repo: Repo, src: str, tgt: str, ref: str) -> tuple[list[Entry], str]:
    source_tree = load_json(repo.ui_file(src))
    reference = dict(flatten(load_json(repo.ui_file(ref)))) if repo.ui_file(ref).exists() else {}
    existing = dict(flatten(load_json(repo.ui_file(tgt)))) if repo.ui_file(tgt).exists() else {}
    keys = dict(flatten(source_tree))
    for key, text in reference.items():
        keys.setdefault(key, "")
    entries = []
    for key, text in keys.items():
        ref_text = reference.get(key, "")
        notes = []
        if key.endswith("_one"):
            notes.append("Singular form (count = 1).")
        elif key.endswith("_other"):
            notes.append("Plural form (count other than 1).")
        basis = text or ref_text
        if tokens(basis) and not re.search(r"[^\W\d_]", TOKEN_RE.sub("", basis)):
            notes.append("Formatting pattern only; normally copied as is.")
        notes += placeholder_notes(basis, ref_text) + multiline_note(basis)
        if not text:
            notes.insert(0, f"No {repo.name(src)} text yet: translate from the {repo.name(ref)} text.")
        entries.append(Entry(key, text, existing.get(key, ""), ref_text, notes))
    return entries, f"{UI_LOCALES}/{src}/common.json"


def export_server(repo: Repo, src: str, tgt: str, ref: str, warnings: list[str]) -> list[Entry]:
    existing_path = repo.server_file(tgt)
    existing = load_json(existing_path) if existing_path.exists() else {}
    entries = []
    for id_, texts, note in read_server_texts(repo.root, warnings):
        text, ref_text = texts.get(src, ""), texts.get(ref, "")
        basis = text or ref_text
        notes = [note] + placeholder_notes(basis, ref_text) + multiline_note(basis)
        entries.append(Entry(id_, text, existing.get(id_) or texts.get(tgt, ""), ref_text, notes))
    return entries


def export_office(repo: Repo, src: str, tgt: str, ref: str) -> list[Entry]:
    languages = set(repo.languages)
    entries = []
    for path in repo.config_files():
        doc = JsonDoc(path)
        for json_path, node in iter_localized(doc.root, languages):
            texts = node.value
            text, ref_text = texts.get(src, ""), texts.get(ref, "")
            if not text and not ref_text:
                continue
            basis = text or ref_text
            notes = placeholder_notes(basis, ref_text) + multiline_note(basis)
            if not text:
                notes.insert(0, f"No {repo.name(src)} text yet: translate from the {repo.name(ref)} text.")
            entries.append(Entry(f"{path.stem}:{json_path}", text, texts.get(tgt, ""), ref_text, notes))
    return entries


def export_templates(repo: Repo, src: str, tgt: str, ref: str) -> list[Entry]:
    templates = repo.templates()
    order = repo.event_order()
    max_segments = repo.sms_max_segments()
    sms = repo.catalog.get("sms", {})
    tgt_lang = repo.languages.get(tgt, {})
    if tgt_lang.get("script", "Latn") == "Latn":
        sms_note = (f"keep it short (the system sends at most {max_segments} SMS parts, about "
                    f"{max_segments * sms.get('gsm7MultiSegment', 153)} characters including the values that replace the "
                    f"placeholders; fewer if letters outside the basic Latin alphabet are used).")
    else:
        script = SCRIPT_NAMES.get(tgt_lang.get("script", ""), tgt_lang.get("script", ""))
        sms_note = (f"keep it short (the system sends at most {max_segments} SMS parts, about "
                    f"{max_segments * sms.get('ucs2MultiSegment', 67)} {script} characters including the values that "
                    f"replace the placeholders).")

    def find(lang: str, like: dict) -> dict | None:
        by_code = template_code_for(like["code"], like.get("language", ""), lang)
        for t in templates:
            if t.get("code") == by_code and t.get("language") == lang:
                return t
        for t in templates:
            if (t.get("language") == lang and t.get("event") == like.get("event") and t.get("channel") == like.get("channel")
                    and same_recipients(t, like)):
                return t
        return None

    sources = [t for t in templates if t.get("language") == src]
    # Reference-language messages that have no source-language version are offered too (translated from the reference).
    sources += [t for t in templates if t.get("language") == ref and find(src, t) is None]
    sources.sort(key=lambda t: (order.get(t.get("event"), 999), CHANNEL_ORDER.get(t.get("channel"), 9), templates.index(t)))

    first_for_event_channel: dict[tuple[str, str], str] = {}
    for t in templates:
        if t.get("language") == src:
            first_for_event_channel.setdefault((t.get("event"), t.get("channel")), t.get("code"))

    entries = []
    for t in sources:
        recipients = t.get("recipients", [])
        staff = [r for r in recipients if r != "complainant"]
        audience = "staff" if staff and len(staff) == len(recipients) else "the complainant and staff" if staff else "the complainant"
        channel = t.get("channel")
        if channel == "sms":
            what = f"SMS text message to {audience}: {sms_note}"
        elif channel == "email":
            what = f"Email to {audience}."
        else:
            what = "Notification shown to staff inside the system."
        is_source = t.get("language") == src
        ref_t = t if not is_source else find(ref, t)
        tgt_t = find(tgt, t)
        for part in ("subject", "body"):
            text = t.get(part) if is_source else ""
            ref_text = (ref_t or {}).get(part) or ""
            if part == "subject" and not (t.get("subject") or ref_text):
                continue
            basis = text or ref_text
            notes = [what]
            if not is_source:
                notes.insert(0, f"No {repo.name(src)} version of this message exists yet: translate from the {repo.name(ref)} text.")
            if part == "subject":
                notes.append("Subject line.")
            notes += placeholder_notes(basis, ref_text) + multiline_note(basis)
            alt = ()
            if is_source and first_for_event_channel.get((t.get("event"), channel)) == t.get("code"):
                alt = (f"{t.get('event')}.{channel}.{part}",)  # id used by earlier workbooks
            entries.append(Entry(f"{t['code']}.{part}", text or "", (tgt_t or {}).get(part) or "", ref_text, notes, alt))
    return entries


def export_language_name(repo: Repo, src: str, tgt: str, ref: str) -> list[Entry]:
    lang = repo.languages.get(tgt)
    if lang is None:
        return []
    # The source text is the language's name written in the source language (Amharic and English are known here).
    if src == "am":
        source_text = AMHARIC_NAMES.get(tgt, lang.get("nativeName", ""))
    elif src == "en":
        source_text = lang.get("name", "")
    else:
        source_text = lang.get("nativeName", "")
    ref_text = lang.get("name", "") if ref == "en" else AMHARIC_NAMES.get(tgt, "") if ref == "am" else ""
    native = lang.get("nativeName", "")
    current = native if native and native != source_text else ""
    note = (f"Name of the {lang.get('name', tgt)} language as shown in the language menu. "
            f"Please confirm the correct native name and spelling.")
    return [Entry(f"languages.{tgt}.nativeName", source_text, current, ref_text, [note])]


def build_instructions(repo: Repo, src: str, tgt: str, ref: str, with_previous: bool) -> dict:
    s_name, t_name, r_name = repo.name(src), repo.name(tgt), repo.name(ref)
    chain = repo.chain(tgt)
    fallback = chain[1] if len(chain) > 1 else ref
    en = [
        f'Translate each {s_name} text ("{src}") into {t_name} and write it in "{tgt}". Fill in only "{tgt}".',
        f'Do not change "{src}", "{ref}", the entry names (the text before each colon) or the file structure (quotes, commas, braces).',
        f'"{ref}" is the {r_name} original, given for reference when the {s_name} meaning is unclear. '
        f'If the {s_name} looks wrong, follow the {r_name} meaning and add a comment.',
        "Keep placeholders exactly as written, for example {{count}} or {ReferenceNumber}. Do not translate them; you may move "
        'them within the sentence. Entries that contain placeholders list them in "note".',
        "\\n is a line break. Keep it in multi-line texts such as emails and letters.",
        "Entries ending in _one and _other are the singular and plural forms of the same sentence.",
        f"Keep SMS texts short. Use the official {t_name} names of offices, directorates and laws where they exist.",
        f'If you are unsure, leave "{tgt}" empty: the system will show the {repo.name(fallback)} text instead. '
        'For questions or corrections, add a field "comment": "..." to the entry.',
        "Save the file as UTF-8.",
    ]
    if with_previous:
        en.append('Entries whose "note" starts with "New" are new. Entries whose "note" starts with "Changed since the previous '
                  'workbook" have a new source text: translate them again (the note shows the previous texts). The other filled-in '
                  "translations come from earlier work: correct them only if needed.")
    result = {"en": en}
    if src == "am":
        t_am, r_am, f_am = AMHARIC_NAMES.get(tgt, t_name), AMHARIC_NAMES.get(ref, r_name), AMHARIC_NAMES.get(fallback, fallback)
        am = [
            f'እያንዳንዱን የአማርኛ ጽሑፍ ("am") ወደ {t_am} ተርጉመው በ"{tgt}" ይጻፉ። "{tgt}"ን ብቻ ይሙሉ።',
            f'"am"ን፣ "{ref}"ን፣ የመግቢያ ስሞቹን (ከሁለት ነጥብ በፊት ያለውን ጽሑፍ) እና የፋይሉን አወቃቀር (ትምህርተ ጥቅሶች፣ ኮማዎች፣ ቅንፎች) አይለውጡ።',
            f'"{ref}" የ{r_am}ው መነሻ ጽሑፍ ነው፤ የአማርኛው ትርጉም ግልጽ ካልሆነ ለማጣቀሻ ቀርቧል። አማርኛው ስህተት መስሎ ከታየዎት በ{r_am}ው ትርጉም ይመሩ፤ አስተያየትም ያክሉ።',
            "በቅንፍ ውስጥ ያሉ ቦታ ያዢዎችን እንዳሉ ያቆዩ፤ ለምሳሌ {{count}} ወይም {ReferenceNumber}። አይተርጉሟቸው፤ በዓረፍተ ነገሩ ውስጥ ቦታቸውን ግን መቀየር ይችላሉ። "
            'ቦታ ያዢ ያላቸው መግቢያዎች በ"note" ውስጥ ይዘረዝሯቸዋል።',
            "\\n የመስመር መለያ ነው። እንደ ኢሜይልና ደብዳቤ ባሉ ባለ ብዙ መስመር ጽሑፎች ውስጥ እንዳለ ያቆዩት።",
            "በ_one እና በ_other የሚያልቁ መግቢያዎች የአንድ ዓረፍተ ነገር የነጠላና የብዙ ቁጥር ቅርጾች ናቸው።",
            f"የአጭር መልእክት (SMS) ጽሑፎችን አጭር ያድርጉ። የመሥሪያ ቤቶች፣ የዳይሬክቶሬቶችና የሕጎች ይፋዊ የ{t_am} ስያሜ ካለ እሱን ይጠቀሙ።",
            f'እርግጠኛ ካልሆኑ "{tgt}"ን ባዶ ይተዉት፤ ሥርዓቱ በምትኩ {f_am}ውን ያሳያል። ጥያቄ ወይም እርማት ካለዎት በመግቢያው ላይ "comment": "..." የሚል መስክ ያክሉ።',
            "ፋይሉን በUTF-8 ያስቀምጡ።",
        ]
        if with_previous:
            am.append('"note" በ"New" የሚጀምር መግቢያ አዲስ ነው። "note" በ"Changed since the previous workbook" የሚጀምር መግቢያ መነሻ ጽሑፉ ተቀይሯል፤ '
                      'እንደገና ይተርጉሙት (የቀድሞዎቹ ጽሑፎች በ"note" ውስጥ ይገኛሉ)። ሌሎቹ የተሞሉ ትርጉሞች ከቀድሞ ሥራ የመጡ ናቸው፤ አስፈላጊ ከሆነ ብቻ ያርሟቸው።')
        result["am"] = am
    return result


def apply_previous(sections: dict[str, list[Entry]], previous: dict, src: str, tgt: str, src_name: str) -> dict:
    stats = {"carriedOver": 0, "new": 0, "changed": 0, "removed": 0}
    prev_sections = previous.get("sections", {})
    for name, entries in sections.items():
        prev_entries = (prev_sections.get(name) or {}).get("entries", {}) or {}
        used = set()
        for e in entries:
            match_id = next((i for i in (e.id,) + e.alt_ids if i in prev_entries), None)
            if match_id is None:
                e.notes.insert(0, "New.")
                stats["new"] += 1
                continue
            used.add(match_id)
            prev = prev_entries[match_id]
            prev_source = prev.get(src) or ""
            prev_target = (prev.get(tgt) or "").strip() and prev.get(tgt)
            if prev_source != e.source:
                old_target = prev_target or e.target
                detail = f"Previous {src_name} text: «{prev_source}»." if prev_source else ""
                if old_target:
                    detail += f" Previous translation: «{old_target}»."
                e.notes.insert(0, ("Changed since the previous workbook. " + detail).strip())
                e.target = ""
                stats["changed"] += 1
            elif prev_target and not e.target:
                problem = token_problem(prev_target, e.source or e.reference)
                if problem:  # the import refused it: show it, but let the translator correct it
                    e.notes.insert(0, f"The previous translation was not applied ({problem}): «{prev_target}».")
                    stats["notCarriedOver"] = stats.get("notCarriedOver", 0) + 1
                else:
                    e.target = prev_target
                    stats["carriedOver"] += 1
        stats["removed"] += len([i for i in prev_entries if i not in used])
    return stats


SECTION_TEXT = {
    "ui": "Web application screens (buttons, menus, forms, messages)",
    "server": "Texts produced by the server (validation and error messages, report columns, export headings, case history, menu)",
    "notification-templates": 'SMS, email and in-app notification messages, as "<template code>.subject|body"',
}


def cmd_export(args) -> int:
    root = Path(args.root).resolve()
    repo = Repo(root, args.tenant)
    src, tgt, ref = args.source, args.target, args.reference
    for code in (src, tgt, ref):
        if code not in repo.languages:
            raise ToolError(f"Language '{code}' is not defined in {PLATFORM_FILE}")
    if tgt in (src, ref):
        raise ToolError("The target language must differ from the source and reference languages")
    warnings: list[str] = []

    ui_entries, ui_source = export_ui(repo, src, tgt, ref)
    sections = {
        "ui": ui_entries,
        "server": export_server(repo, src, tgt, ref, warnings),
        "office-configuration": export_office(repo, src, tgt, ref),
        "notification-templates": export_templates(repo, src, tgt, ref),
        "language-name": export_language_name(repo, src, tgt, ref),
    }

    previous_stats = None
    if args.previous:
        previous = load_json(Path(args.previous))
        pmeta = previous.get("meta", {})
        if pmeta.get("sourceLanguage", src) != src or pmeta.get("targetLanguage", tgt) != tgt:
            raise ToolError(f"The previous workbook is {pmeta.get('sourceLanguage')} → {pmeta.get('targetLanguage')}, "
                            f"not {src} → {tgt}")
        previous_stats = apply_previous(sections, previous, src, tgt, repo.name(src))
        previous_stats = {"file": Path(args.previous).name, "generatedOn": pmeta.get("generatedOn"), **previous_stats}

    tenant_name = repo.resolve(repo.tenant.get("name"), "en")
    short_name = repo.resolve(repo.tenant.get("shortName"), "en") or tenant_name
    texts = {
        **SECTION_TEXT,
        "office-configuration": (
            f"{short_name} office configuration (complaint types and categories, workflow stages and actions, statuses, lists, "
            "directorates, roles, checklists, documents, reports, holidays). The part before \":\" is the configuration file; "
            "the rest shows where the text is used."),
        "language-name": f"Name of the {repo.name(tgt)} language",
    }
    sources = {
        "ui": ui_source,
        "server": "src/backend/Gcmp.Application (ServerMessages.cs, ClientServices.cs, ComplaintSubmissionService.cs)",
        "office-configuration": f"configuration/tenants/{repo.tenant_id}/*.json",
        "notification-templates": f"configuration/tenants/{repo.tenant_id}/notifications.json",
        "language-name": PLATFORM_FILE,
    }

    all_entries = [e for entries in sections.values() for e in entries]
    meta = {
        "system": "Grievance and Complaint Management Platform (GCMP)",
        "tenant": f"{repo.tenant_id} ({tenant_name})",
        "sourceLanguage": src,
        "targetLanguage": tgt,
        "referenceLanguage": ref,
        "generatedOn": _dt.date.today().isoformat(),
        "totalEntries": len(all_entries),
        f"distinct{repo.name(src).replace(' ', '')}Texts": len({e.source for e in all_entries if e.source}),
        "entriesPerSection": {name: len(entries) for name, entries in sections.items()},
        "prefilledTranslations": sum(1 for e in all_entries if e.target),
    }
    if previous_stats:
        meta["previousWorkbook"] = previous_stats

    workbook = {
        "_instructions": build_instructions(repo, src, tgt, ref, bool(args.previous)),
        "meta": meta,
        "sections": {},
    }
    for name, entries in sections.items():
        out = {}
        for e in entries:
            item = {src: e.source, tgt: e.target, ref: e.reference}
            if e.notes:
                item["note"] = " ".join(e.notes)
            out[e.id] = item
        workbook["sections"][name] = {"title": texts[name], "source": sources[name], "entries": out}

    out_path = Path(args.out)
    write_text(out_path, json.dumps(workbook, ensure_ascii=False, indent=2) + "\n")
    for w in warnings:
        print(f"warning: {w}")
    print(f"Wrote {out_path} ({src} → {tgt}, reference {ref}): {len(all_entries)} entries")
    for name, entries in sections.items():
        print(f"  {name:24} {len(entries):5} entries, {sum(1 for e in entries if e.target):5} already translated")
    if previous_stats:
        print(f"  compared with {previous_stats['file']}: {previous_stats['new']} new, {previous_stats['changed']} changed, "
              f"{previous_stats['carriedOver']} translations carried over, {previous_stats['removed']} no longer used")
    return 0


# --------------------------------------------------------------------------------------------------
# Import
# --------------------------------------------------------------------------------------------------

class SectionResult:
    def __init__(self):
        self.applied = 0
        self.changed = 0
        self.empty = 0
        self.rejected: list[tuple[str, str]] = []
        self.warnings: list[str] = []


class Importer:
    def __init__(self, repo: Repo, workbook: dict):
        self.repo = repo
        self.meta = workbook.get("meta", {})
        self.src = self.meta.get("sourceLanguage")
        self.tgt = self.meta.get("targetLanguage")
        self.ref = self.meta.get("referenceLanguage", "en")
        if not self.src or not self.tgt:
            raise ToolError("The workbook has no meta.sourceLanguage / meta.targetLanguage")
        if self.tgt not in repo.languages:
            raise ToolError(f"Target language '{self.tgt}' is not defined in {PLATFORM_FILE}")
        self.workbook = workbook
        self.docs: dict[Path, JsonDoc] = {}
        self.new_files: dict[Path, str] = {}       # complete new content of files written by this tool
        self.text_edits: dict[Path, str] = {}      # other edited text files (i18n.ts)
        self.results = {name: SectionResult() for name in SECTIONS}
        self.comments: list[tuple[str, str, str]] = []

    def doc(self, path: Path) -> JsonDoc:
        if path not in self.docs:
            self.docs[path] = JsonDoc(path)
        return self.docs[path]

    def candidates(self, section: str):
        """Yields (id, translation, source text) for the filled-in entries of a section; counts empty ones."""
        sec = (self.workbook.get("sections", {}).get(section) or {}).get("entries", {}) or {}
        result = self.results[section]
        for id_, entry in sec.items():
            if not isinstance(entry, dict):
                result.rejected.append((id_, "the entry is not an object"))
                continue
            if entry.get("comment"):
                self.comments.append((section, id_, str(entry["comment"])))
            text = entry.get(self.tgt)
            if not isinstance(text, str) or not text.strip():
                result.empty += 1
                continue
            source = entry.get(self.src) or entry.get(self.ref) or ""
            problem = token_problem(text, source)
            if problem:
                result.rejected.append((id_, problem))
                continue
            yield id_, text, entry.get(self.src) or ""

    # -- ui ---------------------------------------------------------------------------------------
    def import_ui(self):
        result = self.results["ui"]
        source_path = self.repo.ui_file(self.src)
        source_tree = load_json(source_path)
        reference_tree = load_json(self.repo.ui_file(self.ref)) if self.repo.ui_file(self.ref).exists() else {}
        source_flat = dict(flatten(source_tree))
        desired: dict = {}
        accepted: list[tuple[list[str], str]] = []
        for id_, text, src_text in self.candidates("ui"):
            parts = resolve_dotted(source_tree, id_) or resolve_dotted(reference_tree, id_)
            if parts is None:
                result.rejected.append((id_, "unknown interface key"))
                continue
            if src_text and source_flat.get(id_, src_text) != src_text:
                result.warnings.append(f"{id_}: the {self.src} text has changed since the workbook was exported")
            node = desired
            for p in parts[:-1]:
                node = node.setdefault(p, {})
            node[parts[-1]] = text
            accepted.append((parts, text))
        if not accepted:
            return
        target_path = self.repo.ui_file(self.tgt)
        result.applied = len(accepted)
        if target_path.exists():
            before = dict(flatten(load_json(target_path)))
            doc = self.doc(target_path)
            self._merge(doc, doc.root, desired, "", result)
            result.changed = sum(1 for k, v in flatten(desired) if before.get(k) != v)
        else:
            # A new file: nested JSON in the order of the source file, only the translated keys.
            nl = line_ending_of(source_path)
            text = json.dumps(self._ordered_like(source_tree, desired), ensure_ascii=False, indent=2).replace("\n", nl)
            if read_text(source_path).endswith("\n"):
                text += nl
            self.new_files[target_path] = text
            result.changed = len(accepted)
        self._register_ui_language(result)

    @staticmethod
    def _ordered_like(order_tree: dict, values: dict) -> dict:
        out = {}
        for key, sub in order_tree.items():
            if key in values:
                v = values[key]
                out[key] = Importer._ordered_like(sub, v) if isinstance(v, dict) and isinstance(sub, dict) else v
        for key, v in values.items():
            if key not in out:
                out[key] = v
        return out

    def _merge(self, doc: JsonDoc, node: Node, desired: dict, path: str, result: SectionResult):
        missing = {}
        for key, value in desired.items():
            existing = node.member(key)
            if existing is None:
                missing[key] = value
            elif isinstance(value, dict):
                if existing.kind == "object":
                    self._merge(doc, existing, value, f"{path}{key}.", result)
                else:
                    result.rejected.append((f"{path}{key}", f"{doc.path.name} has a text here, the workbook has a group of texts"))
            elif existing.kind == "string":
                doc.set_member(node, key, value)
            else:
                result.rejected.append((f"{path}{key}", f"{doc.path.name} has a group of texts here, not a single text"))
        if missing:
            doc.add_members(node, missing)

    def _register_ui_language(self, result: SectionResult):
        """Makes the interface load the new resources: LOADERS in i18n.ts and uiResources in platform.json."""
        tgt = self.tgt
        i18n_path = self.repo.root / I18N_FILE
        try:
            text = self.text_edits.get(i18n_path) or read_text(i18n_path)
        except FileNotFoundError:
            result.warnings.append(f"{I18N_FILE} not found: register the '{tgt}' resources by hand")
        else:
            m = re.search(r"const LOADERS\b[^\n]*?=\s*\{(.*?)\r?\n\};", text, re.S)
            if not m:
                result.warnings.append(f"LOADERS map not found in {I18N_FILE}: register the '{tgt}' resources by hand")
            elif not re.search(r"^\s*['\"]?" + re.escape(tgt) + r"['\"]?\s*:", m.group(1), re.M):
                nl = "\r\n" if "\r\n" in text else "\n"
                key = tgt if re.fullmatch(r"[A-Za-z_$][\w$]*", tgt) else f"'{tgt}'"
                line = f"{key}: () => import('../../locales/{tgt}/common.json'),"
                loaders = list(re.finditer(r"^([ \t]*)[\w'\"$-]+\s*:\s*\(\)\s*=>\s*import\([^)]*\)[ \t]*,?",
                                           m.group(1), re.M))
                if loaders:
                    last = loaders[-1]
                    content = last.group(0).rstrip()
                    at = m.start(1) + last.start() + len(content)
                    addition = ("" if content.endswith(",") else ",") + nl + last.group(1) + line
                else:
                    at = m.end(1)
                    addition = nl + "  " + line
                self.text_edits[i18n_path] = text[:at] + addition + text[at:]
        platform = self.doc(self.repo.root / PLATFORM_FILE)
        lang_node = self._platform_language(platform)
        if lang_node is not None:
            platform.set_member(lang_node, "uiResources", True)

    def _platform_language(self, platform: JsonDoc, code: str | None = None) -> Node | None:
        code = code or self.tgt
        langs = platform.root.member("languages")
        for item in (langs.items if langs is not None and langs.kind == "array" else []):
            c = item.member("code") if item.kind == "object" else None
            if c is not None and c.value == code:
                return item
        return None

    # -- server -----------------------------------------------------------------------------------
    def import_server(self):
        result = self.results["server"]
        warnings: list[str] = []
        known = read_server_texts(self.repo.root, warnings)
        result.warnings += warnings
        order = [id_ for id_, _, _ in known]
        known_sources = {id_: texts.get(self.src, "") for id_, texts, _ in known}
        accepted = {}
        for id_, text, src_text in self.candidates("server"):
            if order and id_ not in known_sources:
                result.rejected.append((id_, "unknown server text id"))
                continue
            if src_text and known_sources.get(id_, src_text) != src_text:
                result.warnings.append(f"{id_}: the {self.src} text has changed since the workbook was exported")
            accepted[id_] = text
        if not accepted:
            return
        path = self.repo.server_file(self.tgt)
        existing = load_json(path) if path.exists() else {}
        merged = {**existing, **accepted}
        ordered = {k: merged[k] for k in order if k in merged}
        ordered.update({k: v for k, v in merged.items() if k not in ordered})
        nl = line_ending_of(path, line_ending_of(self.repo.root / PLATFORM_FILE))
        self.new_files[path] = json.dumps(ordered, ensure_ascii=False, indent=2).replace("\n", nl) + nl
        result.applied = len(accepted)
        result.changed = sum(1 for k, v in accepted.items() if existing.get(k) != v)

    # -- office configuration ---------------------------------------------------------------------
    def import_office(self):
        result = self.results["office-configuration"]
        languages = set(self.repo.languages)
        index: dict[str, dict[str, Node]] = {}
        for id_, text, src_text in self.candidates("office-configuration"):
            stem, sep, json_path = id_.partition(":")
            path = self.repo.tenant_dir / f"{stem}.json"
            if not sep or not path.exists():
                result.rejected.append((id_, "unknown configuration file"))
                continue
            doc = self.doc(path)
            if stem not in index:
                index[stem] = dict(iter_localized(doc.root, languages))
            node = index[stem].get(json_path)
            if node is None:
                result.rejected.append((id_, f"no translatable text at this place in {stem}.json"))
                continue
            if src_text and node.value.get(self.src, src_text) != src_text:
                result.warnings.append(f"{id_}: the {self.src} text has changed since the workbook was exported")
            result.applied += 1
            if doc.set_member(node, self.tgt, text):
                result.changed += 1
        if self.tgt not in self.repo.tenant.get("supportedLanguages", []) and result.applied:
            result.warnings.append(f"'{self.tgt}' is not in tenant.json supportedLanguages: users cannot choose it yet")

    # -- notification templates -------------------------------------------------------------------
    def import_templates(self):
        result = self.results["notification-templates"]
        path = self.repo.notifications_path
        doc = self.doc(path)
        templates_node = doc.root.member("templates")
        if templates_node is None or templates_node.kind != "array":
            result.warnings.append("notifications.json has no templates list")
            return
        nodes = [n for n in templates_node.items if n.kind == "object"]
        by_code = {n.value.get("code"): n for n in nodes}
        grouped: dict[str, dict] = {}
        for id_, text, src_text in self.candidates("notification-templates"):
            key, _, part = id_.rpartition(".")
            if part not in ("subject", "body") or not key:
                result.rejected.append((id_, "the id must end in .subject or .body"))
                continue
            group = grouped.setdefault(key, {"parts": {}, "ids": []})
            group["parts"][part] = (text, src_text)
            group["ids"].append(id_)

        new_items, new_values, created = [], [], set()
        for key, group in grouped.items():
            parts, ids = group["parts"], group["ids"]
            source = by_code.get(key)
            if source is None and "." in key:
                event, _, channel = key.rpartition(".")
                source = next((n for n in nodes if n.value.get("event") == event and n.value.get("channel") == channel
                               and n.value.get("language") == self.src), None)
            if source is None:
                for id_ in ids:
                    result.rejected.append((id_, "unknown template (no template with this code, or event.channel)"))
                continue
            s = source.value
            for part, (_, src_text) in parts.items():
                if src_text and (s.get(part) or "") != src_text and s.get("language") == self.src:
                    result.warnings.append(f"{key}.{part}: the {self.src} text has changed since the workbook was exported")
            code = template_code_for(s["code"], s.get("language", ""), self.tgt)
            if code in created:
                for id_ in ids:
                    result.rejected.append((id_, f"template {code} is translated twice in this workbook"))
                continue
            target = by_code.get(code)
            if target is None:
                target = next((n for n in nodes if n.value.get("language") == self.tgt and n.value.get("event") == s.get("event")
                               and n.value.get("channel") == s.get("channel") and same_recipients(n.value, s)), None)
            if target is not None and target.value.get("language") != self.tgt:
                for id_ in ids:
                    result.rejected.append((id_, f"template {code} exists but is not in language {self.tgt}"))
                continue
            current = target.value if target is not None else {}
            subject = parts["subject"][0] if "subject" in parts else current.get("subject")
            body = parts["body"][0] if "body" in parts else current.get("body")
            if body is None:
                for id_ in ids:
                    result.rejected.append((id_, "the body of this message is not translated; a new template needs it"))
                continue
            issues = self.repo.template_issues(s.get("event", ""), s.get("channel", ""), self.tgt, subject, body)
            if issues:
                for id_ in ids:
                    result.rejected.append((id_, "; ".join(issues)))
                continue
            if s.get("channel") == "sms":
                segments, chars, encoding = self.repo.sms_segments(body, self.tgt)
                if segments > self.repo.sms_max_segments():
                    result.warnings.append(f"{code}: needs {segments} SMS parts ({chars} {encoding} characters with sample values); "
                                           f"the maximum is {self.repo.sms_max_segments()}")
            result.applied += len(ids)
            if target is not None:
                for part, (text, _) in parts.items():
                    if doc.set_member(target, part, text):
                        result.changed += 1
                continue
            name = template_name_for(s.get("name", code), self.repo.name(s.get("language", "")), self.repo.name(self.tgt))
            value = {"code": code, "name": name, "event": s.get("event"), "channel": s.get("channel"), "language": self.tgt,
                     "recipients": list(s.get("recipients", []))}
            if subject is not None:
                value["subject"] = subject
            value["body"] = body
            new_items.append(self._template_block(doc, templates_node, value))
            new_values.append(value)
            created.add(code)
            result.changed += len(ids)
        if new_items:
            doc.append_raw_items(templates_node, new_items, new_values)

    @staticmethod
    def _template_block(doc: JsonDoc, templates_node: Node, t: dict) -> str:
        """Renders a template in the hand-written block style of notifications.json."""
        last = templates_node.items[-1]
        indent = doc.indent_at(last.start)
        inner = doc.indent_at(last.members[0][1]) if last.kind == "object" and last.members else indent + "  "
        nl = doc.nl
        head = ", ".join(f"{dumps(k)}: {doc.render(t[k], inner, True)}" for k in ("code", "name", "event", "channel", "language", "recipients"))
        lines = [f"{indent}{{", f"{inner}{head},"]
        if "subject" in t:
            lines.append(f"{inner}\"subject\": {dumps(t['subject'])},")
        lines.append(f"{inner}\"body\": {dumps(t['body'])}")
        lines.append(f"{indent}}}")
        return nl.join(lines)

    # -- language name ----------------------------------------------------------------------------
    def import_language_name(self):
        result = self.results["language-name"]
        platform = self.doc(self.repo.root / PLATFORM_FILE)
        for id_, text, _ in self.candidates("language-name"):
            m = re.fullmatch(r"languages\.([\w-]+)\.nativeName", id_)
            node = self._platform_language(platform, m.group(1)) if m else None
            if node is None:
                result.rejected.append((id_, "unknown language"))
                continue
            result.applied += 1
            if platform.set_member(node, "nativeName", text.strip()):
                result.changed += 1

    # -- run --------------------------------------------------------------------------------------
    def run(self):
        known = set(SECTIONS)
        for name in self.workbook.get("sections", {}):
            if name not in known:
                self.results.setdefault(name, SectionResult()).warnings.append(f"unknown section '{name}' ignored")
        self.import_ui()
        self.import_server()
        self.import_office()
        self.import_templates()
        self.import_language_name()

    def planned_files(self) -> list[tuple[Path, str, str]]:
        """[(path, new text, 'created'|'changed')] for every file whose content changes."""
        files = []
        for path, doc in self.docs.items():
            if doc.changed:
                files.append((path, doc.verify(), "changed"))
        for path, text in self.new_files.items():
            if path.exists():
                if read_text(path) != text:
                    json.loads(text)
                    files.append((path, text, "changed"))
            else:
                json.loads(text)
                files.append((path, text, "created"))
        for path, text in self.text_edits.items():
            if read_text(path) != text:
                files.append((path, text, "changed"))
        return files


def cmd_import(args) -> int:
    root = Path(args.root).resolve()
    workbook = load_json(Path(args.workbook))
    if not isinstance(workbook, dict) or "sections" not in workbook:
        raise ToolError("This file is not a translation workbook (no \"sections\")")
    tenant = args.tenant or str(workbook.get("meta", {}).get("tenant", "")).split(" ")[0]
    if not tenant:
        raise ToolError("The workbook does not name a tenant; use --tenant")
    repo = Repo(root, tenant)
    importer = Importer(repo, workbook)
    importer.run()

    rejected = sum(len(r.rejected) for r in importer.results.values())
    print(f"Workbook {args.workbook}: {importer.src} → {importer.tgt}, tenant {tenant}"
          + ("  [dry run: nothing is written]" if args.dry_run else ""))
    print(f"  {'section':24} {'applied':>8} {'changed':>8} {'empty':>8} {'rejected':>9}")
    for name, r in importer.results.items():
        print(f"  {name:24} {r.applied:8} {r.changed:8} {r.empty:8} {len(r.rejected):9}")
    for name, r in importer.results.items():
        for id_, reason in r.rejected:
            print(f"rejected  [{name}] {id_}: {reason}")
    for name, r in importer.results.items():
        for w in r.warnings:
            print(f"warning   [{name}] {w}")
    for section, id_, comment in importer.comments:
        print(f"comment   [{section}] {id_}: {comment}")

    files = importer.planned_files()
    if rejected and not args.allow_partial:
        print(f"{rejected} entr{'y was' if rejected == 1 else 'ies were'} rejected. No file was changed: correct the workbook, "
              "or run again with --allow-partial to apply the other entries.")
        return 1
    if not files:
        print("The repository already contains these translations; no file changes.")
        return 0
    for path, text, how in files:
        rel = path.relative_to(root) if path.is_relative_to(root) else path
        if args.dry_run:
            print(f"would be {how}: {rel}")
        else:
            write_text(path, text)
            print(f"{how}: {rel}")
    return 0


# --------------------------------------------------------------------------------------------------

def main(argv=None) -> int:
    try:
        sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    except (AttributeError, ValueError):
        pass
    default_root = Path(__file__).resolve().parent.parent
    parser = argparse.ArgumentParser(description="Export and import GCMP translation workbooks.")
    sub = parser.add_subparsers(dest="command", required=True)

    ex = sub.add_parser("export", help="write a workbook with the texts to translate")
    ex.add_argument("--tenant", required=True, help="tenant folder under configuration/tenants, e.g. harari-ag")
    ex.add_argument("--source", required=True, help="language translators translate from, e.g. am")
    ex.add_argument("--target", required=True, help="language to translate into, e.g. har")
    ex.add_argument("--reference", default="en", help="extra language shown for reference (default en)")
    ex.add_argument("--out", required=True, help="workbook file to write")
    ex.add_argument("--previous", help="earlier workbook: carry over its translations of unchanged texts and mark new/changed ones")
    ex.add_argument("--root", default=str(default_root), help="repository root (default: this script's repository)")
    ex.set_defaults(func=cmd_export)

    im = sub.add_parser("import", help="apply the translations of a filled workbook to the repository")
    im.add_argument("--workbook", required=True, help="filled workbook")
    im.add_argument("--tenant", help="tenant (default: from the workbook)")
    im.add_argument("--dry-run", action="store_true", help="check and report only; write nothing")
    im.add_argument("--allow-partial", action="store_true", help="apply the valid entries even if some are rejected")
    im.add_argument("--root", default=str(default_root), help="repository root (default: this script's repository)")
    im.set_defaults(func=cmd_import)

    args = parser.parse_args(argv)
    try:
        return args.func(args)
    except ToolError as e:
        print(f"error: {e}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
