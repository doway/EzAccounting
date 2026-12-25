# 實作計畫：申報引導、稅務行事曆與期限提醒

**分支**：`005-filing-guide` | **日期**：2026-12-25 | **規格**：[spec.md](./spec.md)

## 摘要

稅務模組計算期限；應用服務把期限、申報紀錄與使用者標示的步驟合併成待辦與引導，並產生通知清單；
介面新增「待辦」頁作為第一頁，macOS 通知的實作只放在介面專案。

## 技術背景

- **語言與相依**：同 #6，沒有新增套件；`EzAccounting.Desktop` 開啟 `AllowUnsafeBlocks` 以呼叫系統函式
- **資料儲存**：新增 `0005_filing_guide.sql`
- **測試**：固定日期檢查期限與通知；以假的排程器檢查安排內容；以 0.4.0 的資料庫測試升級

## 憲章檢查

依憲章 v2.0.0 逐條對照。**結果：通過，沒有違反。**

| 條文 | 本功能的做法 | 結果 |
|---|---|---|
| I. ULID 主鍵 | `task_step` 是 16 bytes BLOB，由程式產生 | 通過 |
| II. SQL 集中且參數化 | SQL 只在 `EzAccounting.Data` | 通過 |
| III. 金額、借貸平衡 | 沒有新增金額或分錄 | 不適用 |
| IV. 已過帳、已關帳不可改 | 不改變帳務資料；取消標示只刪除備忘 | 通過 |
| V. 記帳日期 | 期限以台灣日期計算，標示時間存 UTC | 通過 |
| 稅務規則不可自行假設 | 每個期限都有條文，見 research.md；國定假日不猜測 | 通過 |
| 單機執行、可建置 Windows 版 | 通知以介面隔離，非 macOS 時回報不能使用 | 通過 |
| 不保存密碼 | 只有文字說明，沒有輸入欄位 | 通過 |

**設計完成後重新檢查（2026-12-25）**：結果不變。

## 專案結構

```text
src/EzAccounting.Tax/           TaxCalendar（期限與順延）
src/EzAccounting.Data/          0005_filing_guide.sql、TaskStepStore；AttachmentStore 增加期別
src/EzAccounting.Application/   TaskService（待辦、引導、收執聯）、ReminderPlan（通知清單）、IReminderScheduler
src/EzAccounting.Desktop/       Platform/（macOS 通知）、HomeViewModel 與畫面
```

## 流程

```mermaid
flowchart LR
    C[期限] --> T[待辦]
    F[申報紀錄] --> T
    M[使用者標示] --> T
    T --> H[待辦頁與逾期警示]
    T --> P[通知清單]
    P -->|已允許、不是測試資料| N[macOS 排程]
    H -->|選擇一期| G[8 個步驟]
    G -->|前往| X[憑證、營業稅、關帳頁]
```
