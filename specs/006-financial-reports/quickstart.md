# 驗證方式：財務報表與匯出

```bash
dotnet test --filter "FullyQualifiedName~Report|FullyQualifiedName~FinancialStatements"
# 把 PDF 與 CSV 樣本存到指定資料夾，供人工檢查
EZACCOUNTING_SNAPSHOT_DIR="$PWD/artifacts/snapshots" dotnet test --filter "FullyQualifiedName~Report"
```

## 需要真人確認

1. 用「預覽程式」開啟匯出的 PDF 並列印一頁。
2. 用 Numbers 與 Excel 開啟匯出的 CSV，中文沒有亂碼，金額可以加總。
