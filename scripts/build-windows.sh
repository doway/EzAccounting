#!/bin/bash
# 確認同一套程式能建置出 Windows 版。只檢查 0 錯誤、0 警告，沒有在 Windows 上執行。
set -uo pipefail

root="$(cd "$(dirname "$0")/.." && pwd)"
runtimes=(win-arm64 win-x64)
pids=()

# 各自使用獨立的 artifacts-path：平行建置若共用 obj 會互相覆蓋
mkdir -p "$root/artifacts"
for runtime in "${runtimes[@]}"; do
  dotnet publish "$root/src/EzAccounting.Desktop/EzAccounting.Desktop.csproj" -c Release -r "$runtime" --self-contained \
    --artifacts-path "$root/artifacts/$runtime" -o "$root/artifacts/$runtime/app" -warnaserror \
    >"$root/artifacts/$runtime.log" 2>&1 &
  pids+=($!)
done

status=0
for i in "${!runtimes[@]}"; do
  if wait "${pids[$i]}" && [[ -f "$root/artifacts/${runtimes[$i]}/app/EzAccounting.exe" ]]; then
    echo "${runtimes[$i]}：成功，0 錯誤、0 警告"
  else
    echo "${runtimes[$i]}：失敗" >&2
    cat "$root/artifacts/${runtimes[$i]}.log" >&2
    status=1
  fi
done
exit $status
