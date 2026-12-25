# 驗證指南：專案骨架

實際指令以 `CLAUDE.md` 為準。以下都在 repo 根目錄執行。

## 前置條件

macOS（Apple Silicon）、.NET SDK 10.0.4xx。打包另外需要 Xcode Command Line Tools。

## 自動驗證

| 情境 | 指令 | 預期結果 |
|---|---|---|
| 建置 | `dotnet build` | 0 錯誤、0 警告 |
| 全部測試 | `dotnet test` | 全部通過 |
| 單一測試 | `dotnet test --filter "FullyQualifiedName~UlidTests"` | 只執行該類別 |
| Windows 版 | `scripts/build-windows.sh` | `win-arm64`、`win-x64` 都是 0 錯誤、0 警告 |
| 打包 | `scripts/build-app.sh` | 產生 `artifacts/EzAccounting.app`，簽章驗證通過 |

## 實機驗證（使用打包好的程式）

先指定測試用的資料位置，避免碰到正式資料：

```bash
open --env EZACCOUNTING_DATA_DIR="$PWD/artifacts/dev-data" artifacts/EzAccounting.app
```

| # | 操作 | 預期結果 |
|---|---|---|
| 1 | 在 Finder 雙擊 `EzAccounting.app` | 3 秒內出現主視窗，Dock 與選單列顯示 EzAccounting |
| 2 | 第一次啟動 | 顯示資料庫已就緒、版本 1，資料位置正確 |
| 3 | 縮到最小、放大、全螢幕 | 內容沒有裁切或重疊 |
| 4 | 切換系統深色與淺色外觀 | 不必重開就跟著改變，文字清楚 |
| 5 | 在「中文輸入測試」以注音輸入 | 組字、選字、送出都正常 |
| 6 | 按「開啟資料夾」 | Finder 開啟資料所在位置 |
| 7 | 用文字檔取代資料庫後啟動 | 顯示中文錯誤與資料位置，原檔沒有被改動；換回正確檔案後按「重試」可恢復 |

資料表與升級規則見 [data-model.md](data-model.md) 與 [contracts/storage.md](contracts/storage.md)。
