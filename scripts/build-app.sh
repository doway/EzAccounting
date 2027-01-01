#!/bin/bash
# 打包成可在 Finder 雙擊開啟的 artifacts/EzAccounting.app（Apple Silicon、內含執行環境、臨時簽章）。
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
project="$root/src/EzAccounting.Desktop/EzAccounting.Desktop.csproj"
work="$root/artifacts/osx-arm64"
app="$root/artifacts/EzAccounting.app"

rm -rf "$work/app"
# 使用獨立的 artifacts-path，不影響一般建置的 bin 與 obj
dotnet publish "$project" -c Release -r osx-arm64 --self-contained \
  -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:DebugType=embedded \
  --artifacts-path "$work" -o "$work/app"

rm -rf "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp -R "$work/app/" "$app/Contents/MacOS/"
cp "$root/packaging/macos/AppIcon.icns" "$app/Contents/Resources/"
cp "$root/packaging/macos/Info.plist" "$app/Contents/"

# 散布時必須附上本程式與第三方軟體的授權
cp "$root/LICENSE" "$app/Contents/Resources/LICENSE.txt"
"$root/scripts/third-party-notices.py" osx-arm64 "$work/obj/EzAccounting.Desktop/project.assets.json" "$app/Contents/Resources/THIRD-PARTY-NOTICES.txt"
# 「關於」會用文字編輯器開啟這兩個檔案，設成唯讀以免改到而讓簽章失效
chmod 444 "$app/Contents/Resources/LICENSE.txt" "$app/Contents/Resources/THIRD-PARTY-NOTICES.txt"

# macOS 的版本號最多三段
version="$(dotnet msbuild "$project" -getProperty:Version | cut -d. -f1-3)"
plutil -replace CFBundleShortVersionString -string "$version" "$app/Contents/Info.plist"
plutil -replace CFBundleVersion -string "$version" "$app/Contents/Info.plist"
plutil -replace NSHumanReadableCopyright -string "$(dotnet msbuild "$project" -getProperty:Copyright)" "$app/Contents/Info.plist"

# 先簽內部檔案，最後簽整個程式；不使用 codesign --deep
find "$app/Contents/MacOS" -type f ! -name EzAccounting -exec codesign --force --sign - {} +
codesign --force --sign - "$app"
codesign --verify --strict --deep "$app"

echo "完成：${app}（版本 ${version}）"
