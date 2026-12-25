# 工作清單：進銷項憑證

**輸入**：`specs/003-vat-documents/` 的 plan.md、spec.md、research.md、data-model.md

## 階段 1：共同基礎

- [X] T001 `src/EzAccounting.Data/Migrations/0003_tax_document.sql`：依 data-model.md 的 `tax_document`、`document_voucher`、`attachment` 各欄位與觸發器
- [X] T002 `src/EzAccounting.Core/TaxDocument.cs`：憑證、種類、課稅別、不可扣抵原因；新的錯誤代碼
- [X] T003 [P] `src/EzAccounting.Tax/`：`VatRules`、`FilingPeriods`、`RocMonth` 與測試
- [X] T004 [P] `src/EzAccounting.Tax/DocumentRules.cs`：FR-007～FR-011 與測試

## 階段 2：使用者故事 3 — 產生傳票（P1）

- [X] T005 [US3] `src/EzAccounting.Tax/DocumentPosting.cs`：每種憑證的分錄與測試（SC-002）
- [X] T006 [US3] `src/EzAccounting.Data/DocumentStore.cs`：憑證與草稿同一交易、更正、移除、一次過帳
- [X] T007 [US3] `src/EzAccounting.Application/DocumentService.cs`：儲存、分類建議、更正

## 階段 3：使用者故事 1 — 匯入（P1）

- [X] T008 [US1] `src/EzAccounting.Tax/MediaFile.cs`：81 bytes 解析與逐列原因，以 7 組測試檔驗證（SC-001）
- [X] T009 [US1] `src/EzAccounting.Application/DocumentImport.cs`：預覽、重複比對、匯入

## 階段 4：使用者故事 2 — 輸入與附件（P1）

- [X] T010 [US2] `src/EzAccounting.Data/AttachmentStore.cs`：複製、指紋、唯讀、開啟前檢查
- [X] T011 [US2] 竄改測試：刪除憑證、改已過帳憑證、附件紀錄（FR-012、FR-019）

## 階段 5：介面

- [X] T012 `src/EzAccounting.Desktop/`：憑證頁（清單、內容、輸入、匯入預覽）；傳票頁顯示來源憑證與附件
- [X] T013 介面測試：輸入並附檔、匯入兩次、原樣儲存不變、最小尺寸；以 0.2.0 的資料庫測試升級

## 階段 6：收尾

- [X] T014 更新 `CLAUDE.md`；全部測試、打包與 Windows 建置通過
- [ ] T015 升版 0.3.0.0（獨立 commit）、建立 PR

**相依**：階段 1 → 階段 2 → 階段 3、4 → 介面。
**涵蓋**：FR-001～005 → T008、T009；FR-006～011 → T002～T004、T012；FR-012 → T001、T011；FR-013～015 → T010、T012；FR-016～020 → T005～T007。
