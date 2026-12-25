# 資料模型：申報引導、稅務行事曆與期限提醒

新增 `0005_filing_guide.sql`。期限由程式計算，不存進資料庫。

## task_step：使用者標示完成的步驟

| 欄位 | 型別 | 說明 |
|---|---|---|
| `id` | BLOB PK | ULID |
| `task` | TEXT | `vat`、`shareholder_first`、`shareholder`、`withholding`、`income_tax`、`provisional_tax` |
| `period` | TEXT | 營業稅為期別（`2026-10`），其餘為申報的年度（`2026`） |
| `step` | TEXT | 營業稅：`collect`、`review`、`pay:<應繳金額>`、`elsewhere`；其餘：`done` |
| `completed_at_utc` | TEXT | 標示時間；`review` 早於申報檔產生時間時視為未完成 |

- `task`、`period`、`step` 的組合不可重複。取消標示時刪除該列：這是使用者的備忘，不是帳務資料。
- 種類由程式檢查，資料庫只檢查不可空白，日後新增工作不必重建資料表。

## attachment（既有）

- 新增 `filing_period`：屬於某一期營業稅的收執聯或繳款證明。
- `document_id` 與 `filing_period` 必須剛好有一個（觸發器 `attachment_insert`）。
- `filing_period` 和其他欄位一樣不可修改（觸發器 `attachment_update`）。

## 步驟的完成條件

| 步驟 | 完成條件 |
|---|---|
| 收集發票 | 使用者標示，或已申報 |
| 檢查憑證 | 沒有必須修正的問題，而且全部過帳；或已申報 |
| 產生申報檔 | 最後產生的檔案和目前資料相同；或已申報 |
| 在官方軟體審核 | 使用者在產生檔案之後標示；或已申報 |
| 繳稅 | 應繳為 0，或使用者標示過，而且標示時的應繳金額相同 |
| 上傳並標示已申報 | 有有效的申報紀錄 |
| 保存收執聯 | 至少一個附件 |
| 關帳 | 這一期帳務開始後的月份都已關帳 |
