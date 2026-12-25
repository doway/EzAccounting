# 工作清單：專案骨架

**輸入**：`specs/001-app-skeleton/` 的 plan.md、spec.md、research.md、data-model.md、contracts/storage.md、quickstart.md

**測試**：規格要求自動測試，每個故事都包含測試工作。

**格式**：`- [ ] 編號 [P] [故事] 說明與檔案路徑`。`[P]` 表示和同階段其他工作不同檔案、沒有相依，可以平行進行。

## 階段 1：建立專案

- [X] T001 建立 `global.json`、`Directory.Build.props`（警告視為錯誤、Nullable、禁用間接專案參考）、`Directory.Build.targets`（覆寫 `AvaloniaStats` 關閉建置遙測）、`Directory.Packages.props`（集中版本，見 research.md R2）
- [X] T002 建立 `src/Directory.Build.props`，產品版本先設為 0.0.0.0（收尾時才升版）
- [X] T003 建立 `EzAccounting.slnx` 與五個產品專案 `src/EzAccounting.{Core,Tax,Data,Application,Desktop}/*.csproj`，相依方向依 contracts/storage.md
- [X] T004 建立測試專案 `tests/EzAccounting.Tests/EzAccounting.Tests.csproj`，確認 `dotnet build` 與 `dotnet test` 可以執行
- [X] T005 [P] 建立 `.editorconfig`，並在 `.gitattributes` 固定 `.sql`、`.sh` 為 LF 換行

---

## 階段 2：共同基礎（所有故事都依賴）

- [X] T006 [P] 撰寫主鍵測試 `tests/EzAccounting.Tests/Core/UlidTests.cs`：同毫秒遞增、時鐘倒退仍遞增、低位溢位進位、位元組為 big-endian、文字往返、拒絕錯誤輸入、多執行緒不重複
- [X] T007 實作 `src/EzAccounting.Core/Ulid.cs`（值型別與產生器），依 research.md R4 與 data-model.md「主鍵 Ulid」

**檢查點**：主鍵測試通過後，才能開始使用者故事。

---

## 階段 3：使用者故事 1 — 雙擊就能開啟程式（P1）🎯 MVP

**目標**：打包成 `.app`，雙擊開啟後顯示繁體中文主視窗。

**獨立測試**：執行 `scripts/build-app.sh`，在 Finder 雙擊產出的程式，依 quickstart.md 實機驗證第 1、3、4、5 項操作。

### 測試

- [X] T008 [P] [US1] 建立沒有螢幕的介面測試環境 `tests/EzAccounting.Tests/Desktop/HeadlessApp.cs`
- [X] T009 [P] [US1] 撰寫主視窗測試 `tests/EzAccounting.Tests/Desktop/MainWindowTests.cs`：標題、版本、最小與預設尺寸、最小尺寸下內容不需捲動即可完整顯示、測試輸入欄可輸入中文、淺色與深色都能呈現

### 實作

- [X] T010 [US1] 建立 `src/EzAccounting.Desktop/Program.cs`、`App.axaml`、`App.axaml.cs`：跟隨系統外觀、選單與文字框右鍵選單使用繁體中文
- [X] T011 [US1] 建立 `src/EzAccounting.Desktop/MainWindow.axaml`、`MainWindow.axaml.cs`、`MainWindowViewModel.cs`：載入中、就緒、失敗三種畫面，以及不儲存內容的中文輸入測試欄
- [X] T012 [P] [US1] 建立 `packaging/macos/Info.plist` 與圖示 `packaging/macos/AppIcon.icns`（產生程式 `packaging/macos/make-icon.swift`）
- [X] T013 [US1] 建立 `scripts/build-app.sh`：self-contained 發佈、組成 bundle、逐一臨時簽章並驗證，輸出 `artifacts/EzAccounting.app`

**檢查點**：`.app` 可以雙擊開啟。若 Avalonia 有無法接受的問題，在此停止並回報。

---

## 階段 4：使用者故事 2 — 資料自動準備好，升級不遺失（P1）

**目標**：首次啟動自動建立資料庫；升級前先備份，失敗時完全復原。

**獨立測試**：以空資料夾、舊版資料庫、會失敗的腳本分別啟動，檢查資料庫內容與備份。

### 測試

- [X] T014 [P] [US2] 撰寫 `tests/EzAccounting.Tests/Data/DatabaseInitializerTests.cs`：全新建立、已是最新版不變更、舊版升級且資料保留、失敗時復原到原內容、指紋不符、版本較新、損毀檔、非本程式資料庫、備份內容等於升級前、備份失敗不升級、同名備份不覆蓋、資料夾無法寫入、磁碟空間不足、兩份程式同時升級、等待逾時、路徑含中文與空白
- [X] T015 [P] [US2] 撰寫 `tests/EzAccounting.Tests/Application/StartupServiceTests.cs`：環境變數改變資料位置、相對路徑拒絕、每種錯誤都有中文標題與說明、失敗後可重試、失敗不刪除原檔
- [X] T016 [US2] 在 `tests/EzAccounting.Tests/Desktop/MainWindowTests.cs` 加入啟動畫面測試：就緒畫面顯示版本與位置、自訂位置有明確標示、失敗畫面有「重試」與「開啟資料夾」且沒有刪除重建

### 實作

- [X] T017 [US2] 建立第一支腳本 `src/EzAccounting.Data/Migrations/0001_schema_migration.sql`，欄位限制依 data-model.md 的 `schema_migration.id`、`schema_migration.version`、`schema_migration.name`、`schema_migration.checksum`、`schema_migration.applied_at_utc`
- [X] T018 [US2] 實作 `src/EzAccounting.Data/MigrationScript.cs`：讀取內嵌腳本、檢查連續編號、計算指紋（data-model.md 的 `schema_migration.checksum`）
- [X] T019 [US2] 實作 `src/EzAccounting.Data/DatabaseInitializer.cs` 與 `DatabaseStartupException.cs`：開啟、快速檢查、升級、備份與復原，流程依 data-model.md「啟動狀態」與 research.md R5～R7
- [X] T020 [US2] 實作 `src/EzAccounting.Application/DataLocation.cs` 與 `StartupService.cs`：決定資料位置、把錯誤轉成中文說明
- [X] T021 [US2] 將啟動流程接到 `src/EzAccounting.Desktop/MainWindowViewModel.cs`：背景執行、重試、開啟資料夾

**檢查點**：故事 1 與 2 都能獨立運作。

---

## 階段 5：使用者故事 3 — 主鍵與金額的共用基礎正確（P2）

**目標**：後續功能可以直接使用主鍵與金額換算。

**獨立測試**：大量產生主鍵與金額，存入 SQLite 後讀出比對。

### 測試

- [X] T022 [P] [US3] 撰寫 `tests/EzAccounting.Tests/Core/MinorUnitsTests.cs`：各幣別往返、正負與零、上下限、小數位數過多與超出範圍都拒絕、不支援的幣別拒絕
- [X] T023 [P] [US3] 撰寫 `tests/EzAccounting.Tests/Data/StorageRoundTripTests.cs`：100,000 個主鍵存入後排序嚴格遞增且不重複（SC-003）；至少 10,000 組金額存入再讀出相同（SC-004）

### 實作

- [X] T024 [US3] 實作 `src/EzAccounting.Core/Currency.cs` 與 `src/EzAccounting.Core/MinorUnits.cs`，依 data-model.md「幣別 Currency」與「金額換算 MinorUnits」

**檢查點**：主鍵與金額測試全部通過。

---

## 階段 6：使用者故事 4 — 違反規則時自動擋下（P2）

**目標**：違反憲章的程式會讓測試失敗並指出位置。

**獨立測試**：每條規則的違規樣本都被抓到，現有程式碼沒有違規。

### 檢查函式（違規樣本與檢查函式一起寫，先確認樣本會失敗）

- [X] T025 [P] [US4] 建立 `tests/EzAccounting.Tests/Rules/SourceRules.cs` 與 `SourceRulesTests.cs`：資料存取層以外的 SQL 與資料庫命名空間、SQL 內插或拼接、會計核心與稅務模組及資料存取層的浮點數、`Guid`，以及介面以外各層（含應用服務）的 macOS 專屬功能（原生呼叫、作業系統判斷、啟動外部程式、系統路徑）
- [X] T026 [P] [US4] 建立 `tests/EzAccounting.Tests/Rules/ProjectRules.cs` 與 `ProjectRulesTests.cs`：專案參考方向、套件允許清單、目標框架不含平台、`AvaloniaStats` 覆寫仍有效
- [X] T027 [P] [US4] 建立 `tests/EzAccounting.Tests/Rules/SchemaRules.cs` 與 `SchemaRulesTests.cs`：腳本命名與禁用語法、實際資料庫的 STRICT、主鍵、預設值、`REAL` 與 `ANY` 欄位（contracts/storage.md「資料表」）

**檢查點**：規則檢查全部通過，且每條規則都有違規樣本。

---

## 階段 7：使用者故事 5 — 保留推出 Windows 版的可能（P3）

**目標**：同一套程式能建置出 Windows 版。

**獨立測試**：執行 `scripts/build-windows.sh`，兩種版本都是 0 錯誤、0 警告。

- [X] T028 [US5] 建立 `scripts/build-windows.sh`：平行建置 `win-arm64` 與 `win-x64`，任一有錯誤或警告就失敗

---

## 階段 8：收尾

- [X] T029 更新 `CLAUDE.md`：以實際的建置、執行、測試、單一測試、打包指令與架構說明取代「目前狀態」的過時內容
- [X] T030 依 quickstart.md 執行全部自動驗證，並量測啟動時間（SC-001）；指令逐一照 `CLAUDE.md` 的文字執行，確認不需要其他說明（SC-008）。結果記入 `specs/001-app-skeleton/handoff.md`
- [ ] T031 以獨立 commit 將 `src/Directory.Build.props` 升版為 0.1.0.0，push 並建立 PR
- [ ] T032 由使用者依 quickstart.md 執行實機驗證（SC-002），全部通過才算確認 Avalonia 可用，並可合併 PR

---

## 相依與順序

```mermaid
flowchart LR
    P1[階段 1 建立專案] --> P2[階段 2 主鍵]
    P2 --> US1[US1 桌面程式]
    P2 --> US2[US2 資料庫]
    P2 --> US3[US3 金額]
    US1 --> T021[T021 接上啟動流程]
    US2 --> T021
    US2 --> US4[US4 規則檢查]
    US3 --> US4
    T021 --> US5[US5 Windows 建置]
    US4 --> END[收尾]
    US5 --> END
```

- US1 與 US2 只在 T021 會合。US3 的 T023 需要資料庫套件，但不需要 US2 的升級流程。
- 同一故事內：測試 → 實作 → 整合。

## 平行機會

- US2 的 T014、T015 是不同檔案，可以同時撰寫。
- US4 的 T025、T026、T027 互不相依。
- 建置 `.app` 與兩種 Windows 版本可以同時執行，因為輸出資料夾不同。

## 實作策略

1. **先完成 MVP**：階段 1～3，確認 Avalonia 在 macOS 27 實際可用，再投入後面的工作。
2. 接著做資料庫（US2），它是後續每個 issue 的基礎。
3. US3 與 US4 補齊共用實作與規則檢查。
4. 最後確認 Windows 建置、更新文件、升版並建立 PR。
