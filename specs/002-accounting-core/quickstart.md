# 驗證指南：會計核心

## 自動驗證

```bash
dotnet build
dotnet test
dotnet test --filter "FullyQualifiedName~TamperingTests"   # 只跑資料庫防竄改
```

## 手動驗證（用測試資料，不碰正式資料）

```bash
scripts/build-app.sh
open --env EZACCOUNTING_DATA_DIR="$PWD/artifacts/dev-data-002" artifacts/EzAccounting.app
```

1. 設定公司：只填名稱與帳務開始日，資本額填 100000。傳票頁應出現一張已過帳的資本額傳票。
2. 記一筆支出：500 元、文具用品、負責人代墊。看過分錄後過帳，號碼應為下一號。
3. 沖銷剛才的支出，兩張傳票應顯示對方的號碼。
4. 上個月若有期間，關帳後再嘗試新增該月傳票，應顯示拒絕原因。
