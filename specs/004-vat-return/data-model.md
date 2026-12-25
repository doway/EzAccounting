# 資料模型：營業稅申報紀錄

腳本：`src/EzAccounting.Data/Migrations/0004_vat_return.sql`。

## company（新增欄位）

| 欄位 | 型別 | 規則 |
|---|---|---|
| `county` | TEXT，可為 NULL | 一個大寫英文字母；代號清單由程式檢查 |
| `filer_name` | TEXT | 最多 12 字；空白時使用負責人 |
| `filer_phone_area` | TEXT | 最多 4 位數字 |
| `filer_phone` | TEXT | 最多 11 位數字 |
| `filer_phone_extension` | TEXT | 最多 5 位數字 |

## vat_return（申報紀錄）

| 欄位 | 型別 | 規則 |
|---|---|---|
| `id` | BLOB | ULID 主鍵 |
| `period` | TEXT | 期別最後一個月，必須是雙數月 |
| `status` | TEXT | `generated`、`filed`、`cancelled` |
| `business_tax_id` | TEXT | 產生時的統一編號，也是檔名 |
| `media_file`、`return_file` | BLOB | 兩個檔案的完整內容；沒有憑證時 `media_file` 為空 |
| `generated_at_utc` | TEXT | 產生時間 |
| `filed_on`、`filed_at_utc` | TEXT | 申報日期與標示時間；已產生時為 NULL |
| `settlement_voucher_id` | BLOB | 結轉傳票；沒有金額時為 NULL |
| `cancelled_at_utc` | TEXT | 取消時間；只有已取消才有 |

## vat_return_document（申報紀錄與憑證）

`id`、`return_id`、`document_id`。標示已申報時寫入，之後不可變更，取消後仍保留。

## 狀態

```mermaid
stateDiagram-v2
    [*] --> generated: 產生檔案
    generated --> filed: 標示已申報（過帳結轉傳票、鎖住憑證）
    filed --> cancelled: 取消（只限最近一期，沖銷結轉傳票）
    note right of generated: 再次產生且內容不同時新增一筆，標示已申報以最後一筆為準
```

## 觸發器

| 對象 | 拒絕的情況 | 代碼 |
|---|---|---|
| `vat_return` 新增 | 識別碼重複、狀態不是 `generated`；該期已申報 | `return_locked`、`return_filed` |
| `vat_return` 修改 | 改變內容、倒退狀態 | `return_locked` |
| `vat_return` 標示已申報 | 不是前一次申報的下一期 | `return_not_next` |
| `vat_return` 取消 | 不是最近一期 | `return_not_latest` |
| `vat_return` 刪除；連結的修改與刪除 | 一律拒絕 | `return_locked` |
| `tax_document` 新增 | 已申報的期別（收據除外） | `return_filed` |
| `tax_document` 修改 | 已列入申報的憑證，改變影響申報的欄位或移除；把其他憑證移入已申報的期別（收據除外） | `return_filed` |
| `voucher` 新增 | 沖銷已申報憑證的傳票，或有效的結轉傳票 | `return_filed` |
