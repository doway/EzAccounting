#!/bin/bash
# 執行教學腳本並存下 Mac 章節的畫面：docs/tutorial/record-mac.sh <錄製資料夾>
# 畫面會出現檔案路徑，所以示範資料放在暫時的磁碟映像檔「示範資料」裡，錄完就卸載並刪除。
set -euo pipefail
cd "$(dirname "$0")/../.."
output=$(mkdir -p "$1" && cd "$1" && pwd)
volume=/Volumes/示範資料
[ -e "$volume" ] && { echo "已經有名為「示範資料」的磁碟，請先卸載。" >&2; exit 1; }

image=$(mktemp -d)/demo.sparseimage
hdiutil create -quiet -size 500m -type SPARSE -fs APFS -volname 示範資料 "$image"
hdiutil attach -quiet -nobrowse "$image"
trap 'hdiutil detach -quiet "$volume"; rm -r "$(dirname "$image")"' EXIT

dotnet build -v quiet
mkdir -p "$volume/公司文件"
TMPDIR=$volume EZACCOUNTING_TUTORIAL_DIR=$output EZACCOUNTING_TUTORIAL_FILES=$volume/公司文件 \
  dotnet test --no-build --filter "FullyQualifiedName~MacChaptersTests"
rm -rf "$output/申報檔"
cp -R "$volume/公司文件/營業稅申報" "$output/申報檔"
