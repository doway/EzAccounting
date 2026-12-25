# 工作清單：財務報表與匯出

**輸入**：`specs/006-financial-reports/` 的 plan.md、spec.md、research.md、data-model.md

- [x] T001 [US1] `src/EzAccounting.Core/FinancialStatements.cs`：科目餘額、損益表、資產負債表與測試（FR-005）
- [x] T002 [US1] `src/EzAccounting.Data/ReportStore.cs`：科目加總、分錄明細、草稿張數（FR-002）
- [x] T003 [US1] `src/EzAccounting.Application/ReportService.cs`：損益表、資產負債表、期間與比較（FR-001、FR-003、FR-004）
- [x] T004 [US2] `ReportService`：試算表、總分類帳、日記帳與連結（FR-006、FR-007）
- [x] T005 [US1] 以隨機傳票檢查五種報表；關帳後結果相同；資料庫不變；1 萬筆分錄的時間（FR-009、FR-011、SC-001～004）
- [x] T006 [US3] `src/EzAccounting.Application/ReportCsv.cs` 與測試（FR-008）
- [x] T007 [US3] `src/EzAccounting.Desktop/ReportPdf.cs` 與測試（FR-008、SC-005）
- [x] T008 [US2] `src/EzAccounting.Desktop/`：報表頁、點到傳票、匯出
- [x] T009 [US4] 待辦頁的摘要（FR-010）
- [x] T010 更新 `CLAUDE.md`；全部測試、打包與 Windows 建置通過
- [ ] T011 升版 0.6.0.0（獨立 commit）、建立 PR

**相依**：T001、T002 → T003、T004 → T005～T009。
