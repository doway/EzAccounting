# 資料模型：會計核心

所有資料表都是 `STRICT, WITHOUT ROWID`，主鍵是程式產生的 16 位元組 ULID。以下省略主鍵 `id` 與存放約定已規定的內容。

```mermaid
erDiagram
    COMPANY ||--o{ ACCOUNTING_PERIOD : "帳務開始日決定第一個月"
    ACCOUNT ||--o{ VOUCHER_LINE : ""
    VOUCHER ||--|{ VOUCHER_LINE : ""
    VOUCHER |o--o| VOUCHER : "沖銷"
    ACCOUNTING_PERIOD ||--o{ VOUCHER : "依記帳日期的年月"
```

## `company`

| 欄位 | 限制 | 說明 |
|---|---|---|
| `singleton` | 固定為 1、唯一 | 保證只有一家公司 |
| `name` | 必填、不可空白 | 公司名稱 |
| `business_tax_id` | 可空；8 位數字 | 統一編號，檢查碼由程式驗證 |
| `tax_registration_number` | 可空；9 位數字 | 稅籍編號 |
| `representative`、`address` | 必填，可為空字串 | |
| `established_on` | 可空；有效日期 | 設立日期 |
| `opened_on` | 必填；設定後不可改 | 帳務開始日 |

## `account`

| 欄位 | 限制 | 說明 |
|---|---|---|
| `code` | 必填、唯一、只能有數字 | 使用過就不可改 |
| `name` | 必填、不可空白 | 隨時可改 |
| `type` | `asset`、`liability`、`equity`、`revenue`、`cost`、`expense`、`non_operating_income`、`non_operating_expense`、`income_tax` | 使用過就不可改 |
| `role` | 可空、唯一；設定後不可改 | 程式辨識科目用，例如 `bank`、`input_vat`；有值的不可刪除 |
| `is_active` | 0 或 1 | |

## `accounting_period`

| 欄位 | 限制 | 說明 |
|---|---|---|
| `period` | `yyyy-MM`、唯一；必須緊接在最後一個期間之後，第一個必須是帳務開始日的月份 | |
| `status` | `open`、`closed`；只能從開放變成關帳 | |
| `closed_at_utc` | 關帳時才有值 | |

不可刪除。關帳條件：之前的期間都已關帳、該月沒有草稿。

## `voucher`

| 欄位 | 限制 | 說明 |
|---|---|---|
| `kind` | 必填 | 來源種類：`income`、`expense`、`transfer`、`general`、`opening`、`reversal`；之後的功能會增加，資料庫不限制清單 |
| `voucher_date` | 有效日期；期間必須開放、不早於帳務開始日 | 台灣當地日期 |
| `description` | 必填，可為空字串 | |
| `status` | `draft`、`posted` | 只能先建草稿再過帳 |
| `number_year`、`number_seq` | 過帳時才有值；同年度必須是最大值加 1 | 顯示為 `2026-0001` |
| `reverses_voucher_id` | 可空、唯一、建立後不可改 | 被沖銷的傳票 |
| `created_at_utc`、`posted_at_utc` | UTC | |

## `voucher_line`

| 欄位 | 限制 | 說明 |
|---|---|---|
| `voucher_id`、`line_no` | 組合唯一；建立後不可改屬於哪張傳票 | |
| `account_id` | 科目必須存在 | |
| `debit`、`credit` | 剛好一邊大於 0，上限 999,999,999,999,999 分 | 新臺幣，最小單位 |
| `memo` | 必填，可為空字串 | |
| `currency`、`foreign_amount`、`exchange_rate_e8` | 三者同時有值或同時為空；金額不可為負，匯率大於 0 | 原幣可為 0，供期末評價只調整新臺幣 |

## 傳票狀態

```mermaid
stateDiagram-v2
    [*] --> 草稿: 期間必須開放
    草稿 --> 草稿: 修改
    草稿 --> [*]: 刪除
    草稿 --> 已過帳: 至少兩筆、借貸相等、號碼連續、期間開放
    已過帳 --> 已過帳: 不可修改或刪除
    note right of 已過帳: 更正時另外新增沖銷傳票
```

沖銷傳票過帳時另外檢查：原傳票已過帳、本身不是沖銷傳票、日期不早於原傳票、每筆分錄的科目相同而借貸相反。
