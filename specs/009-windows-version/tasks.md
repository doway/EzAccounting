# 工作清單：Windows 版（第一版）

**輸入**：`specs/009-windows-version/` 的 spec.md、plan.md、research.md、quickstart.md

`[P]` 表示可以和同一階段的其他工作同時進行。

## 階段 1：共用基礎

- [X] T001 `tests/EzAccounting.Tests/`：套用評估時的測試修正，讓測試能在 Windows 執行；`TestDirectory.Delete` 等待剛結束的背景工作關閉檔案（SC-001、釐清 Q10）
- [X] T002 `src/EzAccounting.Application/HostSystem.cs`、`StartupService.cs`、`Workspace.cs`，`src/EzAccounting.Desktop/Platform/CurrentSystem.cs`：傳入使用中的系統，測試可以指定（FR-008）

## 階段 2：使用者故事 1，在 Windows 記帳並產生申報檔（P1）

**獨立測試**：注音中文模式下輸入一張傳票並過帳；唯讀檔案附兩次；申報案例逐位元組相同。

- [X] T003 [P] [US1] `src/EzAccounting.Data/AttachmentStore.cs`：唯讀檔案重複附上、取代損毀的附件、被占用時顯示原因、不留下暫存檔（FR-002）
- [X] T004 [US1] `src/EzAccounting.Desktop/App.axaml` 與 `Views/*.axaml`：數字、英文與密碼欄位在 Windows 不使用輸入法；測試檢查每個輸入框都已分類（FR-001）

## 階段 3：使用者故事 3，備份與換電腦（P1）

**獨立測試**：兩種系統的備份互相還原；連續寫入時備份會完成。

- [X] T005 [P] [US3] `src/EzAccounting.Data/LedgerDatabase.cs`：同一個程式內的寫入依序排隊，並以連續寫入的測試驗證（FR-003）
- [X] T006 [US3] `tests/EzAccounting.Tests/Data/`：在 macOS 與 Windows 各產生一份備份（有加密與中文檔名的附件），在兩種系統都要能還原；Windows 的備份在虛擬機產生（FR-004、SC-004）

## 階段 4：使用者故事 2，下載並第一次開啟（P1）

**獨立測試**：在沒有安裝開發工具的 Windows 11 解壓縮、開啟、查看授權、再開啟一次。

- [X] T007 [P] [US2] `packaging/windows/make-icon.py`、`AppIcon.ico`，`EzAccounting.Desktop.csproj`、`Views/MainWindow.axaml`、`Views/AboutWindow.axaml`：執行檔、視窗與工作列的圖示，以及檔案內容（FR-011）
- [X] T008 [P] [US2] `src/EzAccounting.Desktop/Platform/SingleInstance.cs`、`Program.cs`、`App.axaml.cs`：同一份資料只開啟一份，並切換到原本的視窗（FR-006）
- [X] T009 [US2] `src/EzAccounting.Desktop/Views/ShellView.axaml`、`AboutWindow.axaml.cs`：Windows 的「關於」入口與授權檔位置（FR-010）
- [X] T010 [US2] `scripts/build-windows.sh`、`scripts/third-party-notices.py`：產生 `win-x64` 的壓縮檔與核對碼，附上授權、排除除錯檔，不解壓縮也能開啟（FR-012、SC-005）

## 階段 5：使用者故事 4，報表與說明（P2）

**獨立測試**：在 Windows 匯出一頁的試算表並搜尋文字；逐頁查看說明。

- [X] T011 [P] [US4] `src/EzAccounting.Desktop/FontSubset.cs`、`ReportPdf.cs`：只嵌入用到的字，彩色字型不處理；以 TrueType 字型測試大小、文字與外觀（FR-007、SC-003）
- [X] T012 [US4] `TaskService.cs`、`BackupService.cs`、`BackupView.axaml`、`ReminderViewModel.cs`、`App.axaml`：文字符合使用中的系統，說明 Windows 版沒有系統通知（FR-008、FR-009）

## 階段 6：發佈與收尾

- [X] T013 `.github/workflows/build.yml`：Windows 的全部測試、啟動要發佈的壓縮檔、兩種系統都通過才發佈（FR-005、FR-013、SC-001、SC-006）
- [X] T014 `README.md`、`packaging/release-notes.md`、`docs/manual/`：Windows 的需求、安裝與第一次開啟，以及沒有測過的部分（FR-014）
- [X] T015 在「Windows 11 精簡版」虛擬機執行 `quickstart.md` 的 1～10 項，結果寫回該檔（SC-002～SC-005）
- [X] T016 更新 `CLAUDE.md`；macOS 的全部測試與打包通過，逐頁截圖和修改前比對（FR-015）
- [ ] T017 `src/Directory.Build.props`：升版 0.16.0.0（獨立 commit）
- [ ] T018 推送、在 GitHub 執行 Windows 檢查，全部通過後建立 PR

**相依**：T001、T002 → 其他工作；T002 → T009、T012；T007～T012 → T013 → T015；T016 → T017 → T018。

**合併前**：和官方軟體在同一台電腦的流程要先經使用者同意，不在這份清單內，列在 PR 的檢查清單。
