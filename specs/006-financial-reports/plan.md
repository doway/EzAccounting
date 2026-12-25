# 實作計畫：財務報表與匯出

**分支**：`006-financial-reports` | **日期**：2026-12-25 | **規格**：[spec.md](./spec.md)

## 摘要

資料存取層以一個查詢加總每個科目的借貸；會計核心把餘額組成損益表與資產負債表；
應用服務把五種報表轉成同一種表格，由畫面、CSV 與 PDF 共用。

## 技術背景

- **相依**：`EzAccounting.Desktop` 直接使用 SkiaSharp（Avalonia 原本就使用同一版本）
- **資料儲存**：不變，沒有新的升級腳本
- **測試**：以隨機傳票和另一種加總方式比對；以 PDFKit 人工檢查 PDF

## 憲章檢查

依憲章 v2.0.0 逐條對照。**結果：通過，沒有違反。**

| 條文 | 本功能的做法 | 結果 |
|---|---|---|
| I. ULID 主鍵 | 沒有新增資料 | 不適用 |
| II. SQL 集中且參數化 | 查詢只在 `ReportStore`，條件都是參數 | 通過 |
| III. 金額、借貸平衡 | 以整數加總後才轉成 `decimal`；不平衡時警示 | 通過 |
| IV. 已過帳、已關帳不可改 | 只讀取；測試確認資料庫內容不變 | 通過 |
| V. 記帳日期 | 依記帳日期歸屬期間 | 通過 |
| 稅務規則不可自行假設 | 沒有新的稅務規則，營業稅使用既有試算 | 通過 |
| 授權 | SkiaSharp MIT，加入允許清單 | 通過 |
| 單機執行、可建置 Windows 版 | SkiaSharp 支援 Windows；字型有替代 | 通過 |

**設計完成後重新檢查（2026-12-25）**：結果不變。

## 專案結構

```text
src/EzAccounting.Core/          FinancialStatements（科目餘額、損益表、資產負債表）
src/EzAccounting.Data/          ReportStore（科目加總、分錄明細）
src/EzAccounting.Application/   ReportService（五種報表、首頁摘要）、ReportCsv
src/EzAccounting.Desktop/       ReportPdf、報表頁、待辦頁的摘要
```

## 流程

```mermaid
flowchart LR
    V[已過帳的傳票] --> S[科目加總與分錄明細]
    S --> R[報表的共用表格]
    R --> U[畫面]
    R --> C[CSV]
    R --> P[PDF]
    U -->|點選科目| L[總分類帳]
    L -->|點選一筆| T[傳票與憑證附件]
```
