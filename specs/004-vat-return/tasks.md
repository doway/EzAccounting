# 工作清單：營業稅 401 計算與申報檔

**輸入**：`specs/004-vat-return/` 的 plan.md、spec.md、research.md、data-model.md

## 階段 1：共同基礎

- [ ] T001 以 0.3.0 建立 `tests/EzAccounting.Tests/Data/ezaccounting-0.3.0.db`（假資料）
- [ ] T002 `src/EzAccounting.Data/Migrations/0004_vat_return.sql`：依 data-model.md 的 `company` 新欄位、`vat_return`、`vat_return_document` 與觸發器
- [ ] T003 [P] `src/EzAccounting.Tax/Counties.cs` 與公司資料的申報人欄位（`CompanyStore`、`CompanyService`、公司頁）

## 階段 2：使用者故事 1 — 計算（P1）

- [ ] T004 [US1] `src/EzAccounting.Tax/VatReturn.cs`：各欄計算、欄位來源、固定資產退稅，與測試（FR-001～008）

## 階段 3：使用者故事 2 — 檢查與產生（P1）

- [ ] T005 [US2] `src/EzAccounting.Tax/MediaFile.cs`：寫出 `.TXT`，7 組測試檔解析後再寫出必須相同
- [ ] T006 [US2] `src/EzAccounting.Tax/ReturnFile.cs`：寫出與解讀 `.TET_U`；案例 1、3、4、5 逐位元組相同，案例 6 驗證全部欄位位置（SC-001）
- [ ] T007 [US2] `src/EzAccounting.Tax/ReturnCheck.cs`：檔案互相核對與缺號；案例 7 必須被發現（SC-003）

## 階段 4：使用者故事 3 — 申報紀錄與結轉（P1）

- [ ] T008 [US3] `src/EzAccounting.Tax/VatSettlement.cs`：結轉分錄與測試
- [ ] T009 [US3] `src/EzAccounting.Data/VatReturnStore.cs`：保存、標示已申報、取消；每個觸發器各有竄改測試（SC-004）
- [ ] T010 [US3] `src/EzAccounting.Application/VatReturnService.cs`：檢查、產生、標示、取消、再次輸出
- [ ] T011 [US3] `DocumentService`、`DocumentImport`：略過已申報的期別，說明不能修改的原因

## 階段 5：介面

- [ ] T012 `src/EzAccounting.Desktop/`：營業稅頁（期別、檢查、各欄、憑證清單、產生、標示、取消）
- [ ] T013 介面測試：完整走一次產生、標示、取消；最小尺寸；300 張憑證的速度（SC-005）；0.3.0 升級後申報含退稅的一期

## 階段 6：收尾

- [ ] T014 更新 `CLAUDE.md` 與 `docs/vat-filing/README.md`；全部測試、打包與 Windows 建置通過
- [ ] T015 升版 0.4.0.0（獨立 commit）、建立 PR

**相依**：階段 1 → 2 → 3 → 4 → 5。
**涵蓋**：FR-001～008 → T004；FR-009、010 → T007、T010；FR-011～015 → T005～T007、T010；FR-016～020 → T002、T008～T011；SC-002 → T004；申報人資料 → T003。
