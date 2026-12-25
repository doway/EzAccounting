# 交接紀錄：專案骨架（issue #3）

## 目前進度

- [x] specify：規格完成，沒有待釐清標記
- [x] clarify：兩輪共 9 題，見 `clarify-log.md`
- [x] plan：見 `plan.md`、`research.md`；憲章檢查通過
- [x] tasks：31 項，見 `tasks.md`
- [x] analyze：4 個涵蓋缺口已修正，沒有違反憲章的項目
- [ ] implement

## 下一步

執行 implement，先做階段 1～3，確認 Avalonia 在 macOS 27 實際可用後再繼續。

## 已定案的決策與原因

- 走完整 SDD：使用者於 2026-12-25 要求開始 #3。
- Mac 優先、保留 Windows 建置能力：使用者先前決定，見 issue #3。
- clarify 自動定案的 9 題：最重要的是新臺幣以「分」存放、啟動失敗不提供刪除重建、鑰匙圈與通知的介面等第一次用到才建立。
- Avalonia 12.2.2；ULID 自行實作；資料庫用 rollback journal 而不是 WAL；資料存取層參考會計核心（方向和 PRD 示意圖相反，理由見 `plan.md`）。

## 未解決的問題

- Avalonia 12.2.2 已確認能在 macOS 27.2.1 開啟視窗；中文輸入、深淺色切換、縮放還要用打包好的程式確認。
