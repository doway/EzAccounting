# 資料模型：國外收入與 PayPal（第一階段）

腳本：`src/EzAccounting.Data/Migrations/0006_foreign_income.sql`

## 憑證增加的欄位（`tax_document`）

| 欄位 | 說明 |
|---|---|
| `currency`、`foreign_amount` | 原幣幣別與總額（最小單位）。新臺幣憑證為空 |
| `exchange_rate_e8` | 1 單位原幣的新臺幣，乘以 10^8 |
| `exchange_rate_source` | 匯率來源，外幣憑證必填 |

四個欄位必須同時有值或同時為空。有已過帳的有效傳票時不可改。只用於銷項（折讓除外）。
新臺幣總額＝原幣 × 匯率，四捨五入到元，由程式檢查。

## `paypal_transaction`：明細的一列

| 欄位 | 說明 |
|---|---|
| `transaction_code`、`reference_code` | PayPal 的交易編號與參考編號（沒有時為空字串） |
| `currency`、`gross`、`fee` | 幣別、總額、手續費（最小單位，支出為負）。淨額＝兩者相加，不另外儲存。總額可以是 0（只有手續費） |
| `balance` | PayPal 顯示的餘額，可能沒有 |
| `occurred_at_utc`、`occurred_on` | 發生時間與台灣日期 |
| `type_name`、`event_code`、`counterpart_name`、`invoice_number` | 原始文字，沒有時為空字串 |
| `kind` | 分類：`receipt`、`conversion`、`withdrawal`、`hold`、`other`、`unknown` |
| `created_at_utc` | 同一次匯入的每一列都相同 |

- 唯一：交易編號＋幣別＋方向（總額的正負）
- 匯入後只有 `kind` 可以改，而且沒有有效的入帳紀錄時才行
- 從來沒有入帳過的可以刪除（匯入到錯誤的檔案時，整次復原）

## `paypal_posting`：入帳紀錄

| 欄位 | 說明 |
|---|---|
| `transaction_id`、`voucher_id` | 換匯是兩筆交易對應一張傳票 |
| `document_id` | 客戶付款對應的銷項憑證 |

**有效**是指傳票還沒被沖銷。一筆交易與一張憑證都最多一筆有效的入帳紀錄，由觸發器檢查，以後要放寬時不必重建資料表。紀錄不可修改或刪除。

檢視表 `paypal_voucher` 列出每個幣別的 PayPal 傳票，包含已取消的入帳與它的沖銷傳票，用來檢查日期只往後。

## 由資料庫拒絕的操作

| 代碼 | 情況 |
|---|---|
| `paypal_transaction_exists` | 交易已經匯入過 |
| `paypal_transaction_locked` | 修改或刪除交易與入帳紀錄 |
| `paypal_posted` | 已經入帳，或標示為不入帳 |
| `paypal_not_latest` | 同一幣別還有更晚的有效入帳時，沖銷較早的傳票 |
| `paypal_date_order` | 入帳或取消的日期，早於同一幣別最後一張 PayPal 傳票 |
| `paypal_account_locked` | 一般傳票使用 PayPal 科目，或年底評價改變原幣 |
| `document_not_posted` | 收款對應的憑證沒有已過帳的傳票 |
| `document_paid` | 憑證已有收款時，再對應一筆收款，或沖銷它的傳票 |

## 科目

第一次使用時才新增，角色固定，使用者可以改名稱：

| 角色 | 預設名稱 | 編號 |
|---|---|---|
| `paypal_usd` 等，每個幣別一個 | PayPal（USD） | 1116 起第一個沒用過的 |
| `unrealized_exchange_gain`、`unrealized_exchange_loss` | 未實現兌換利益、未實現兌換損失 | 7183 起第一個沒用過的 |

## 傳票

金額都是新臺幣，V 是總額的新臺幣，C 是移動平均成本。差額在貸方是兌換利益，在借方是兌換損失。

| 分類 | 借方 | 貸方 |
|---|---|---|
| 客戶付款 | PayPal（V－手續費）、手續費支出 | 應收帳款（憑證總額） |
| 其他收入 | PayPal（V－手續費）、手續費支出 | 選擇的科目 V |
| 其他支出 | 選擇的科目 V、手續費支出 | PayPal C |
| 提領 | 銀行存款（實際入帳）、手續費支出 | PayPal C |
| 換匯 | PayPal 目的幣別 V | PayPal 來源幣別 C |
| 年底評價 | 依方向：外幣科目或未實現兌換損失 | 依方向：未實現兌換利益或外幣科目 |
