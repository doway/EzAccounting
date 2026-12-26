給台灣一人公司使用的簡易會計系統。**還在開發中，沒有實際用來報過稅；申報前請自行核對，或與會計師、國稅局確認。**

### 下載與安裝

需要 Apple Silicon（M1 以後）的 Mac 與 macOS 14 以上。

1. 下載 `EzAccounting-macos-arm64.zip` 並解壓縮，把 `EzAccounting.app` 移到「應用程式」。
2. 第一次開啟時，macOS 會顯示無法檢查 App 是否有惡意軟體，因為本程式沒有經過 Apple 公證。確認檔案是從這個頁面下載後，到「系統設定」→「隱私權與安全性」，向下捲動按「強制打開」。說明見 [Apple 支援](https://support.apple.com/zh-tw/102445)。

要確認下載的檔案完整，可以把 `.sha256` 放在同一個資料夾，執行 `shasum -a 256 -c EzAccounting-macos-arm64.zip.sha256`。

### 授權

採用 GPL-3.0，原始碼就是本頁標籤對應的內容。第三方軟體的授權在程式內的 `Contents/Resources/THIRD-PARTY-NOTICES.txt`。

