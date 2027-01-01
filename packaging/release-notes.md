給台灣一人公司使用的簡易會計系統。**還在開發中，沒有實際用來報過稅；申報前請自行核對，或與會計師、國稅局確認。**

### 下載與安裝

| 系統 | 需要 | 檔案 |
|---|---|---|
| macOS | Apple Silicon（M1 以後）的 Mac，macOS 14 以上 | `EzAccounting-macos-arm64.zip` |
| Windows | Windows 11，Intel、AMD 或 Arm 處理器都可以 | `EzAccounting-windows-x64.zip`（Arm 電腦也下載這一個） |

**macOS**

1. 解壓縮，把 `EzAccounting.app` 移到「應用程式」。
2. 第一次開啟時，macOS 會顯示無法檢查 App 是否有惡意軟體，因為本程式沒有經過 Apple 公證。確認檔案是從這個頁面下載後，到「系統設定」→「隱私權與安全性」，向下捲動按「強制打開」。說明見 [Apple 支援](https://support.apple.com/zh-tw/102445)。

**Windows**

1. 在檔案按右鍵，選「解壓縮全部」，再開啟裡面的 `EzAccounting.exe`，不需要安裝。
2. 本程式還沒有數位簽章，第一次開啟時系統可能會警告。確認檔案是從這個頁面下載後，按「其他資訊」→「仍要執行」。我們測試時沒有出現警告，所以按鈕的名稱與步驟沒有實際確認過，請以畫面為準。
3. 電腦有開啟「智慧型應用程式控制」時會直接擋下，[而且不能只放行單一程式](https://support.microsoft.com/zh-tw/windows/security/threat-malware-protection/smart-app-control-frequently-asked-questions)。不建議為了使用本程式而關閉這項保護。
4. Windows 版沒有系統通知，期限請在「待辦」頁查看。在同一台電腦接著用官方申報軟體審核，已用假資料測試通過，沒有實際上傳。

要確認下載的檔案完整，把 `.sha256` 放在同一個資料夾，在 macOS 執行 `shasum -a 256 -c EzAccounting-macos-arm64.zip.sha256`；在 Windows 的 PowerShell 執行 `Get-FileHash EzAccounting-windows-x64.zip`，再和 `.sha256` 裡的文字比對，不分大小寫。

### Code signing policy

目前所有版本都沒有數位簽章，還沒有決定申請的時間。負責的人員、簽章的範圍與隱私政策，見 [Code signing policy](https://github.com/doway/EzAccounting/blob/main/docs/code-signing-policy.md)；移除程式的方法見[操作手冊](https://github.com/doway/EzAccounting/blob/main/docs/manual/01-install.md#移除-ezaccounting)。

### 授權

採用 GPL-3.0，原始碼就是本頁標籤對應的內容。第三方軟體的授權在 `THIRD-PARTY-NOTICES.txt`：macOS 版在程式內的 `Contents/Resources`，Windows 版在壓縮檔裡。Windows 版內附的 .NET 執行環境適用微軟的 [.NET Library License](https://dotnet.microsoft.com/dotnet_library_license.htm)，使用或轉散布這個執行環境時要遵守；著作權人依 GPL-3.0 第 7 條加上[附加許可](https://github.com/doway/EzAccounting/blob/main/packaging/gpl-additional-permission.txt)，允許 EzAccounting 和它一起散布。0.16.0.0 的聲明漏了這份授權，從 0.16.1.0 起補上。
