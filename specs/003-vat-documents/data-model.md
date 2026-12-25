# 資料模型：進銷項憑證

腳本：`src/EzAccounting.Data/Migrations/0003_tax_document.sql`。主鍵、金額與時間的共同規則同 #4。

```mermaid
erDiagram
    TAX_DOCUMENT ||--o{ DOCUMENT_VOUCHER : "更正後可有多張"
    VOUCHER ||--o| DOCUMENT_VOUCHER : "來自憑證"
    TAX_DOCUMENT ||--o{ ATTACHMENT : "附件"
    ACCOUNT ||--o{ TAX_DOCUMENT : "分類與收付方式"
```

## `tax_document` 憑證

| 欄位 | 規則 |
|---|---|
| `type` | 21～25、31～36 為官方格式代號；`foreign_service` 國外勞務；`receipt` 不列入進項的收據。可用值由 `DocumentType` 檢查，資料庫不限制，之後增加種類才不必重建資料表 |
| `number` | 發票字軌號碼、其他憑證號碼；沒有時為空字串。折讓單填原發票號碼 |
| `number_end` | 連續發票的訖號，只用於 31、32、35 且沒有買方 |
| `document_month`、`issued_on` | 憑證月份必填；日期可空白，有填時必須在該月內 |
| `filing_period` | 申報期別的迄月，例如 9–10 月期為 `2026-10`。不限雙數月，因為按月申報（#10）會用到單數月 |
| `counterpart_tax_id` | 進項是賣方、銷項是買方；個人客戶為空 |
| `amount`、`tax` | 和官方檔案相同的意義：開給個人的發票 `amount` 含稅、`tax` 為 0。`amount + tax` 永遠是總額。必須是整數元 |
| `treatment` | 應稅、零稅率、免稅、作廢、空白未使用 |
| `customs` | 零稅率銷項的通關方式 |
| `is_fixed_asset`、`non_deductible_reason` | 進項才有意義；原因為空代表可扣抵。組合後對應官方扣抵代號 1～4 |
| `account_id`、`settlement_account_id` | 用途科目與收付方式，兩者一起有值或一起為空（待分類） |
| `removed_at_utc` | 移除登錄的時間。有值就不可再改，也不列入申報與重複檢查 |

不可扣抵原因：`missing_document`、`not_business`、`entertainment`、`employee`、`passenger_car`（營業稅法第 19 條第 1 項各款）、
`no_input_tax`（免稅或零稅率）、`other`、`unspecified`（匯入檔只標示不可扣抵）。

## `document_voucher` 憑證與傳票的連結

一張憑證同一時間只有一張有效（沒被沖銷）的傳票。草稿的連結可以刪除重建；過帳後連結永久保留。

## `attachment` 附件

`sha256` 是檔案內容指紋，實際檔名是 `<sha256>.<extension>`。`document_id` 可空，讓 #7 加上申報期別。只能標示移除，不能刪除或改內容。

## 之後可以直接新增的內容

外幣金額與匯率（#10）是可以空白的欄位，用新的腳本 `ALTER TABLE … ADD COLUMN` 即可，因此這次不先加。

## 觸發器

| 代碼 | 何時拒絕 |
|---|---|
| `document_exists` | 發票在同年度、同方向已存在，或連續發票的起訖範圍重疊。22 的號碼是發票字軌號碼時也算發票 |
| `document_locked` | 刪除憑證、改識別碼、異動已移除的憑證、改連結 |
| `document_posted` | 傳票已過帳仍要改金額、種類、分類；還有有效傳票就要移除 |
| `voucher_from_document` | 直接刪除由憑證產生的草稿傳票 |
| `account_in_use` | 刪除憑證使用中的科目 |
| `attachment_locked` | 刪除或修改附件紀錄 |
