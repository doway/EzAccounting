#!/usr/bin/env python3
"""由 macOS 的圖示產生 Windows 的 AppIcon.ico。只有更換圖示時才需要執行，而且要先執行 packaging/macos/make-icon.swift：
  python3 packaging/windows/make-icon.py

需要 Pillow。macOS 的圖示四周有留白，在 Windows 會比其他程式小，所以裁掉。
"""
import subprocess
import tempfile
from pathlib import Path

from PIL import Image

root = Path(__file__).resolve().parent.parent.parent
sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]

with tempfile.TemporaryDirectory() as folder:
    iconset = Path(folder) / "AppIcon.iconset"
    subprocess.run(["iconutil", "-c", "iconset", root / "packaging/macos/AppIcon.icns", "-o", iconset], check=True)
    with Image.open(iconset / "icon_512x512@2x.png") as image:
        # 圖樣在 1024 × 1024 的 100 到 924
        tile = image.convert("RGBA").crop((84, 84, 940, 940))

images = [tile.resize((size, size), Image.Resampling.LANCZOS) for size in sizes]
images[-1].save(root / "src/EzAccounting.Desktop/Assets/AppIcon.ico", sizes=[(size, size) for size in sizes], append_images=images[:-1])
