#!/usr/bin/env python3
"""Convert the app .ico into a PNG (Linux) and/or .icns (macOS).

Usage: make-icons.py <input.ico> [--png out.png] [--icns out.icns]
Requires Pillow.
"""
import argparse
from PIL import Image

parser = argparse.ArgumentParser()
parser.add_argument("ico")
parser.add_argument("--png")
parser.add_argument("--icns")
args = parser.parse_args()

ico = Image.open(args.ico)
sizes = sorted(ico.info.get("sizes", {ico.size}))
ico.size = sizes[-1]  # pick the largest embedded frame
img = ico.convert("RGBA")
if img.width != img.height:
    raise SystemExit(f"icon is not square: {img.size}")
if img.width < 512:
    img = img.resize((512, 512), Image.LANCZOS)  # upscale so icns/png look sane

if args.png:
    img.save(args.png, "PNG")
if args.icns:
    img.save(args.icns, "ICNS")
