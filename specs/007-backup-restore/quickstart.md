# 驗證方式：備份、還原與資料保存

```bash
dotnet test --filter "FullyQualifiedName~Backup|FullyQualifiedName~Restore"
```

## 需要真人確認

1. 把備份位置設在 iCloud Drive 與外接硬碟，各備份一次。
2. 在另一台 Mac 開啟程式，選擇「從備份還原」，核對報表與附件。
3. 拔掉外接硬碟後開啟程式，待辦頁顯示備份失敗的原因。
