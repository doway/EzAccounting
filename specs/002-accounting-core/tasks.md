# 工作清單：會計核心

**輸入**：`specs/002-accounting-core/` 的 plan.md、spec.md、research.md、data-model.md

**測試**：規格要求自動測試，每個故事都包含測試工作。欄位限制以 data-model.md 為準。

## 階段 1：共同基礎

- [x] T001 建立 `src/EzAccounting.Data/Migrations/0002_accounting_core.sql`：五張資料表與觸發器，依 data-model.md 的 `company`、`account`、`accounting_period`、`voucher`、`voucher_line` 各欄位限制
- [x] T002 [P] 會計核心型別與規則 `src/EzAccounting.Core/`：科目類別與用途、分錄、傳票、號碼、月份、錯誤代碼；`JournalRules` 檢查筆數、金額與平衡
- [x] T003 [P] `src/EzAccounting.Core/BusinessTaxId.cs`、`TaiwanDate.cs`、`ExchangeRate.cs` 與測試 `tests/EzAccounting.Tests/Core/`
- [x] T004 `src/EzAccounting.Data/LedgerDatabase.cs`：連線、寫入交易、把觸發器的錯誤代碼轉成 `AccountingException`
- [x] T005 抽出 `src/EzAccounting.Data/DatabaseBackup.cs`，`DatabaseInitializer` 改用它；既有測試必須照樣通過
- [x] T006 升級測試：有內容的第 1 版資料庫升到第 2 版 `tests/EzAccounting.Tests/Data/`

## 階段 2：使用者故事 1 — 設定公司並開帳（P1）

- [x] T007 [US1] 測試：公司設定、預設科目、連續期間、資本額傳票、錯誤的統一編號
- [x] T008 [US1] `PresetAccounts.cs`、`CompanyStore.cs`、`AccountStore.cs`、`PeriodStore.cs` 與 `src/EzAccounting.Application/CompanyService.cs`

## 階段 3：使用者故事 2 — 記帳（P1）

- [x] T009 [US2] 測試：每種簡易輸入的分錄、草稿增刪改、過帳編號、失敗不跳號、同時過帳、台灣清晨日期、外幣欄位往返
- [x] T010 [US2] `src/EzAccounting.Core/SimpleEntry.cs`、`src/EzAccounting.Data/VoucherStore.cs`、`src/EzAccounting.Application/VoucherService.cs`

## 階段 4：使用者故事 3 — 沖銷與防竄改（P1）

- [x] T011 [US3] 測試 `tests/EzAccounting.Tests/Data/TamperingTests.cs`：以關閉外鍵檢查的連線逐一嘗試各種竄改（FR-018、SC-003）
- [x] T012 [US3] 沖銷：`VoucherStore`、`VoucherService`

## 階段 5：使用者故事 4 — 關帳（P2）

- [x] T013 [US4] 測試：關帳順序、草稿、未結束的月份、備份失敗不關帳、關帳後拒絕異動
- [x] T014 [US4] `PeriodStore` 關帳與 `src/EzAccounting.Application/PeriodService.cs`

## 階段 6：使用者故事 5 — 科目管理（P3）

- [x] T015 [US5] 測試與實作：新增、改名、停用、刪除 `src/EzAccounting.Application/AccountService.cs`

## 階段 7：介面

- [x] T016 主視窗改為設定引導與各頁面 `src/EzAccounting.Desktop/`；移除「中文輸入測試」欄位（#3 約定）
- [x] T017 介面測試：設定、記一筆支出、錯誤時保留輸入、最小尺寸可操作

## 階段 8：收尾

- [x] T018 效能測試：2,000 張傳票的清單（SC-005）、1,000 次過帳夾雜失敗（SC-002）
- [x] T019 更新 `CLAUDE.md`；全部測試、打包與 Windows 建置通過
- [ ] T020 升版 0.2.0.0（獨立 commit）、建立 PR

**相依**：階段 1 完成後才能做故事；US3、US4 依賴 US2；介面依賴所有服務。
**涵蓋**：FR-001～004 → T007、T008；FR-005～006 → T008、T015；FR-007～013 → T009、T010；FR-014～015 → T011、T012；FR-016～017 → T013、T014；FR-018 → T001、T011；FR-019～020 → T016、T017；SC-001 由使用者實機確認。
