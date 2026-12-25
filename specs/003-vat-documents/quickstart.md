# 驗證指南：進銷項憑證

## 自動驗證

```bash
dotnet test --filter "FullyQualifiedName~MediaFileTests"        # 官方檔案解析
dotnet test --filter "FullyQualifiedName~DocumentServiceTests"  # 匯入、分類、更正、附件
dotnet test
```

## 手動驗證（用測試資料）

```bash
scripts/build-app.sh
open --env EZACCOUNTING_DATA_DIR="$PWD/artifacts/dev-data-003" artifacts/EzAccounting.app
```

1. 設定公司：帳務開始日 2026-09-01，統一編號 12345675，稅籍編號 420127777。
2. 憑證頁匯入 `docs/vat-filing/testdata/case1_ok/12345675.TXT`：應有銷項 5 列、進項 3 列，沒有問題。
3. 再匯入一次：全部顯示已存在。
4. 為一張進項選科目與付款方式，傳票頁應出現草稿；附上一個 PDF，兩頁都能開啟。
