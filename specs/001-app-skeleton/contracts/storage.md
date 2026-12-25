# 約定：資料存放與升級腳本

後續 issue 新增資料表時，必須遵守本文件。標示「自動檢查」的項目違反時測試會失敗。

## 檔案位置

| 項目 | 位置 |
|---|---|
| 資料位置（macOS 預設） | `~/Library/Application Support/EzAccounting` |
| 資料位置（自訂） | 環境變數 `EZACCOUNTING_DATA_DIR`，必須是絕對路徑 |
| 資料庫 | `<資料位置>/ezaccounting.db` |
| 升級前備份 | `<資料位置>/Backups/ezaccounting-v<舊版本>-<yyyyMMdd-HHmmss>.db`（當地時間；同名時加 `-2`、`-3`） |

## 升級腳本

- 放在 `src/EzAccounting.Data/Migrations/`，檔名 `NNNN_小寫英文名稱.sql`，從 `0001` 連續編號。（自動檢查）
- **已合併到 `main` 的腳本不可修改**，要變更就新增下一支。程式啟動時會比對指紋。
- 不可包含 `COMMIT`、`ROLLBACK`、`BEGIN TRANSACTION`、`VACUUM`、`ATTACH`，交易由程式控制。觸發器的 `BEGIN … END` 可以使用。（自動檢查）

## 資料表

- 必須是 `STRICT`。（自動檢查）
- 主鍵只有一欄，型別 `BLOB`，並有 `CHECK (length(欄位) = 16)`；不可有 `DEFAULT`。（自動檢查；STRICT 資料表的主鍵一定不可為 NULL）
- 不可使用 `AUTOINCREMENT` 與 `randomblob()`。（自動檢查）
- 不可有 `REAL` 或 `ANY` 型別的欄位。（自動檢查）
- 金額欄位用 `INTEGER` 存最小單位，並另外存幣別代碼。
- 系統時間用 `TEXT` 存 UTC（`yyyy-MM-ddTHH:mm:ss.fffZ`）；記帳日期另存台灣當地日期（`yyyy-MM-dd`），見憲章原則 V。

## 各層的相依方向

```mermaid
flowchart TD
    D[EzAccounting.Desktop<br/>介面] --> A[EzAccounting.Application<br/>應用服務]
    A --> C[EzAccounting.Core<br/>會計核心]
    A --> T[EzAccounting.Tax<br/>稅務模組]
    A --> S[EzAccounting.Data<br/>資料存取層]
    T --> C
    S --> C
```

- 箭頭以外的參考都不允許，也不會自動得到間接參考。（自動檢查）
- 每個專案可用的套件採允許清單，新增套件要同時修改測試中的清單，並確認授權與 GPL-3.0 相容。（自動檢查）
- macOS 專屬功能只能寫在 `EzAccounting.Desktop`；應用服務以介面使用。（自動檢查）
