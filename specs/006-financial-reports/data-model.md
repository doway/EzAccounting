# 資料模型：財務報表與匯出

沒有新增資料表。報表每次都從已過帳的傳票計算，不保存。

## 科目餘額（`AccountMovement`）

| 欄位 | 說明 |
|---|---|
| `Account` | 科目 |
| `OpeningDebit`、`OpeningCredit` | 期間開始前的借方、貸方累計 |
| `PeriodDebit`、`PeriodCredit` | 期間內的借方、貸方合計 |

借方為正常餘額的類別：資產、成本、費用、營業外支出、所得稅。其餘是貸方。

## 報表（`Report`）

五種報表都轉成同一種表格，畫面、PDF 與 CSV 共用，因此內容一定相同。

| 欄位 | 說明 |
|---|---|
| `Title`、`CompanyName`、`PeriodText` | 表頭 |
| `Columns` | 名稱，以及是文字或金額 |
| `Rows` | 樣式（標題、一般、小計、總計）、每一欄的文字或金額、連結 |
| `Notes` | 草稿、未關帳、比較期間等說明 |
| `Imbalance` | 借貸不相等或不平衡的說明，正常時為空 |

連結（`ReportLink`）指向另一張報表的條件，或一張傳票。
