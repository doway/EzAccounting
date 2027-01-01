#!/usr/bin/env python3
"""列出打包進程式的套件與 .NET 執行環境的授權全文。用法：third-party-notices.py <osx-arm64 或 win-x64> <project.assets.json> <輸出檔>

套件本身附有授權檔時使用該檔案，沒有時使用 packaging/licenses/ 裡從原始專案取得的檔案；兩者都沒有就失敗。
"""
import json
import re
import sys
from pathlib import Path

LICENSES = Path(__file__).resolve().parent.parent / "packaging" / "licenses"


def shipped_packages(assets, runtime):
    """執行時會用到的套件，以及自帶的 .NET 執行環境。"""
    target = next(value for key, value in assets["targets"].items() if key.endswith("/" + runtime))
    for key, item in target.items():
        files = [*item.get("runtime", {}), *item.get("native", {})]
        if item["type"] == "package" and any(not name.endswith("_._") for name in files):
            yield tuple(key.split("/"))
    for framework in assets["project"]["frameworks"].values():
        for pack in framework.get("downloadDependencies", []):
            if pack["name"].startswith("Microsoft.NETCore.App.Runtime."):
                yield pack["name"], re.match(r"\[([^,\]]+)", pack["version"]).group(1)


def license_text(name, version, folders):
    folder = next((path for path in (Path(root) / name.lower() / version for root in folders) if path.is_dir()), None)
    if folder is None:
        sys.exit(f"找不到套件 {name} {version}")
    bundled = sorted(path for path in folder.iterdir() if re.match(r"(licen[sc]e|third-?party-?notices)(\.|$)", path.name, re.I))
    kept = [path for path in LICENSES.glob("*.txt") if name == path.stem or name.startswith(path.stem + ".")]
    texts = bundled if any(path.name.lower().startswith("licen") for path in bundled) else [*kept, *bundled]
    if not texts:
        sys.exit(f"套件 {name} {version} 沒有授權檔，請從原始專案取得並放進 packaging/licenses/")
    return "\n\n".join(path.read_text(encoding="utf-8-sig").replace("\r\n", "\n").strip() for path in texts)


def main(runtime, assets_path, output):
    assets = json.loads(Path(assets_path).read_text(encoding="utf-8"))
    names_by_text = {}
    for name, version in sorted(set(shipped_packages(assets, runtime)), key=lambda item: item[0].lower()):
        names_by_text.setdefault(license_text(name, version, assets["packageFolders"]), []).append(f"{name} {version}")
    if not any("Microsoft.NETCore.App.Runtime." in name for names in names_by_text.values() for name in names):
        sys.exit("找不到自帶的 .NET 執行環境")
    line = "=" * 80
    parts = ["EzAccounting 使用以下第三方軟體，各自適用下列授權。EzAccounting 本身採用 GPL-3.0，見 LICENSE.txt。"]
    parts += [f"{line}\n" + "\n".join(names) + f"\n{line}\n\n{text}" for text, names in names_by_text.items()]
    Path(output).write_text("\n\n\n".join(parts) + "\n", encoding="utf-8")
    print(f"第三方授權聲明：{sum(map(len, names_by_text.values()))} 個套件")


if __name__ == "__main__":
    main(*sys.argv[1:])
