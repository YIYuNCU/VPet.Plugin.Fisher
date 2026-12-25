#!/usr/bin/env python3
"""Apply docs/1.1.0/texts.json (authored by yapi-gemini/gemini-helium) to C# catalog and four language packs."""
import json
import os

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TEXTS = os.path.join(ROOT, "docs", "1.1.0", "texts.json")
GEN = os.path.join(ROOT, "VPet.Plugin.Fisher", "Multiplayer", "MatchItemTexts.cs")
LANGS = ["zh-Hans", "zh-Hant", "en", "ja"]
LANG_DIR = os.path.join(ROOT, "VPet.Plugin.Fisher", "1350_桌宠钓鱼日记", "lang")


def cs_escape(s):
    return s.replace("\\", "\\\\").replace('"', '\\"').replace("\r", "").replace("\n", "\\n")


def main():
    data = json.load(open(TEXTS, encoding="utf-8-sig"))
    items = data["items"]
    assert len(items) == 25
    lines = []
    lines.append("using System;")
    lines.append("using System.Collections.Generic;")
    lines.append("")
    lines.append("namespace VPet.Plugin.Fisher;")
    lines.append("")
    lines.append("// Generated from docs/1.1.0/texts.json (authored by the yapi-gemini/gemini-helium text pass).")
    lines.append("// Keys are simplified Chinese source strings resolved through the four language packs.")
    lines.append("internal static class MatchItemTexts")
    lines.append("{")
    lines.append("    static readonly Dictionary<string, (string Name, string Description)> Texts = new(StringComparer.Ordinal)")
    lines.append("    {")
    for item in items:
        zh = item["name"]["zh-Hans"]
        desc = item["description"]["zh-Hans"]
        lines.append(f'        ["{cs_escape(item["id"])}"] = ("{cs_escape(zh)}", "{cs_escape(desc)}"),')
    lines.append("    };")
    lines.append("")
    lines.append("    public static string Name(string id) => Texts.TryGetValue(id ?? \"\", out var t) ? t.Name : id ?? \"\";")
    lines.append("    public static string Description(string id) => Texts.TryGetValue(id ?? \"\", out var t) ? t.Description : \"\";")
    lines.append("}")
    lines.append("")
    lines.append("internal static class MatchStoryTexts")
    lines.append("{")
    lines.append(f'    public const string Title = "{cs_escape(data["story"]["title"]["zh-Hans"])}";')
    lines.append(f'    public const string UnlockHint = "{cs_escape(data["story"]["unlock_hint"]["zh-Hans"])}";')
    lines.append("    public static readonly string[] Lines =")
    lines.append("    [")
    for line in data["story"]["lines"]:
        lines.append(f'        "{cs_escape(line["zh-Hans"])}",')
    lines.append("    ];")
    lines.append("}")
    lines.append("")
    lines.append("internal static class MatchOnlineTexts")
    lines.append("{")
    lines.append(f'    public const string ModeName = "{cs_escape(data["online_name"]["zh-Hans"])}";')
    online_ui = data.get("online_ui", {})
    field_names = {
        "local_mode": "LocalMode",
        "online_mode": "OnlineMode",
        "backpack": "Backpack",
        "open_home": "OpenHome",
        "visitor_hint": "VisitorHint",
        "main_tagline": "Tagline",
        "main_hint": "MainHint",
        "shop_intro": "ShopIntro",
        "backpack_intro": "BackpackIntro",
        "guide_title": "GuideTitle",
        "guide_note": "GuideNote",
        "carry_count_item": "CarryCountItem",
        "owned_count": "OwnedCount",
        "open_visitor": "OpenVisitor",
        "visitor_unavailable": "VisitorUnavailable",
    }
    for field, prop in field_names.items():
        if field in online_ui:
            lines.append(f'    public const string {prop} = "{cs_escape(online_ui[field]["zh-Hans"])}";')
    steps = online_ui.get("guide_steps", [])
    lines.append("    public static readonly string[] GuideSteps =")
    lines.append("    [")
    for step in steps:
        lines.append(f'        "{cs_escape(step["zh-Hans"])}",')
    lines.append("    ];")
    lines.append("}")
    lines.append("")
    open(GEN, "w", encoding="utf-8", newline="\n").write("\n".join(lines))

    entries = []  # (zh-Hans source key, {lang: value})
    online_name = data["online_name"]
    entries.append((online_name["zh-Hans"], online_name))
    entries.append((data["story"]["title"]["zh-Hans"], data["story"]["title"]))
    entries.append((data["story"]["unlock_hint"]["zh-Hans"], data["story"]["unlock_hint"]))
    for line in data["story"]["lines"]:
        entries.append((line["zh-Hans"], line))
    for item in items:
        entries.append((item["name"]["zh-Hans"], item["name"]))
        entries.append((item["description"]["zh-Hans"], item["description"]))
    for key, vals in data["ui"].items():
        entries.append((key, {"zh-Hans": key, **vals}))
    for field, vals in data.get("online_ui", {}).items():
        if isinstance(vals, dict):
            entries.append((vals["zh-Hans"], vals))
        elif field == "guide_steps":
            for step in vals:
                entries.append((step["zh-Hans"], step))

    retired = set(data.get("retired", []))

    for lang in LANGS:
        path = os.path.join(LANG_DIR, lang + ".lps")
        raw = open(path, "rb").read()
        bom = raw.startswith(b"\xef\xbb\xbf")
        text = raw.decode("utf-8-sig")
        newline = "\r\n" if "\r\n" in text else "\n"
        existing = set()
        kept_lines = []
        removed = 0
        for row in text.splitlines():
            if "#" in row and row.endswith(":|"):
                k = row.split("#", 1)[0]
                if k in retired:
                    removed += 1
                    continue
                existing.add(k)
            kept_lines.append(row)
        added = 0
        out_lines = []
        for key, vals in entries:
            if any(c in key for c in "\r\n#|"):
                raise SystemExit("bad key: " + repr(key))
            if key in existing:
                continue
            value = vals.get(lang, "")
            if not value:
                raise SystemExit(f"missing {lang} for {key.splitlines()[0]}")
            value = value.replace("\r", "").replace("\n", " ")
            if "|" in value:
                raise SystemExit("bad value for " + key)
            out_lines.append(f"{key}#{value}:|")
            existing.add(key)
            added += 1
        all_lines = kept_lines + out_lines
        while all_lines and all_lines[-1] == "":
            all_lines.pop()
        out_text = newline.join(all_lines) + newline
        open(path, "wb").write((b"\xef\xbb\xbf" if bom else b"") + out_text.encode("utf-8"))
        print(f"{lang}: -{removed} +{added}")
    print("generated", os.path.relpath(GEN, ROOT))


if __name__ == "__main__":
    main()
