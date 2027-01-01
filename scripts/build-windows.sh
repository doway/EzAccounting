#!/bin/bash
# 打包成 Windows 11 x64 可以直接開啟的 artifacts/windows/EzAccounting-windows-x64.zip（內含執行環境、沒有簽章），並產生核對碼。
# 可以在 macOS 執行；有沒有辦法在 Windows 開啟，由 .github/workflows/build.yml 檢查。
set -euo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
project="$root/src/EzAccounting.Desktop/EzAccounting.Desktop.csproj"
work="$root/artifacts/win-x64"
app="$work/app"
output="$root/artifacts/windows"
archive="EzAccounting-windows-x64.zip"

rm -rf "$app" "$output"
# 使用獨立的 artifacts-path，不影響一般建置的 bin 與 obj。
# 原生函式庫也放進執行檔：直接在壓縮檔裡開啟時，Windows 只會取出執行檔
dotnet publish "$project" -c Release -r win-x64 --self-contained -warnaserror \
  -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:DebugType=embedded -p:IncludeNativeLibrariesForSelfExtract=true \
  --artifacts-path "$work" -o "$app"

# 原生函式庫附的除錯檔有 100 MB，使用者用不到
find "$app" -name '*.pdb' -delete
# 確認沒有漏掉應該放進執行檔的檔案
if [[ "$(ls "$app")" != "EzAccounting.exe" ]]; then
  echo "除了 EzAccounting.exe 還有其他檔案：" >&2
  ls "$app" >&2
  exit 1
fi

# 散布時必須附上本程式與第三方軟體的授權。記事本以換行字元 LF 也能正確顯示
cp "$root/LICENSE" "$app/LICENSE.txt"
"$root/scripts/third-party-notices.py" win-x64 "$work/obj/EzAccounting.Desktop/project.assets.json" "$app/THIRD-PARTY-NOTICES.txt"

mkdir -p "$output"
(cd "$app" && zip -q -X "$output/$archive" EzAccounting.exe LICENSE.txt THIRD-PARTY-NOTICES.txt)
(cd "$output" && shasum -a 256 "$archive" >"$archive.sha256")

echo "完成：$output/${archive}（$(($(stat -f %z "$output/$archive" 2>/dev/null || stat -c %s "$output/$archive") / 1000000)) MB）"
