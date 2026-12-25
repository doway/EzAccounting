# EzAccounting 憲章

## 核心原則

### I. 主鍵由應用程式以 ULID 產生（不可妥協）

- 所有 `uniqueidentifier` 主鍵 MUST 由應用程式產生 ULID，轉換為 GUID 後以參數傳入 stored
  procedure 寫入。
- MUST NOT 使用 `NEWID()`、`NEWSEQUENTIALID()`、`Guid.NewGuid()` 或 `Guid.CreateVersion7()`
  產生主鍵；資料表 MUST NOT 以 `DEFAULT` 條件約束自動產生 GUID。
- ULID 轉 GUID MUST 依 SQL Server 的 `uniqueidentifier` 比較順序重排位元組：ULID 的第 `i`
  個位元組（big-endian，`i` 由 0 起）放入 GUID 位元組陣列的 `order[i]` 位置，
  `order = {10,11,12,13,14,15,8,9,6,7,4,5,0,1,2,3}`。
- MUST NOT 直接使用函式庫預設的 `ToGuid()` 或 `new Guid(bytes)` 轉換。
- 轉換邏輯 MUST 只有一份共用實作，並以測試驗證：依時間遞增的 ULID，轉換後以 `SqlGuid`
  比較仍嚴格遞增。
- 同一行程在同一毫秒內產生的 ULID SHOULD 單調遞增。
- 對外公開的權杖（例如分享連結的金鑰）MUST 使用密碼學亂數，MUST NOT 使用 ULID 主鍵，
  因為 ULID 含時間戳記且可能被推測。

**理由：** 避免主鍵索引破碎。SQL Server 比較 `uniqueidentifier` 時以最後 6 個位元組為最高位，
若直接轉換，ULID 的時間戳記會落在低位，索引順序等同隨機。

### II. 資料庫存取僅限 stored procedure（不可妥協）

- 應用程式所有資料庫操作 MUST 透過 stored procedure（`CommandType.StoredProcedure`）與參數。
- 程式內 MUST NOT 撰寫 inline SQL，MUST NOT 直接讀寫任何 table 或 view。
- 資料存取 MUST 使用 ADO.NET 或 Dapper；MUST NOT 使用 EF Core（含 LINQ 查詢、`FromSql` 與
  Migrations）。
- 會自行存取資料表的套件（例如 Hangfire、ASP.NET Core Identity 的 EF store）MUST NOT 引入。
- 正式機的應用程式資料庫帳號 MUST 只取得 stored procedure 所在 schema 的 `EXECUTE` 權限；
  MUST NOT 有任何 table 或 view 權限，也 MUST NOT 加入 `db_datareader`、`db_datawriter`、
  `db_owner` 等角色。
- Stored procedure 與資料表的 schema MUST 同一擁有者（ownership chaining）；stored procedure
  內 MUST NOT 使用動態 SQL，否則會要求呼叫者具備資料表權限。
- 結構與 stored procedure 的變更 MUST 以版本控管的 `.sql` 腳本管理，並由獨立的部署帳號執行，
  不得由應用程式帳號執行。
- 備份等維運作業 MUST 使用獨立帳號，MUST NOT 擴大應用程式帳號的權限。
- 開發與整合測試 MUST 使用同樣只有 `EXECUTE` 權限的帳號連線。

**理由：** 將資料庫權限降到最低，應用程式帳號即使外洩也看不到任何資料表；開發時就用相同權限，
違規才不會到正式機才被發現。

### III. 金額精確、借貸平衡（不可妥協）

- 金額 MUST 使用 `decimal`（C# 與 SQL Server 皆同），MUST NOT 使用 `float`、`double`、`real` 等
  浮點數型別。
- 借貸平衡 MUST 在過帳的同一個資料庫交易內檢查；借貸不平衡的傳票 MUST NOT 過帳。
- 讀取帳務資料 MUST NOT 使用 `WITH (NOLOCK)` 或等效的 `READ UNCOMMITTED`。

**理由：** 浮點數會產生捨入誤差；檢查與過帳若不在同一個交易內，中途失敗或並行寫入會留下不平衡的帳；
不鎖定的讀取可能漏掉剛寫好的資料，讓報表與餘額算錯。

### IV. 已過帳的紀錄不可竄改（不可妥協）

- 已過帳的分錄 MUST NOT 修改或刪除；更正 MUST 以新增沖銷分錄的方式進行，並保留原紀錄。
- 已關帳的期間 MUST NOT 再有任何異動，包含新增分錄。關帳後才發現的錯誤，沖銷分錄 MUST 記在
  尚未關帳的期間。

**理由：** 帳務要能追溯。每一次更正都留下原紀錄與沖銷紀錄，已結算的數字才不會在事後改變。

### V. 記帳日期與傳票號碼獨立保存（不可妥協）

- 記帳日期 MUST 以台灣當地日期另存一欄，與系統時間（UTC）分開；會計期間的歸屬 MUST 依記帳日期判斷，
  MUST NOT 由 UTC 時間推算。
- 傳票號碼 MUST 另設連續編號，MUST NOT 以主鍵代替。

**理由：** 台灣時間清晨的交易，UTC 仍是前一天，用 UTC 判斷會把月初的帳算進上個月。主鍵只供資料庫
識別，不連號也不適合人工核對。

## 技術與部署限制

- 後端採用 ASP.NET Core（.NET 10）；資料庫為 Azure SQL（Docker，`mcr.microsoft.com/azure-sql-edge`）。
- 所有服務架設於自有 Mac，不部署到 Azure 雲端；檔案直接存放在本機磁碟目錄。
- 背景工作由獨立的命令列專案搭配 `launchd` 執行，不使用 Hangfire、訊息代理或常駐 worker。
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
- Code review MUST 確認：沒有資料庫端或隨機方式產生的主鍵、沒有 inline SQL、新的資料操作都有
  對應的 stored procedure 腳本；涉及帳務的變更符合原則 III～V。
- 以上流程的操作細節見 `CLAUDE.md`。

## 治理

- 優先順序：使用者的最新決定 → 本憲章 → 規格與其他文件及慣例。前後衝突時以前者為準。
- 使用者的決定與本憲章牴觸時，MUST 同時修訂本憲章，不可只改程式或其他文件。
- 修訂 MUST 經使用者同意，並更新版本號與修訂日期。
- 版本規則：移除或重新定義原則為 MAJOR；新增原則或章節為 MINOR；文字澄清為 PATCH。
- 本憲章以 PageSnap 憲章 v1.2.0 為底本，暫時沿用；原則 III～V 為 EzAccounting 自訂。
- 稅務規則（例如營業稅、統一發票）尚未訂定，待使用者決定後以修訂方式加入。

**版本**: 1.1.0 | **制定日期**: 2026-12-25 | **最後修訂**: 2026-12-25
