# 實作計畫：進銷項憑證

**分支**：`003-vat-documents` | **日期**：2026-12-25 | **規格**：[spec.md](./spec.md)

## 摘要

新增憑證、附件，以及憑證與傳票的連結三張資料表。稅務模組解析官方檔案、檢查欄位並產生分錄；
應用服務把憑證與傳票草稿放在同一個交易內儲存。介面新增「憑證」頁，傳票頁可以開啟來源憑證的附件。

## 技術背景

- **語言與相依**：同 #4，沒有新增套件
- **資料儲存**：新增 `0003_tax_document.sql`；附件存在資料資料夾的 `Attachments`
- **測試**：以 `docs/vat-filing/testdata/` 已通過官方軟體審核的檔案作為匯入樣本
- **規模**：每期約 100 張憑證，每年約 600 張

## 憲章檢查

依憲章 v2.0.0 逐條對照。**結果：通過，沒有違反。**

| 條文 | 本功能的做法 | 結果 |
|---|---|---|
| I. ULID 主鍵 | 三張表都是 16 bytes BLOB，由程式產生 | 通過 |
| II. SQL 集中且參數化 | SQL 只在 `EzAccounting.Data`；規則測試檢查 | 通過 |
| III. 金額 | `decimal` 與最小單位整數；憑證另外限制為整數元。5% 以 `decimal` 計算並四捨五入 | 通過 |
| III. 借貸平衡 | 憑證只產生草稿，過帳仍走 #4 的觸發器 | 通過 |
| IV. 已過帳不可改 | 不改動既有傳票；更正時先沖銷再產生新草稿。憑證本身在傳票有效時也鎖定金額與分類 | 通過 |
| IV. 已關帳不可異動 | 晚到的憑證記在最早的開放日期 | 通過 |
| V. 記帳日期 | 憑證日期為台灣日期，另存申報期別與建立時間 | 通過 |
| 稅務規則不可自行假設 | 每條規則都有官方出處，見 research.md | 通過 |
| 真實資料不進 repo | 測試只用既有的假資料 | 通過 |

**設計完成後重新檢查（2026-12-25）**：結果不變。

## 專案結構

```text
src/EzAccounting.Core/          TaxDocument、DocumentType、NonDeductibleReason
src/EzAccounting.Tax/           VatRules（稅率與計算）、FilingPeriods、RocMonth、MediaFile（解析）、
                                DocumentRules（欄位規則）、DocumentPosting（分錄）
src/EzAccounting.Data/          0003_tax_document.sql、DocumentStore、AttachmentStore
src/EzAccounting.Application/   DocumentService、AttachmentService、DocumentImport（預覽）
src/EzAccounting.Desktop/       DocumentsViewModel、DocumentEditorViewModel、ImportViewModel 與畫面
```

## 匯入流程

```mermaid
flowchart LR
    F[選擇檔案] --> P[稅務模組逐列解析]
    P --> R{欄位規則}
    R -->|不符| E[列出行號與原因]
    R -->|符合| X{是否已存在}
    X -->|內容相同| S[標示已存在]
    X -->|號碼相同、金額不同| E
    X -->|新的| N[帶入同一對象的分類]
    N --> V[預覽合計]
    V -->|使用者確認| W[單一交易寫入憑證與傳票草稿]
```
