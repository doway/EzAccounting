# 交接紀錄：專案骨架（issue #3）

## 目前進度

- [x] specify：規格完成，沒有待釐清標記
- [x] clarify：兩輪共 9 題，見 `clarify-log.md`
- [ ] plan
- [ ] tasks
- [ ] analyze
- [ ] implement

## 下一步

執行 plan：確認套件版本與授權，並先實測 Avalonia 能否在 macOS 27 執行。

## 已定案的決策與原因

- 走完整 SDD：使用者於 2026-12-25 要求開始 #3。
- Mac 優先、保留 Windows 建置能力：使用者先前決定，見 issue #3。
- clarify 自動定案的 9 題：最重要的是新臺幣以「分」存放、啟動失敗不提供刪除重建、鑰匙圈與通知的介面等第一次用到才建立。

## 未解決的問題

- Avalonia 在 macOS 27 是否正常，要實機驗證（PRD 風險 7）。
