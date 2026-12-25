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
| 1 | 第一次啟動 | 3 秒內可以操作；顯示資料庫已就緒、版本 1、測試用的資料位置 |
| 2 | 縮到最小、放大、全螢幕 | 內容沒有裁切或重疊 |
| 3 | 切換系統深色與淺色外觀 | 不必重開就跟著改變，文字清楚 |
| 4 | 在設定引導的「公司名稱」或傳票的「說明」以注音輸入（原本的測試欄位已在 #4 移除） | 組字、選字、送出都正常 |
| 5 | 看左上角的 EzAccounting 選單，試 ⌘H 與 ⌘Q | 選單是中文，可以隱藏與結束程式 |
| 6 | 按「開啟資料夾」 | Finder 開啟資料所在位置 |
| 7 | 用文字檔取代資料庫後啟動 | 顯示中文錯誤與資料位置，原檔沒有被改動；換回正確檔案後按「重試」可恢復 |
| 8 | 最後才做：在 Finder 雙擊 `EzAccounting.app` | 主視窗開啟，Dock 與選單列顯示 EzAccounting |

第 8 項不會套用測試用的資料位置，會建立正式的 `~/Library/Application Support/EzAccounting`。
如果之後在合併前又修改了 `0001` 腳本，這個資料庫會因為指紋不符而無法開啟；當時裡面還沒有任何帳務資料，移除該資料夾即可。

資料表與升級規則見 [data-model.md](data-model.md) 與 [contracts/storage.md](contracts/storage.md)。
