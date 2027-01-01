# 實作計畫：Windows 版（第一版）

**分支**：`009-windows-version` | **日期**：2027-01-01 | **規格**：[spec.md](./spec.md)

## 摘要

沿用同一套程式。修正評估時發現的問題，把只有一種系統才有的文字與功能分開，並在同一次發佈同時提供 macOS 與 Windows 的檔案。沒有資料庫變更。

## 技術背景

- **相依**：沒有新增套件
- **資料儲存**：不變，沒有新的升級腳本
- **測試**：既有測試在 macOS 與 Windows 都執行；兩種系統各產生一份備份，互相還原
- **平台**：macOS Apple Silicon、Windows 11 x64
- **實機測試**：「Windows 11 精簡版」虛擬機（ARM64，可以執行 x64 版）

研究結果見 [research.md](./research.md)。沒有新的資料表或對外介面，所以沒有 `data-model.md` 與 `contracts/`。

## 憲章檢查

依憲章 v2.1.0 逐條對照。**結果：通過，沒有違反。**

| 條文 | 本功能的做法 | 結果 |
|---|---|---|
| I. ULID 主鍵 | 沒有新的資料表 | 通過 |
| II. SQL 集中且參數化 | 沒有新的 SQL；排隊寫入只在 `LedgerDatabase` | 通過 |
| III. 金額精確、借貸平衡 | 不變。字型與 PDF 的座標不是金額 | 通過 |
| IV. 已過帳、已關帳不可改 | 不變 | 通過 |
| V. 記帳日期與傳票號碼 | 不變 | 通過 |
| 兩種系統使用同一套程式與資料格式 | 申報檔逐位元組比對與備份互相還原都有自動測試 | 通過 |
| 只有一種系統才有的功能要隔離 | 呼叫系統函式的程式都在 `EzAccounting.Desktop/Platform/`；應用服務只接收 `HostSystem`，不自己判斷 | 通過 |
| 沒有對應功能時要告訴使用者 | 提醒區塊說明 Windows 版沒有系統通知 | 通過 |
| 授權與 GPL-3.0 相容 | 新增的 Windows 原生函式庫是 BSD 與 MIT，授權全文由打包腳本附上 | 通過 |

**設計完成後重新檢查（2027-01-01）**：結果不變。

## 專案結構

```text
src/EzAccounting.Data/          AttachmentStore（唯讀檔案）、LedgerDatabase（排隊寫入）
src/EzAccounting.Application/   HostSystem（使用中的系統），申報步驟與備份的文字依系統改變
src/EzAccounting.Desktop/       FontSubset、ReportPdf、輸入法樣式、「關於」入口、圖示（Assets/AppIcon.ico）
src/EzAccounting.Desktop/Platform/   CurrentSystem（判斷系統）、SingleInstance（只開啟一份）
packaging/windows/              產生圖示的腳本、檢查發佈檔案的 check-app.ps1
scripts/build-windows.sh        產生可以發佈的壓縮檔
.github/workflows/build.yml     Windows 的測試、啟動檢查與發佈
```

## 系統的差異怎麼傳進來

```mermaid
flowchart LR
    P[Platform/CurrentSystem<br/>判斷使用中的系統] --> S[StartupService]
    S --> B[BackupService<br/>備份位置的文字]
    S --> W[Workspace] --> T[TaskService<br/>申報步驟的文字]
    S --> V[畫面模型<br/>提醒、關於入口]
```

測試可以指定任何一種系統，所以在 Mac 就能檢查 Windows 的文字與畫面。樣式（輸入法、右鍵選單）由 `App.axaml` 依系統設定，在兩種系統各自測試。

## 發佈流程

```mermaid
flowchart TD
    B[macOS 主機：建置、測試<br/>產生兩種壓縮檔] --> S[Windows 主機：解壓縮並啟動]
    T[Windows 主機：全部測試，分三組] --> R
    S --> R{在 main，而且版號還沒有發佈?}
    R -->|是| P[同時發佈兩種檔案]
    R -->|否| N[不發佈]
```
