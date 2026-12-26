# 驗證方式：國外收入與 PayPal（第一階段）

```bash
dotnet test --filter "FullyQualifiedName~PayPal|FullyQualifiedName~Exchange"
EZACCOUNTING_DATA_DIR="$PWD/artifacts/dev-data" dotnet run --project src/EzAccounting.Desktop
```

1. 「憑證」頁新增銷項，幣別選 USD，輸入 1,000 與匯率 31.5，收到哪裡選「應收帳款」，儲存並過帳
2. 「PayPal」頁匯入 `tests/EzAccounting.Tests/Application/paypal-sample.csv`（假資料），核對各幣別的餘額
3. 選擇客戶付款，對應剛才的憑證，輸入收款匯率並過帳
4. 處理換匯與提領，確認「和 PayPal 的差額」一直是 0
5. 「報表」頁選擇「兌換損益計算表」

**還不能驗證**：真實的 PayPal 檔案。請使用者以自己的帳戶下載後確認，檔案只留在使用者的電腦。
