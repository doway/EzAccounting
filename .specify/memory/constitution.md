# EzAccounting 憲章

## 核心原則

### I. 主鍵由應用程式以 ULID 產生（不可妥協）

- 所有資料表主鍵 MUST 由應用程式產生 ULID，以參數傳入資料庫寫入。
- MUST NOT 以 `Guid.NewGuid()` 等隨機方式、SQLite 的 `AUTOINCREMENT` 或 `randomblob()` 產生主鍵；
  資料表 MUST NOT 以 `DEFAULT` 條件約束自動產生主鍵。
- ULID MUST 以 16 位元組的 `BLOB` 存放，並維持 ULID 原始的位元組順序（big-endian）。
- MUST NOT 先轉成 .NET `Guid` 再取其位元組存放，因為 `Guid` 的預設位元組順序不同，會打亂排序。
- 轉換邏輯 MUST 只有一份共用實作，並以測試驗證：依時間遞增的 ULID，存入資料庫後排序仍嚴格遞增。
- 同一行程在同一毫秒內產生的 ULID SHOULD 單調遞增。
- 對外公開的權杖（例如分享連結的金鑰）MUST 使用密碼學亂數，MUST NOT 使用 ULID 主鍵，
  因為 ULID 含時間戳記且可能被推測。

**理由：** 主鍵依時間遞增可避免索引破碎；由應用程式產生且不會重複，未來多裝置同步時才不會互相衝突。
SQLite 依位元組順序比較 `BLOB`，保留 ULID 原始順序就等於依時間排序。

### II. SQL 集中於資料存取層（不可妥協）

- 所有資料庫操作 MUST 經由資料存取層；介面、應用服務、會計核心與稅務模組 MUST NOT 撰寫 SQL，
  也 MUST NOT 直接開啟資料庫連線。
- SQL MUST 全部參數化，MUST NOT 以字串串接帶入資料值。
- 資料存取 MUST 使用 ADO.NET（`Microsoft.Data.Sqlite`）或 Dapper；MUST NOT 使用 EF Core
  （含 LINQ 查詢、`FromSql` 與 Migrations）。
- 會自行存取資料表的套件 MUST NOT 引入。
- 資料庫結構與觸發器的變更 MUST 以版本控管的 `.sql` 腳本管理。

**理由：** SQLite 沒有 stored procedure，也沒有資料庫帳號權限可以限制應用程式，因此改由單一資料存取層
把關。SQL 集中在一處才能完整審查，會計規則也不會被其他程式碼繞過。

### III. 金額精確、借貸平衡（不可妥協）

- 金額在 C# MUST 使用 `decimal`；在資料庫 MUST 以最小單位的整數（`INTEGER`）存放。兩者 MUST NOT 使用
  `float`、`double`、`REAL` 等浮點數型別。
- 金額與整數之間的換算 MUST 只有一份共用實作，並以測試驗證往返轉換不失真。
- 借貸平衡 MUST 在過帳的同一個資料庫交易內檢查；借貸不平衡的傳票 MUST NOT 過帳。

**理由：** 浮點數會產生捨入誤差，而 SQLite 沒有 `decimal` 型別，以整數存放才能精確加總與比較；
檢查與過帳若不在同一個交易內，中途失敗會留下不平衡的帳。

### IV. 已過帳的紀錄不可竄改（不可妥協）

- 已過帳的分錄 MUST NOT 修改或刪除；更正 MUST 以新增沖銷分錄的方式進行，並保留原紀錄。
- 已關帳的期間 MUST NOT 再有任何異動，包含新增分錄。關帳後才發現的錯誤，沖銷分錄 MUST 記在
  尚未關帳的期間。
- 資料庫 MUST 以觸發器拒絕修改或刪除已過帳分錄，以及拒絕在已關帳期間新增、修改或刪除分錄，
  MUST NOT 只靠應用程式檢查。

**理由：** 帳務要能追溯。每一次更正都留下原紀錄與沖銷紀錄，已結算的數字才不會在事後改變。

### V. 記帳日期與傳票號碼獨立保存（不可妥協）

- 記帳日期 MUST 以台灣當地日期另存一欄，與系統時間（UTC）分開；會計期間的歸屬 MUST 依記帳日期判斷，
  MUST NOT 由 UTC 時間推算。
- 傳票號碼 MUST 另設連續編號，MUST NOT 以主鍵代替。

**理由：** 台灣時間清晨的交易，UTC 仍是前一天，用 UTC 判斷會把月初的帳算進上個月。主鍵只供資料庫
識別，不連號也不適合人工核對。

## 技術與部署限制

- 產品是單機版桌面應用程式，MUST 能在 macOS Apple Silicon（ARM64）與 Windows 11（x64）上執行，
  MUST NOT 依賴自架伺服器。
- 兩種系統 MUST 使用同一套程式與資料格式：相同的資料產生的申報檔 MUST 逐位元組相同，備份檔 MUST 能互相還原。
- 只有一種系統才有的功能 MUST 隔離在介面專案的平台目錄；另一種系統沒有對應功能時，MUST 明確告訴使用者。
- 以 .NET 10 為主要開發平台，必要時才以 Swift 輔助。
- 資料庫使用 SQLite，資料存放在使用者的本機。
- 文件、issue 工單與回覆一律使用繁體中文（zh-TW）；圖表一律使用 mermaid。

## 開發流程與品質關卡

- 大功能 MUST 依 Spec Kit 流程：specify → clarify → plan → tasks → analyze → implement。
  使用者指定走 SDD 的一律視為大功能。
- 小功能與 bug fix 開 issue 與分支即可，不必建立 `specs/` 目錄，但仍 MUST 遵守本憲章的原則與
  以下品質關卡。
- 使用者下 `/speckit-specify` 後，AI 代理 MUST 自行做完整條流程直到建立 PR，各步驟間不請示；
  clarify 一律採最佳建議並記錄於 `clarify-log.md`。每步 commit 並更新 `handoff.md`，全部完成
  才 push。
- 其他 Agent 交辦的工作 MUST 先建 issue，之後可自行走流程，但 push 與建立 PR 前 MUST 先經使用者同意。
- 遇到無法自行解決的阻礙 MUST 停止回報，不得 push 未完成的工作。修法會改變已定案行為時 MUST
  先提方案等使用者選擇。部署、刪除資料等對外或不可逆的操作 MUST 先問使用者。
- 建立 PR 前 MUST 建置 0 錯誤、0 警告，相關測試通過，並以獨立 commit 升版。程式、測試與升版 MUST
  在建立 PR 前到齊，之後只補推文件。
- PR 的 approve 與 merge MUST 由使用者決定。
- 每份 plan MUST 通過憲章檢查；違反任一核心原則的設計不得進入實作。
- Code review MUST 確認：沒有資料庫端或隨機方式產生的主鍵、資料存取層以外沒有 SQL、SQL 全部參數化、
  資料庫結構變更都有對應的 `.sql` 腳本；涉及帳務的變更符合原則 III～V。
- 以上流程的操作細節見 `CLAUDE.md`。

## 治理

- 優先順序：使用者的最新決定 → 本憲章 → 規格與其他文件及慣例。前後衝突時以前者為準。
- 使用者的決定與本憲章牴觸時，MUST 同時修訂本憲章，不可只改程式或其他文件。
- 修訂 MUST 經使用者同意，並更新版本號與修訂日期。
- 版本規則：移除或重新定義原則為 MAJOR；新增原則或章節為 MINOR；文字澄清為 PATCH。
- 本憲章最初以 PageSnap 憲章 v1.2.0 為底本；v2.0.0 起依桌面版 PRD（issue #1）改寫原則 I～III 與技術限制。
- 稅務規則（例如營業稅、統一發票）尚未訂定，待使用者決定後以修訂方式加入。
- v2.1.0（2027-01-01）：使用者決定正式支援 Windows（issue #47），取代 #3「維持 Mac 優先，保留 Windows 版的可能」。

**版本**: 2.1.0 | **制定日期**: 2026-12-25 | **最後修訂**: 2027-01-01
