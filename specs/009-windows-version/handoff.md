# 交接紀錄：Windows 版（issue #47）

## 目前進度

- [x] specify
- [x] clarify：兩輪共 10 題，見 `clarify-log.md`
- [x] plan：憲章檢查通過，研究結果見 `research.md`
- [x] tasks：18 項

## 下一步

1. analyze

## 已定案的決策與原因

- 正式支援 Windows，第一版沒有簽章與系統通知：使用者 2027-01-01 決定。
- 只支援 Windows 11 x64：使用者同意的第一版範圍是 `win-x64`；Windows 10 沒有測過。

- 金額欄輸入不進去的原因是注音中文模式，不是程式錯誤；在 Windows 對數字欄位停用輸入法。
- PDF 自己精簡字型，不新增套件，也不附上字型檔。
- `database is locked` 是等候的一方搶不到，改成同一個程式內排隊。

## 未解決的問題

- 和官方軟體同機的流程要用裝有官方軟體的虛擬機，需要使用者同意。
