# 驗證方式：申報引導、稅務行事曆與期限提醒

```bash
dotnet test --filter "FullyQualifiedName~TaxCalendar|FullyQualifiedName~TaskService|FullyQualifiedName~Reminder|FullyQualifiedName~HomeView"
```

## 需要真人確認

1. 打包後以正式資料位置開啟，在「待辦」按「開啟提醒」，系統應詢問是否允許通知。
2. 允許後，「系統設定 › 通知」應出現 EzAccounting。
3. 期限前 10、5、1 天上午 9 點應出現通知。
4. 請沒有報稅經驗的人只看畫面說明，走完一次模擬申報（**不要執行上傳**）。
