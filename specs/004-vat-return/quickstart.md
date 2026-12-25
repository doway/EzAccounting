# 驗證方式：營業稅 401 計算與申報檔

```bash
dotnet test --filter "FullyQualifiedName~VatReturn"    # 計算、檔案、鎖定與畫面
dotnet test --filter "FullyQualifiedName~UpgradeTests" # 舊資料庫升級
```

## 在畫面上操作（使用測試資料）

1. 依 `CLAUDE.md` 的指令，用 `EZACCOUNTING_DATA_DIR` 啟動程式。
2. 設定公司：統一編號 12345675、稅籍編號 420127777、縣市桃園市、申報人測試、電話 02-12345678。
3. 在「憑證」匯入 `docs/vat-filing/testdata/case1_ok/12345675.TXT`，到「營業稅」選 2026 年 9–10 月。
4. 按「產生申報檔」選一個資料夾，內容應和 `case1_ok` 的兩個檔案相同：

```bash
cmp <資料夾>/11510/12345675.TXT docs/vat-filing/testdata/case1_ok/12345675.TXT
cmp <資料夾>/11510/12345675.TET_U docs/vat-filing/testdata/case1_ok/12345675.TET_U
```

## 需要 Windows 虛擬機的驗證

依 `docs/vat-filing/README.md` 的步驟，把產生的檔案放進官方軟體執行步驟一到四，**不要執行上傳**。優先驗證 [research.md](research.md) R6 列出的項目。
