#!/usr/bin/env python3
"""Validate the static Arabic/English fallback catalog used by MainWindow."""
from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
XAML = ROOT / "src/Flafyo.App/MainWindow.xaml"
CODE = ROOT / "src/Flafyo.App/MainWindow.xaml.cs"

# Brand marks, language names, and deliberately bilingual technical labels.
EXEMPT = {
    "FLAFYO", "GAME TRANSLATOR", "العربية", "English",
    "FLAFYO  /  GAME TRANSLATOR", "OCR · Offline · Overlay",
    "CTRL  +  ALT  +  T", "01  /  LIVE OCR", "02  /  OFFLINE",
    "03  /  GAME LIBRARY", "FLAFYO ISLAND", "COMING SOON",
}

def main() -> int:
    xaml = XAML.read_text(encoding="utf-8")
    code = CODE.read_text(encoding="utf-8")

    pairs = re.findall(r'\["([^"]+)"\]\s*=\s*"([^"]*)"', code)
    if not pairs:
        print("ERROR: no UI localization pairs found")
        return 1

    reverse: dict[str, list[str]] = {}
    for source, translated in pairs:
        reverse.setdefault(translated, []).append(source)
    duplicates = {value: keys for value, keys in reverse.items() if len(keys) > 1}
    if duplicates:
        for value, keys in duplicates.items():
            print(f"ERROR: duplicate English translation {value!r}: {keys}")
        return 1

    static_values = {
        value for value in re.findall(r'\b(?:Text|Content|Header|ToolTip)="([^"]+)"', xaml)
        if "{" not in value
    }
    missing = sorted(static_values - {source for source, _ in pairs} - EXEMPT)
    if missing:
        print("ERROR: static XAML strings missing English translations:")
        for value in missing:
            print(f"  - {value}")
        return 1

    print(f"UI localization validation passed: {len(pairs)} unique entries; "
          f"{len(static_values)} static XAML strings checked.")
    return 0

if __name__ == "__main__":
    raise SystemExit(main())
