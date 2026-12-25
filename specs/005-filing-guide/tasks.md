# 工作清單：申報引導、稅務行事曆與期限提醒

**輸入**：`specs/005-filing-guide/` 的 plan.md、spec.md、research.md、data-model.md

- [ ] T001 以 0.4.0 建立 `tests/EzAccounting.Tests/Data/ezaccounting-0.4.0.db`（假資料）
- [ ] T002 [US1] `src/EzAccounting.Tax/TaxCalendar.cs`：每種工作的期限與週末順延，與測試（FR-001～003、SC-001）
- [ ] T003 [US2] `src/EzAccounting.Data/Migrations/0005_filing_guide.sql`：依 data-model.md 的 `task_step`、`attachment.filing_period` 與觸發器；`TaskStepStore`、`AttachmentStore`
- [ ] T004 [US1] `src/EzAccounting.Application/TaskService.cs`：待辦清單、逾期狀態、標示完成（FR-002、FR-004、FR-005）
- [ ] T005 [US2] `TaskService`：8 個步驟的狀態與說明（FR-006～011、SC-002）
- [ ] T006 [US3] `TaskService`：收執聯附件（FR-012）
- [ ] T007 [US4] `src/EzAccounting.Application/ReminderPlan.cs`：通知清單（FR-013～015、SC-004）
- [ ] T008 [US4] `src/EzAccounting.Desktop/Platform/`：macOS 通知（FR-016）
- [ ] T009 `src/EzAccounting.Desktop/`：待辦頁、逾期警示、引導、開啟提醒（SC-003）
- [ ] T010 介面測試：完整走一次、重新開啟、逾期、最小尺寸；0.4.0 升級
- [ ] T011 更新 `CLAUDE.md`；全部測試、打包與 Windows 建置通過
- [ ] T012 升版 0.5.0.0（獨立 commit）、建立 PR

**相依**：T001 → T003；T002、T003 → T004～T007 → T009。
