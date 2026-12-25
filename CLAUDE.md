# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## 專案目的

EzAccounting 是給台灣一人公司使用的簡易會計系統，為 macOS 單機版桌面應用程式，先以軟體開發服務業為對象。目標是讓使用者不靠會計師或記帳士，自己完成稅務申報。

整體 PRD 見 issue #1。它要拆成子 issue 逐一開發，不要直接對它執行 `/speckit-specify`。

## 目前狀態

此 repo 尚無任何應用程式原始碼，只有基本文件與 Spec Kit 骨架。目前沒有專案檔，也沒有建置、lint 或測試指令，更沒有既定架構，請勿假設它們存在。

- **技術棧**：.NET 10 與 SQLite，執行於 macOS Apple Silicon，必要時才以 Swift 輔助。介面框架暫定 Avalonia，尚未實測。限制見 `.specify/memory/constitution.md`。
- **官方報稅軟體只支援 Windows**：查不到公開的申報 API，因此本專案只產生申報檔，檢核與上傳交給官方軟體。不要模擬官方的上傳協定，也不要保存報稅密碼或工商憑證 PIN 碼。
- **會計原則**：見憲章原則 III～V。稅務規則（例如營業稅、統一發票）尚未訂定，不可自行假設，需先與使用者確認。
- **授權**：GPL-3.0。引入相依套件或外部程式碼時，須確認其授權與 GPL-3.0 相容。

建立第一個專案後，請更新本檔：以實際的建置、執行、測試（含執行單一測試）指令與整體架構說明，取代本節。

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
6. approve 與 merge 只由使用者做。使用者要求合併時才合併，成功後刪除遠端與本機的功能分支。

### Spec Kit 檔案

`.specify/` 與 `.claude/skills/speckit-*` 的範本、腳本與 skills 由 `specify` CLI 管理。
