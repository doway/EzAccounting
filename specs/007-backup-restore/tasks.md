# 工作清單：備份、還原與資料保存

**輸入**：`specs/007-backup-restore/` 的 plan.md、spec.md、research.md、data-model.md

- [x] T001 [US3] `src/EzAccounting.Data/BackupEncryption.cs`：金鑰、加密與解密的串流及測試（FR-010、SC-002）
- [x] T002 [US1] `src/EzAccounting.Data/BackupArchive.cs`：寫出備份檔（FR-001、FR-002、FR-013）
- [x] T003 [US2] `BackupArchive`：解開並檢查備份檔（FR-006）
- [x] T004 [US2] `src/EzAccounting.Data/DatabaseRestore.cs`：取代資料庫與附件、保留還原前的資料（FR-008、FR-009）
- [x] T005 [US1] `src/EzAccounting.Application/BackupService.cs`：設定、立即備份、每日與關閉時的自動備份、清理（FR-003～FR-005、FR-011）
- [x] T006 [US2] `BackupService`：檢查、比較、還原、復原（FR-007、FR-008）
- [x] T007 還原後報表與附件相同；逐一破壞備份檔；各版本的資料庫；使用中備份；時間（SC-001～005）
- [x] T008 [US1] `src/EzAccounting.Desktop/`：備份頁、背景執行的自動備份，以及關閉程式時的備份
- [x] T009 [US2] 還原畫面：備份頁、設定公司、啟動失敗三處共用
- [x] T010 [US4] 待辦頁的提醒（FR-011）
- [x] T011 更新 `CLAUDE.md`；全部測試、打包與 Windows 建置通過
- [ ] T012 升版 0.7.0.0（獨立 commit）、建立 PR

**相依**：T001 → T002 → T003 → T004 → T005、T006 → T007～T010。
