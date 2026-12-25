# 實作計畫：會計核心

**分支**：`002-accounting-core` | **日期**：2026-12-25 | **規格**：[spec.md](./spec.md)

## 摘要

新增公司、科目、期間、傳票與分錄五張資料表，用觸發器守住「借貸平衡、已過帳不可改、已關帳不可動、號碼連續」。
會計規則寫在會計核心，SQL 只在資料存取層，介面透過應用服務操作。

## 技術背景

- **語言與相依**：C# 14、.NET 10、Avalonia 12.2.2、Microsoft.Data.Sqlite 10.0.16；沒有新增套件
- **資料儲存**：沿用 #3 的 SQLite 與升級機制，新增 `0002_accounting_core.sql`
- **測試**：xUnit v3、Avalonia.Headless；竄改測試另外用沒有開外鍵檢查的原始連線
- **效能目標**：2,000 張傳票的清單 1 秒內開啟（SC-005）
- **規模**：單一使用者、單一公司、每年約 2,000 張傳票

## 憲章檢查

依憲章 v2.0.0 逐條對照。**結果：通過，沒有違反。**

| 條文 | 本功能的做法 | 結果 |
|---|---|---|
| I. 主鍵由程式以 ULID 產生 | 五張表都用 `Ulid.NewUlid().ToByteArray()`；預設科目由程式寫入，不寫在升級腳本，因為腳本無法產生 ULID | 通過 |
| II. SQL 集中且參數化 | SQL 只在 `EzAccounting.Data`，全部是固定字串加參數；既有規則測試會檢查 | 通過 |
| II. 只用 ADO.NET 或 Dapper；結構以 `.sql` 管理 | 沿用 `Microsoft.Data.Sqlite`；觸發器都在 `0002_accounting_core.sql` | 通過 |
| III. 金額 `decimal`／`INTEGER` | 分錄金額經 `MinorUnits` 換算；匯率以整數（乘一億）存放，由 `ExchangeRate` 唯一換算 | 通過 |
| III. 過帳同一交易內檢查平衡 | 過帳是一次 `UPDATE`，觸發器在同一個交易內比對借貸總額，不平衡就中止 | 通過 |
| IV. 已過帳不可改、以沖銷更正 | 觸發器拒絕修改、刪除已過帳傳票與分錄；沖銷是新的傳票，只在新傳票記錄連結 | 通過 |
| IV. 已關帳不可異動 | 傳票的日期必須落在開放的期間；沒有期間資料時也拒絕。關帳不可逆 | 通過 |
| IV. 以觸發器執行，不只靠程式 | 測試以關閉外鍵檢查的原始連線，逐一嘗試各種寫入語法 | 通過 |
| V. 記帳日期為台灣日期並另存 | `voucher_date` 與 `created_at_utc`、`posted_at_utc` 分開；期間由 `voucher_date` 的年月判斷 | 通過 |
| V. 傳票號碼另設連續編號 | `number_year`、`number_seq`；觸發器要求必須是該年度最大值加 1 | 通過 |
| 技術限制、文件語言 | 單機、.NET 10、繁體中文、mermaid | 通過 |
| 稅務規則尚未訂定 | 不處理營業稅。只使用統一編號檢查碼（財政部附件）與創業期間費用（所得稅法第 64 條），來源見 research.md | 通過 |

**設計完成後重新檢查（2026-12-25）**：結果不變。

## 專案結構

```text
src/EzAccounting.Core/          Account、JournalLine、Voucher、SimpleEntry、JournalRules、
                                AccountingException、BusinessTaxId、TaiwanDate、ExchangeRate
src/EzAccounting.Data/          Migrations/0002_accounting_core.sql、LedgerDatabase（連線與錯誤轉換）、
                                CompanyStore、AccountStore、VoucherStore、PeriodStore、
                                PresetAccounts、DatabaseBackup（由 DatabaseInitializer 抽出共用）
src/EzAccounting.Application/   Workspace（各服務的入口）、CompanyService、AccountService、
                                VoucherService、PeriodService、UserErrorException、畫面用的資料型別
src/EzAccounting.Desktop/       ShellViewModel 與各頁面（設定、傳票、科目、關帳、公司）
```

**結構決策**：介面看不到會計核心的型別（#3 的相依規則），所以應用服務提供自己的資料型別，識別碼以文字傳遞。

## 過帳流程

```mermaid
sequenceDiagram
    participant U as 介面
    participant A as 應用服務
    participant D as 資料存取層
    participant T as 觸發器
    U->>A: 過帳
    A->>D: Post(傳票)
    D->>D: BEGIN IMMEDIATE 取得寫入鎖
    D->>D: 讀取該年度最大號碼
    D->>T: UPDATE 狀態與號碼
    T-->>D: 不平衡、期間未開放、號碼不連續 → 中止並全部復原
    D-->>A: 傳票號碼
    A-->>U: 完成，或中文說明
```
