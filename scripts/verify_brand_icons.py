"""Verify FastAction icons have clean, transparent corners (no white filler or dots).

Used by CI to keep WinGet/Store-style icons compliant with transparent rounded
assets (Microsoft unplated / tray icon expectations).
"""

from __future__ import annotations

import sys
from pathlib import Path

from PIL import Image

REPO = Path(__file__).resolve().parent.parent
ASSETS = REPO / "src" / "FastAction" / "Assets"
BRAND = ASSETS / "Brand"

REQUIRED = [
    "mark-16.png",
    "mark-32.png",
    "mark-64.png",
    "mark-256.png",
    "tray-32.png",
    "tray-32-light.png",
]


# Every dark icon Windows can show, including each size inside the .ico.
DARK_ICONS = [
    *sorted(p for p in BRAND.glob("*.png") if not p.stem.endswith("-light")),
    ASSETS / "StoreLogo.png",
    *sorted(ASSETS.glob("Square*.png")),
    *sorted(ASSETS.glob("LockScreenLogo*.png")),
]


def edge_ok(im: Image.Image) -> tuple[bool, str]:
    """The outer 10% is dark shell only; anything light there shows as white dots."""
    im = im.convert("RGBA")
    w, h = im.size
    band = max(1, round(min(w, h) * 0.1))
    light = 0
    for y in range(h):
        for x in range(w):
            if band <= x < w - band and band <= y < h - band:
                continue
            r, g, b, a = im.getpixel((x, y))
            if a > 8 and min(r, g, b) > 70:
                light += 1
    return light == 0, f"{light} light edge pixels" if light else "ok"


def corner_ok(path: Path) -> tuple[bool, str]:
    im = Image.open(path).convert("RGBA")
    w, h = im.size
    samples = [
        im.getpixel((0, 0)),
        im.getpixel((w - 1, 0)),
        im.getpixel((0, h - 1)),
        im.getpixel((w - 1, h - 1)),
    ]
    for rgba in samples:
        r, g, b, a = rgba
        if a != 0:
            return False, f"opaque corner rgba={rgba}"
        if r > 200 and g > 200 and b > 200:
            return False, f"light RGB left in corner rgba={rgba}"
    return True, "ok"


def main() -> int:
    failed = False
    for name in REQUIRED:
        path = BRAND / name
        if not path.exists():
            print(f"FAIL {name}: missing")
            failed = True
            continue
        ok, detail = corner_ok(path)
        print(f"{'PASS' if ok else 'FAIL'} {name}: {detail}")
        failed = failed or not ok

    edges = [(path.name, Image.open(path)) for path in DARK_ICONS]
    ico = Image.open(ASSETS / "AppIcon.ico")
    edges += [
        (f"AppIcon.ico {w}x{h}", ico.ico.getimage((w, h))) for w, h in sorted(ico.info["sizes"])
    ]
    for name, image in edges:
        ok, detail = edge_ok(image)
        print(f"{'PASS' if ok else 'FAIL'} edge {name}: {detail}")
        failed = failed or not ok

    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
