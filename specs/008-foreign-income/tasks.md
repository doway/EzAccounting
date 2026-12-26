# 工作清單：國外收入與 PayPal（第一階段）

**輸入**：`specs/008-foreign-income/` 的 plan.md、spec.md、research.md、data-model.md

- [x] T001 [US2] `src/EzAccounting.Core/ExchangePosting.cs`、`PayPalTransaction.cs`：外幣部位、成本與各種分錄及測試（FR-008、FR-009、FR-015）
- [x] T002 `src/EzAccounting.Data/Migrations/0006_foreign_income.sql`：依 data-model.md 的 `tax_document`、`paypal_transaction`、`paypal_posting`，以及觸發器與錯誤說明（FR-003、FR-007、FR-011～FR-013）
- [x] T003 [US3] `src/EzAccounting.Data/PayPalStore.cs`：匯入、入帳、取消、部位、年底評價（FR-009～FR-011、FR-015）
- [x] T004 [US2] 憑證的外幣欄位：`TaxDocument`、`DocumentRules`、`DocumentPosting`、`DocumentStore`、`DocumentService`（FR-006、FR-017）
- [x] T005 [US1] `src/EzAccounting.Application/PayPalFile.cs`：解析明細，判斷日期、時區、數字、狀態與分類（FR-001～FR-004、FR-018）
- [x] T006 [US1] `src/EzAccounting.Application/PayPalService.cs`：預覽、匯入、餘額核對（FR-003～FR-005、FR-018）
- [x] T007 [US2] `PayPalService`：對應憑證、換匯配對、入帳預覽、過帳與取消（FR-007～FR-012）
- [x] T008 [US2] `VatReturnService`：沒處理的收款不能申報（FR-014）
- [x] T009 [US4] 年底評價（逐張列出還沒收款的外幣憑證）與「兌換損益計算表」，逐筆餘額不含評價與迴轉（FR-015、FR-016）
- [x] T010 [US1] `src/EzAccounting.Desktop/`：PayPal 頁與匯入預覽
- [x] T011 [US2] 憑證頁的外幣欄位，以及由收款帶入
- [x] T012 一般傳票與憑證不列出 PayPal 科目（FR-013）
- [x] T013 從 0.7.0 升級；隨機順序的平衡與重算；既有申報案例不變（SC-001～SC-005）
- [ ] T014 更新 `CLAUDE.md`；全部測試、打包與 Windows 建置通過
- [ ] T015 升版 0.8.0.0（獨立 commit）、建立 PR

**相依**：T001 → T002 → T003 → T004；T005 → T006 → T007 → T008、T009 → T010～T013。
