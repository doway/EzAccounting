# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## 專案目的

EzAccounting 是給台灣一人公司使用的簡易會計系統，為 macOS 與 Windows 的單機版桌面應用程式，先以軟體開發服務業為對象。目標是讓使用者不靠會計師或記帳士，自己完成稅務申報。

整體 PRD 見 issue #1。它要拆成子 issue 逐一開發，不要直接對它執行 `/speckit-specify`。

## 目前狀態

已完成專案骨架（#3）、會計核心（#4：公司設定、科目、傳票、沖銷、關帳）、進銷項憑證（#5：匯入媒體申報檔、輸入、附件、產生傳票）、營業稅 401（#6：計算、產生申報檔、申報紀錄、結轉）、申報引導（#7：待辦、稅務行事曆、期限提醒）、財務報表（#8：損益表、資產負債表、試算表、總分類帳、日記帳、匯出 PDF 與 CSV）、備份與還原（#9：單一檔案、加密、自動備份、還原與復原），以及國外收入的第一階段（#10：PayPal 匯入與入帳、外幣憑證、年底評價、兌換損益計算表）。#10 的零稅率申報還沒開始，缺少的資訊見 `specs/008-foreign-income/handoff.md`。

- **技術棧**：.NET 10、Avalonia、SQLite，執行於 macOS Apple Silicon 與 Windows 11 x64，必要時才以 Swift 輔助。限制見 `.specify/memory/constitution.md`。
- **Windows 版**：使用者於 2027-01-01 決定正式支援（#47），0.16.0.0 起和 macOS 版一起發佈，支援 Windows 11 的 Intel、AMD 與 Arm 處理器（#59），只發佈 x64 版，Arm 由 Windows 模擬執行。沒有程式碼簽章（開啟「智慧型應用程式控制」的電腦會直接擋下），也沒有系統通知。和官方申報軟體在同一台電腦的流程，已用假資料通過四個審核步驟，沒有實際上傳。取得免費簽章的做法見 #49。
- **官方報稅軟體只支援 Windows**：查不到公開的申報 API，因此本專案只產生申報檔，檢核與上傳交給官方軟體。不要模擬官方的上傳協定，也不要保存報稅密碼或工商憑證 PIN 碼。申報檔格式見 `docs/vat-filing/README.md`。
- **會計原則**：見憲章原則 III～V。進銷項憑證的欄位、期別與扣抵規則已依官方文件訂定，出處見 `specs/003-vat-documents/research.md`；營業稅 401 的欄位、留抵、退稅與結轉見 `specs/004-vat-return/research.md`，零稅率與免稅還不支援；外幣成本、匯率與兌換損益見 `specs/008-foreign-income/research.md`；各項申報期限見 `specs/005-filing-guide/research.md`。其他稅務規則尚未訂定，不可自行假設，需先與使用者確認。
- **授權**：GPL-3.0。引入相依套件或外部程式碼時，須確認其授權與 GPL-3.0 相容。打包時由 `scripts/third-party-notices.py` 附上所有套件的授權全文；套件本身沒有附授權檔時會停止打包，要從原始專案取得並放進 `packaging/licenses/`。Windows 版內附的 .NET 執行環境適用 .NET Library License，NuGet 套件卻只標示 MIT，所以由腳本另外加上（#52）；著作權人依 GPL-3.0 第 7 條加上附加許可（`packaging/gpl-additional-permission.txt`，使用者 2027-01-01 核准），它是對外的授權，不可自行修改，引入其他人的 GPL 程式碼前要先確認是否仍然成立；不可只看套件標示的授權。

## 常用指令

需要 .NET SDK 10.0.4xx；打包另外需要 Xcode Command Line Tools。以下都在 repo 根目錄執行。

```bash
dotnet build                                              # 建置，必須 0 錯誤、0 警告
dotnet test                                               # 全部測試
dotnet test --filter "FullyQualifiedName~UlidTests"       # 單一測試類別
dotnet test --filter "FullyQualifiedName~UlidTests.系統時間倒退時仍然遞增"   # 單一測試
scripts/build-app.sh                                      # 打包成 artifacts/EzAccounting.app
scripts/build-windows.sh                                  # 在 macOS 打包成 artifacts/windows/EzAccounting-windows-x64.zip

# 執行。開發時一定要指定測試用的資料位置，否則會建立或升級使用者的正式資料庫
EZACCOUNTING_DATA_DIR="$PWD/artifacts/dev-data" dotnet run --project src/EzAccounting.Desktop
open --env EZACCOUNTING_DATA_DIR="$PWD/artifacts/dev-data" artifacts/EzAccounting.app
```

GitHub Actions（`.github/workflows/build.yml`）會在每個 PR 於 macOS 與 Windows 執行全部測試、打包兩種系統的檔案，並在 Windows 用 `packaging/windows/check-app.ps1` 實際開啟要發佈的檔案；全部通過才會發佈。**合併到 `main` 時，版號還沒有 Release 就會自動發佈**，所以合併有升版的 PR 等於對外發佈新版本；只改 `.md` 時不執行。

正式資料在 `~/Library/Application Support/EzAccounting`；升級、關帳與還原前的資料庫備份在其中的 `Backups`，備份設定在 `backup.json`。

## 架構

```mermaid
flowchart TD
    D[EzAccounting.Desktop<br/>介面] --> A[EzAccounting.Application<br/>應用服務]
    A --> C[EzAccounting.Core<br/>會計核心]
    A --> T[EzAccounting.Tax<br/>稅務模組]
    A --> S[EzAccounting.Data<br/>資料存取層]
    T --> C
    S --> C
```

- 只能依箭頭方向參考。會計核心不知道資料怎麼存，兩者由應用服務串接。
- **啟動流程**：視窗先出現，再由 `StartupService` 於背景呼叫 `DatabaseInitializer` 檢查、備份並升級資料庫；失敗時轉成中文說明，使用者可以重試。
- **帳務資料**：`Ledger` 是資料存取層唯一的入口，每次寫入是一個交易。介面只透過 `Workspace` 的各個服務使用，拿到的是應用服務自己的型別，識別碼一律是字串。
- **不可竄改的規則寫在觸發器**（`0002_accounting_core.sql`）：觸發器用 `RAISE(ABORT, '代碼')` 回報，由 `LedgerDatabase` 轉成 `AccountingError`，再由 `UserErrorException` 轉成中文。新增一種錯誤時三處都要加，少了會有測試失敗。
- **憑證**：欄位規則、期別與分錄在 `EzAccounting.Tax`（`DocumentRules`、`FilingPeriods`、`DocumentPosting`），解析 `.TXT` 在 `MediaFile`。每張憑證最多一張有效傳票，由 `DocumentStore` 在同一個交易內建立；由憑證產生的傳票不能在傳票頁修改，已過帳的要用 `Reopen`（沖銷後更正）。
- **營業稅申報**：401 的計算在 `VatReturn`，兩種申報檔的寫出與解讀在 `MediaFile`、`ReturnFile`，流程在 `VatReturnService`。產生的檔案內容保存在 `vat_return`，再次輸出時用保存的內容，不重新計算；標示已申報時會重新計算並比對，不同就要求重新產生。改動計算或寫檔後，`VatReturnServiceTests` 比對的案例（1、3、4、5、8–12、14）必須仍和 `docs/vat-filing/testdata/` 逐位元組相同；這些檔案是官方軟體審核過的原檔，不可為了讓測試通過而重新產生。
- **申報後的鎖定**：標示已申報會在同一個交易內建立結轉傳票，並由 `0004_vat_return.sql` 的觸發器鎖住該期憑證與傳票，只有從最近一期開始取消才能更正。晚收到的進項改到下一期申報。
- **待辦與引導**：期限在 `TaxCalendar`，待辦與 8 個步驟的狀態在 `TaskService`。能由資料判斷的步驟不另外記錄，`task_step` 只存使用者標示的步驟。引導文字要寫明哪些步驟沒有實測過。
- **提醒**：通知清單由 `ReminderPlan` 計算，`ReminderViewModel` 在開啟程式與 `Workspace.TasksChanged` 時全部重排；會影響期限或完成狀態的新操作都要觸發這個事件。使用 `EZACCOUNTING_DATA_DIR` 時不可呼叫系統通知，否則會取代正式資料的提醒。
- **財務報表**：加總在 `ReportStore`，組成報表在 `FinancialStatements`，六種報表都由 `ReportService` 轉成同一種表格 `Report`，畫面、`ReportFile.Csv` 與 `ReportPdf` 共用，新增欄位時不可只改其中一種。沒有年底結帳分錄：`CloseEarlierYears` 把以前年度的損益併入累積盈虧，因此期間限制在同一年。規則見 `specs/006-financial-reports/research.md`。
- **外幣與 PayPal**：明細的解析在 `PayPalFile`（只接受英文版，日期順序與時區不明時由使用者選擇，不可猜測），流程在 `PayPalService`，成本與分錄在 `ExchangePosting`，`PayPalStore` 在過帳的同一個交易內讀取餘額並計算。PayPal 科目只能由這裡入帳，傳票與憑證頁都不列出；取消只能從最近一筆開始，移動平均成本才能重算。客戶付款一定要對應銷項憑證，還有沒處理的收款時不能產生申報檔，否則會漏報銷售額。
- **年底評價**：在 `RevaluationService`，12 月 31 日過帳並在次年 1 月 1 日迴轉，用獨立的未實現科目，不影響成本；兌換損益計算表把已實現與未實現分開列示。
- **備份與還原**：備份檔的寫出與核對在 `BackupArchive`，取代資料庫在 `DatabaseRestore`，設定、排程與清理在 `BackupService`（由 `StartupService` 持有，啟動失敗時也能使用）。還原一律先在暫存資料夾核對、升級並確認有公司資料，再整份取代；取代前保留目前的資料庫。`ZipArchive` 不檢查 CRC，讀出的內容都要核對指紋。新增存放資料的檔案或資料夾時，要一併放進備份。格式見 `specs/007-backup-restore/data-model.md`。
- **PDF 字型**：macOS 用蘋方，Windows 用微軟正黑體。微軟正黑體是 TrueType，會嵌入整套字型而達數十 MB，所以由 `FontSubset` 先精簡成只有用到的字，並重做字碼對照表，否則搜尋與複製會得到部首符號（例如「目」變成 U+2F6C）。蘋方是 CFF 格式，只重做字碼對照表。介面用的蘋方（`.PingFang TC`，`hvgl` 格式）與彩色字型不能這樣處理，改由 `DrawMarked` 標記原文（ActualText），Firefox 不支援；沒有安裝完整蘋方的 Mac 可能會用到它，所以測試不可假設蘋方一定是 CFF。`SkiaSharp` 的版本必須和 Avalonia 相依的版本相同。
- **附件**：複製到資料資料夾的 `Attachments/<SHA-256>.<副檔名>` 並設為唯讀，開啟前會核對內容。介面不可暗示附上檔案後就能銷毀紙本。
- **關於**：`AboutWindow` 由 `App` 在每次開啟程式時以強制回應的方式顯示，不是由 `MainWindow` 顯示，所以測試開啟主視窗時不會出現。版權文字只寫在 `src/Directory.Build.props`。公司介紹與產品說明取自官網，視窗高度不可超過 680（有測試）。標誌 `Assets/DowayLogo.png` 是官網的原檔，不可改比例或顏色；DOWAY 名稱與標誌不在 GPL-3.0 的授權範圍內，還沒有註冊商標，不可寫成「商標」。
- **新增畫面**：繼承 `PageViewModel`，加進 `ShellViewModel` 的頁面清單，並在 `ShellView.axaml` 註冊樣板。設定 `EZACCOUNTING_SNAPSHOT_DIR` 後執行 `WorkspaceViewTests`，會把每一頁存成圖片供檢查版面。
- **外觀**：「淺色、深色、跟隨系統」存在資料資料夾的 `appearance.json`（`AppearanceSettings`），不放進備份。`AppearanceViewModel` 由 `MainWindowViewModel` 在視窗出現前建立並套用，否則會閃過另一種外觀；「公司」頁與選單列共用它。所有顏色集中在 `App.axaml`，深色不用純黑與純白，畫面裡不可寫死顏色（有測試）。`WindowTest.Snapshot` 會在兩種外觀檢查文字對比（4.5 以上），新增畫面時要呼叫它。
- **操作手冊與教學影片的連結**：網址只寫在 `HelpLinks`，主畫面、「開始使用」與「關於」共用；教學影片依系統開啟 Mac 版或 Windows 版。已安裝的舊版會一直連到原本的網址，更換影片時不可刪除原影片。
- **系統的差異**：使用中的系統由 `HostSystem` 從 `StartupService` 傳入，文字依它改變，測試可以在 Mac 檢查 Windows 的文字與畫面；判斷實際系統的程式只放在 `EzAccounting.Desktop/Platform/`。
- **輸入法**：只有數字、英文或密碼的輸入框要加 `Classes="plain"`，否則 Windows 在注音中文模式時輸入不進去；可以輸入中文的欄位不加。新增輸入框時要同時更新 `WindowsVersionTests` 的分類。
- **同一份資料只開啟一個程式**（Windows）：`Platform/SingleInstance` 依資料位置判斷，再次開啟時切換到原本的視窗。
- **寫入排隊**：`LedgerDatabase` 讓同一個程式內的寫入依序進行，只靠 SQLite 的等候時間，連續寫入時備份會一直搶不到而失敗。
- **兩種系統的備份**：`CrossSystemBackupTests` 會還原 macOS 與 Windows 實際產生的備份，這些固定檔只放假資料，不可為了讓測試通過而重新產生。
- **共用實作各只有一份**：主鍵用 `Ulid.NewUlid()` 與 `ToByteArray()`，金額用 `MinorUnits`，不可另外自行換算。
- **資料庫連線**：一律用 `DatabaseConnection.Open()`，它會啟用外鍵檢查並關閉連線集區。
- **macOS 專屬功能**（鑰匙圈、通知等）：介面定義放在 `EzAccounting.Application`，實作放在 `EzAccounting.Desktop/Platform/`，並確認在 Windows 上會回報不能使用。

`tests/EzAccounting.Tests/Rules/` 會自動檢查憲章規則，違反時測試失敗並指出檔案與行號。新增套件或專案參考時，要同時更新 `ProjectRules.cs` 的允許清單。

- **簽章與隱私政策**：`docs/code-signing-policy.md` 是申請 Windows 免費簽章（#49）要用的文件，目前還沒有簽章。新增連線、蒐集資料、修改系統設定，或在新的位置存放檔案時，要同時更新這一頁與手冊第 1 章的移除說明。

## 新增資料表

在 `src/EzAccounting.Data/Migrations/` 新增下一個編號的 `NNNN_小寫英文名稱.sql`，規則見 `specs/001-app-skeleton/contracts/storage.md`。**已合併到 `main` 的腳本不可修改**，既有資料庫會因為指紋不符而拒絕開啟。

有新腳本時，用上一版程式建立一個有資料的資料庫，存成 `tests/EzAccounting.Tests/Data/ezaccounting-<版本>.db`（只放假資料），並加進 `UpgradeTests`。

## 容易踩到的問題

- `SqliteCommand.ExecuteNonQuery()` 執行多個語句時，只要其中一句回傳資料列，後面語句的錯誤就會被默默忽略。多語句的 SQL 要逐一讀完每個結果，做法見 `DatabaseInitializer.ExecuteScript`。
- 在 `EzAccounting.Desktop` 內，`Application` 會被解讀成命名空間，要寫 `Avalonia.Application`。
- 螢幕休眠時，打包後的程式會因 Avalonia 無法啟動 RenderTimer（-6661）而直接結束，要在螢幕亮著時測試。
- `src/Directory.Build.props` 必須明確匯入根目錄的同名檔案，否則產品專案會失去「警告視為錯誤」等設定。

## 開發流程：從 issue 到 PR

本 repo 以 [Spec Kit](https://github.com/github/spec-kit) 初始化（Claude 整合、bash 腳本），流程沿用 StockOracle 的做法，何時走 SDD 則依 PageSnap 的方式，由使用者於 2026-12-25 核准。

### 開 issue

issue 內容一律使用繁體中文（台灣用語），圖一律用 mermaid。每張都指派給使用者（`flight-tom`），並加入 GitHub 看板 `doway` 11 號。

| 情境 | 標題前綴 | 類型 | labels | 看板 Status |
|---|---|---|---|---|
| 使用者說「open issue」 | `[feat]` | Feature | `P2`、`enhancement` | Backlog |
| 使用者要開重構 issue | `[refactor]` | Task | `P2`、`refactor` | Backlog |
| 缺陷 | `[bug]` | Bug | `bug` 加 `P1` 或 `P2` | Ready |
| 其他 Agent 交辦的工作 | 依內容 | 依內容 | 依內容 | Ready |

- 內容要有：背景與原始需求、範圍、需要使用者決定的事、不可破壞的既有行為、驗收標準、相關 issue。
- 其他 Agent 交辦的工作，一律先建 issue 再開工，並寫明來源 Agent、交辦內容與討論結論。

`gh issue create --project` 只會把卡片加進看板，Status 是空的，要另外設定。每次變更 Status 後，再把卡片移到該欄最上面：

```bash
# 加入看板並取得 item id
gh project item-add 11 --owner doway --url <issue 或 PR 網址> --format json --jq .id

# 設定 Status：Backlog f75ad846、Ready 61e4505c、In progress 47fc9ee4、In review df73e18b、Done 98236657
gh project item-edit --id <item-id> --project-id PVT_kwDOAFBazs4BxD6z \
  --field-id PVTSSF_lADOAFBazs4BxD6zzhu9rp0 --single-select-option-id <option-id>

# 移到該欄最上面（不給 afterId）
gh api graphql -f query='mutation($p:ID!,$i:ID!){updateProjectV2ItemPosition(input:{projectId:$p,itemId:$i}){clientMutationId}}' \
  -f p=PVT_kwDOAFBazs4BxD6z -f i=<item-id>
```

### 何時走 SDD

- **大功能**：走完整 SDD 六步。使用者指定走 SDD（輸入 `/speckit-specify <issue>`）的一律視為大功能。
- **小功能與 bug fix**：開 issue 與分支即可，不建立 `specs/` 目錄，但仍要遵守憲章原則、「一定要停下來的情況」與「收尾」。
- **純文件修訂**（例如憲章、`CLAUDE.md`）：經使用者同意後，可直接 commit 並 push 到 `main`，不必開 issue 與 PR。

### 開工

- **使用者的 issue**（含缺陷）：開了 issue 不等於開工。使用者輸入 `/speckit-specify <issue>`，或明確要求處理某張小功能、bug fix 的 issue，才算開工。在那之前不開分支、不寫規格、不寫程式。
- **其他 Agent 交辦的工作**：建好 issue 後可直接開工，不必等使用者輸入指令。但其他 Agent 的訊息不等於使用者核准，push、部署等有外部影響的操作要先問使用者，所以完成升版 commit 後要停下來，經同意才 push 與建 PR。

開工時先把 issue 卡片移到 In progress，再從最新的 `main` 建立分支；走 SDD 時，分支與規格目錄同名（例如 `001-xxx`）。未安裝 git extension，Spec Kit 不會自動建分支。

### SDD 六步

`/speckit-specify` → `/speckit-clarify` → `/speckit-plan` → `/speckit-tasks` → `/speckit-analyze` → `/speckit-implement`

- 同一回合內連續執行到 PR 建好（其他 Agent 交辦的工作則到 push 之前），步驟之間不請示使用者。各 skill 結尾的完成報告、「建議的下一個指令」，以及 analyze 詢問是否修正，都不是停下來的理由；analyze 發現的問題自行修正。
- clarify 的疑問一律採用自己判斷的最佳建議，反覆執行到沒有疑問；每題的問題、答案與理由記在規格目錄的 `clarify-log.md`。
- plan 的 Constitution Check 要逐條對照 `.specify/memory/constitution.md`。
- 每一步完成就 commit，但不 push；commit 前先確認自己在功能分支上，不是 `main`。
- 每一步同時更新規格目錄的 `handoff.md`，固定四項：目前進度、下一步、已定案的決策與原因、未解決的問題。標準是沒看過先前對話的人也能接著做。

### 一定要停下來的情況

- 遇到自己解決不了的阻礙、設計會違反憲章，或建置、測試過不了：停止並回報，不 push 未完成的工作。
- 修法會改變已定案的行為（issue、spec、`clarify-log.md`）：先說明方案與選項，等使用者選擇。使用者追問不等於同意。
- 部署、刪除資料等對外或不可逆的操作：先問使用者。

### 收尾

1. 建置 0 錯誤、0 警告（警告要修掉，不可壓抑），相關測試通過。
2. 升版另開一個獨立 commit。四段版號：新功能升第 2 段、修正升第 3 段，其後各段歸零；第 1 段只由使用者決定。測試專案不升，只改文件也不升。
3. 一次 push 全部 commit 並建立 PR。程式、測試與升版都要在此之前到齊；PR 建好後只補推文件（例如走 SDD 時，在 `handoff.md` 填上 PR 編號）。
4. PR 說明要有：`Closes #N`、變更摘要、clarify 自動採用的決策與紀錄位置（走 SDD 時）、各專案新舊版本號、實際做過的驗證、合併前檢查清單。沒跑的測試要照實寫沒跑。
5. PR 指派給使用者、加入看板，Status 設為 In review；合併後才是 Done。
6. approve 與 merge 只由使用者做。PR 的自動檢查要通過，使用者要求合併時才合併，成功後刪除遠端與本機的功能分支。有升版時，確認 Release 已自動建立。

### 影片、圖片的上傳與發文

使用者要求（2027-01-01）：影片、圖片對外的上傳與發文（YouTube、Facebook、LinkedIn 等）都由 doway-home 的 agent 負責，不論用哪個 Claude 帳號。這個 repo 的 agent 只製作素材，不自己上傳或發文，直接交給它，不必為此詢問使用者。

- 用 SendMessage 交付：檔案的絕對路徑、語言、標題、說明與貼文文案、要放的連結，以及不能寫的內容。
- doway-home 發佈後會回覆網址。它不在線上時先保留素材，等它上線再交。
- README、操作手冊、GitHub Release 與程式裡的圖片不在此限，照原本的流程處理。

### Spec Kit 檔案

`.specify/` 與 `.claude/skills/speckit-*` 的範本、腳本與 skills 由 `specify` CLI 管理。
