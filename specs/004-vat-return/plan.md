# 實作計畫：營業稅 401 計算與申報檔

**分支**：`004-vat-return` | **日期**：2026-12-25 | **規格**：[spec.md](./spec.md)

## 摘要

稅務模組負責計算、寫出與解讀官方檔案；資料存取層保存申報紀錄並以觸發器鎖住已申報的憑證；
應用服務串起檢查、產生、標示已申報與取消。介面新增「營業稅」頁，公司頁增加申報人資料。

## 技術背景

- **語言與相依**：同 #5，沒有新增套件
- **資料儲存**：新增 `0004_vat_return.sql`
- **測試**：以 `docs/vat-filing/testdata/` 逐位元組比對；以 0.3.0 的資料庫測試升級
- **效能**：每期 300 張憑證，開啟申報頁 1 秒內

## 憲章檢查

依憲章 v2.0.0 逐條對照。**結果：通過，沒有違反。**

| 條文 | 本功能的做法 | 結果 |
|---|---|---|
| I. ULID 主鍵 | 兩張新表都是 16 bytes BLOB，由程式產生 | 通過 |
| II. SQL 集中且參數化 | SQL 只在 `EzAccounting.Data`；規則測試檢查 | 通過 |
| III. 金額 | 計算全程用 `decimal`；換算以總額減去銷售額得到稅額，不會多出或少掉 1 元 | 通過 |
| III. 借貸平衡 | 結轉傳票經過同樣的過帳檢查與觸發器 | 通過 |
| IV. 已過帳不可改 | 取消申報時沖銷結轉傳票，不修改原傳票 | 通過 |
| IV. 已關帳不可異動 | 結轉與沖銷都記在開放的日期 | 通過 |
| V. 記帳日期 | 申報日期為台灣日期，和標示時間分開保存 | 通過 |
| 稅務規則不可自行假設 | 每欄都有官方出處，見 research.md；沒有依據的做法不提供 | 通過 |
| 不上傳、不保存密碼 | 只寫出檔案，不連線 | 通過 |

**設計完成後重新檢查（2026-12-25）**：結果不變。

## 專案結構

```text
src/EzAccounting.Tax/           VatReturn（計算與欄位來源）、ReturnFile（.TET_U 寫出與解讀）、MediaFile.Write、
                                ReturnCheck（檔案互相核對、缺號）、VatSettlement（結轉分錄）、Counties
src/EzAccounting.Data/          0004_vat_return.sql、VatReturnStore；CompanyStore 增加欄位
src/EzAccounting.Application/   VatReturnService；DocumentService 與匯入改為略過已申報的期別
src/EzAccounting.Desktop/       VatReturnViewModel 與畫面；公司頁增加欄位
```

## 流程

```mermaid
flowchart LR
    D[這一期的憑證] --> C[計算 401]
    C --> K{檢查}
    K -->|必須修正| X[列出原因，不產生]
    K -->|通過或只有提醒| W[寫出兩個檔案]
    W --> V{讀回來核對}
    V -->|不符| X
    V -->|相符| S[保存並輸出到資料夾]
    S -->|使用者在官方軟體上傳| F[標示已申報]
    F --> R{重新計算相同？}
    R -->|不同| X
    R -->|相同| L[鎖住憑證、過帳結轉傳票]
```
