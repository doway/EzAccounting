# 實作計畫：專案骨架

**分支**：`001-app-skeleton` | **日期**：2026-12-25 | **規格**：[spec.md](./spec.md)

## 摘要

建立可以雙擊開啟的 macOS 桌面程式，啟動時自動建立或升級本機資料庫；同時提供主鍵與金額的共用實作，並以自動測試守住憲章規則。技術選擇與實測結果見 [research.md](./research.md)。

## 技術背景

**語言與版本**：C# 14、.NET 10

**主要相依**：Avalonia 12.2.2、CommunityToolkit.Mvvm 8.4.2、Microsoft.Data.Sqlite 10.0.16

**資料儲存**：SQLite 單一檔案，放在使用者的應用程式支援資料夾

**測試**：xUnit v3、Avalonia.Headless.XUnit、Roslyn（規則檢查）

**目標平台**：macOS 14 以上的 Apple Silicon（實測 macOS 27）；另確認可建置 `win-arm64`、`win-x64`

**專案類型**：桌面應用程式

**效能目標**：雙擊到可操作不超過 3 秒

**限制**：完全離線可用；升級必須全部成功或全部不生效；不得碰觸使用者的正式資料來做測試

**規模**：單一使用者、一個視窗、一張資料表

## 憲章檢查

依憲章 v2.0.0 逐條對照。**結果：通過，沒有違反。**

| 條文 | 本功能的做法 | 結果 |
|---|---|---|
| I. 主鍵由程式以 ULID 產生 | `Ulid` 是唯一實作，以 16 位元組 big-endian 存放，不經過 `Guid`；連 `schema_migration` 也使用 ULID 主鍵。測試驗證存入後排序嚴格遞增 | 通過 |
| I. 不可由資料庫產生主鍵 | 測試查詢實際建立的資料庫結構，檢查型別、預設值與長度限制；腳本不得出現 `AUTOINCREMENT`、`randomblob()` | 通過 |
| I. 同毫秒單調遞增（SHOULD） | 時間沒有前進時改用上一個值加 1 | 通過 |
| I. 公開權杖不可用 ULID | 本功能沒有公開權杖 | 不適用 |
| II. SQL 集中於資料存取層 | SQL 只出現在 `EzAccounting.Data`；其他專案編譯時看不到 SQLite 型別（專案間接參考已停用，套件以 `PrivateAssets` 擋下）。測試檢查 | 通過 |
| II. SQL 全部參數化 | 測試檢查資料存取層的 SQL 沒有字串內插或拼接 | 通過 |
| II. 只用 ADO.NET 或 Dapper | 使用 `Microsoft.Data.Sqlite`；套件採允許清單 | 通過 |
| II. 結構變更以 `.sql` 腳本管理 | `Migrations/NNNN_名稱.sql`，內嵌於程式並比對指紋 | 通過 |
| III. 金額用 `decimal` 與整數 | `MinorUnits` 是唯一實作；會計核心、稅務、資料存取層禁用浮點數，資料表禁用 `REAL`。測試檢查 | 通過 |
| III. 借貸平衡 | 本功能沒有傳票，由 #4 處理 | 不適用 |
| IV. 已過帳不可竄改 | 本功能沒有分錄，由 #4 處理。升級機制支援觸發器腳本 | 不適用 |
| V. 記帳日期與傳票號碼 | 本功能沒有傳票。存放約定已寫入 `contracts/storage.md` | 不適用 |
| 技術限制 | .NET 10、SQLite、本機執行、不需要伺服器；沒有使用 Swift 撰寫產品功能 | 通過 |
| 文件語言與圖表 | 繁體中文、mermaid | 通過 |
| 品質關卡 | 警告視為錯誤；測試通過後以獨立 commit 升版 | 通過 |

**設計完成後重新檢查（2026-12-25）**：資料模型與約定文件沒有新增違反項目，結果不變。

## 專案結構

### 本功能的文件

```text
specs/001-app-skeleton/
├── spec.md  clarify-log.md  plan.md  research.md  data-model.md  quickstart.md
├── contracts/storage.md
├── checklists/requirements.md
├── tasks.md
└── handoff.md
```

### 原始碼

```text
EzAccounting.slnx
global.json                      # 固定 SDK 版本
Directory.Build.props            # 共同設定：警告視為錯誤、禁用間接參考
Directory.Build.targets          # 關閉 Avalonia 建置遙測
Directory.Packages.props         # 集中管理套件版本
src/
├── Directory.Build.props        # 產品版本號（四段），並匯入根目錄設定
├── EzAccounting.Core/           # 會計核心：Ulid、Currency、MinorUnits
├── EzAccounting.Tax/            # 稅務模組：目前沒有內容
├── EzAccounting.Data/           # 資料存取層：DatabaseInitializer、Migrations/*.sql
├── EzAccounting.Application/    # 應用服務：DataLocation、StartupService
└── EzAccounting.Desktop/        # 介面：App、MainWindow、檢視模型
tests/
└── EzAccounting.Tests/          # Core/ Data/ Application/ Desktop/ Rules/
packaging/macos/                 # Info.plist、圖示
scripts/                         # build-app.sh、build-windows.sh
```

**結構決定**

- 依 issue #3 分成五層。相依方向見 [contracts/storage.md](./contracts/storage.md)。
- PRD 的示意圖畫成「會計核心 → 資料存取層」，這裡改成**資料存取層參考會計核心**：會計規則不需要知道資料怎麼存，才能不靠資料庫就測試。兩者由應用服務串接。
- 測試只用一個專案。目前規模小，分類用資料夾即可。

## 主要設計

**啟動流程**：視窗先出現，再於背景執行 `StartupService.Start()`，完成後切換成「就緒」或「失敗」畫面。資料庫狀態流程見 [data-model.md](./data-model.md)。

**錯誤處理**：資料存取層丟出帶有種類的 `DatabaseStartupException`；應用服務把每一種轉成中文標題與說明；介面只負責顯示。測試確認每一種都有對應文字。

**規則檢查**：`Rules/` 的檢查函式接收原始碼或資料庫，回傳違規清單。每條規則有兩種測試：對現有程式碼必須是空的；對違規樣本必須抓到。

## 複雜度紀錄

沒有違反憲章的項目，不需要說明。
