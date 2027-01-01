# 1. 認識與安裝

[目錄](README.md)｜[下一章：公司設定 →](02-setup.md)

▶ 觀看這一章的影片：[Mac 版](https://www.youtube.com/watch?v=O2FMokQhqU4&t=0s)（從 0:00 開始）、[Windows 版](https://www.youtube.com/watch?v=6Z5QsY2J8ao&t=0s)（從 0:00 開始）

EzAccounting 是給台灣一人公司使用的簡易會計系統，可以記錄收支與統一發票、計算營業稅 401 並產生申報檔、提醒申報期限。資料只存在您自己的電腦，程式不會上傳任何資料。

## 開始之前，請先準備

- 一台電腦，以下任一種：
  - **Mac**：Apple Silicon（M1 以後），macOS 14 以上。
  - **Windows**：Windows 11，Intel、AMD 或 Arm 處理器都可以。
- 使用 Mac 時，還要有 **Windows 電腦，或 Mac 上的 Windows 虛擬機**。財政部的申報軟體只支援 Windows，審核和上傳要在那裡完成。
- 公司的**統一編號**與**稅籍編號**。
- 上傳申報用的**工商憑證**，或報稅網站的密碼。

```mermaid
flowchart LR
    A[EzAccounting<br/>Mac 或 Windows] -->|申報檔| B[官方申報軟體<br/>Windows] -->|上傳| C[財政部]
    B -->|回來標示已申報| A
```

手冊的截圖是 macOS 版。Windows 版的內容與操作相同，只有視窗外框與字型不同。

## 下載與安裝

### Mac

1. 開啟[最新版本的下載頁面](https://github.com/doway/EzAccounting/releases/latest)。
2. 下載 `EzAccounting-macos-arm64.zip`。
3. 解壓縮，把 EzAccounting 移到「應用程式」資料夾。

### Windows

1. 開啟[最新版本的下載頁面](https://github.com/doway/EzAccounting/releases/latest)。
2. 下載 `EzAccounting-windows-x64.zip`。Arm 處理器的電腦也下載這一個，由 Windows 內建的相容功能執行。
3. 在檔案按右鍵，選「解壓縮全部」。
4. 把解壓縮後的資料夾移到固定的位置，例如「文件」，再開啟裡面的 `EzAccounting.exe`。

不需要安裝。要更新版本時，先關閉程式，再用新的檔案取代舊的。帳務資料另外放在 `%APPDATA%\EzAccounting`，更換或刪除程式都不會影響。

> [!NOTE]
> 在 Mac 上的 Windows 11 虛擬機（Arm 版）實際操作過記帳、報表、備份與還原，也用假資料在同一台虛擬機通過官方申報軟體的四個審核步驟，沒有實際上傳。Intel 與 AMD 處理器的電腦只做過自動測試，實體的 Arm 電腦沒有測試過。**沒有測試過** Windows 10。

## 第一次開啟被擋下時

### Mac

> [!NOTE]
> 這一段依 [Apple 的說明](https://support.apple.com/zh-tw/102445)整理，沒有實際操作過。

程式沒有經過 Apple 公證，第一次開啟會被 macOS 擋下。請先確認檔案是從上面的頁面下載的，然後：

1. 先開啟一次 EzAccounting，看到警告後關閉。
2. 打開「系統設定」→「隱私權與安全性」。
3. 往下捲動，按「強制打開」。

### Windows

> [!NOTE]
> 系統可能顯示警告，是依[微軟的說明](https://learn.microsoft.com/zh-tw/windows/apps/package-and-deploy/smartscreen-reputation)整理的。我們測試時沒有出現警告，所以按鈕的名稱與步驟沒有實際確認過，請以畫面為準。

程式還沒有數位簽章，系統無法確認是誰發佈的。請先確認檔案是從上面的頁面下載的。

- **出現「Windows 已保護您的電腦」**：按「其他資訊」，再按「仍要執行」。
- **「智慧型應用程式控制」擋下程式**：[微軟不提供只放行單一程式的方法](https://support.microsoft.com/zh-tw/windows/security/threat-malware-protection/smart-app-control-frequently-asked-questions)，只能關閉整個功能，電腦就少了一層保護。**不建議只為了使用本程式而關閉**，可以改用 Mac 版，或等有數位簽章的版本。要確認有沒有開啟，請看「Windows 安全性」→「應用程式與瀏覽器控制」→「智慧型應用程式控制設定」。

## 關於 EzAccounting

每次開啟程式，都會先看到這個視窗，裡面有版本、授權，以及作者 [DOWAY 多維科技](https://www.doway.com.tw/zh-tw/) 的介紹。右上角的「操作手冊」與「教學影片」會用瀏覽器開啟，按標誌、網址或產品名稱則會開啟網站。看完之後按「關閉」。之後想再看一次時，在 Mac 從螢幕最上方的選單列「EzAccounting」開啟，在 Windows 按主畫面左下角的「關於」。

<img src="images/01-about.png" width="560" alt="關於 EzAccounting 視窗，右上角有操作手冊與教學影片的連結，下方有版權與授權、作者標誌與產品連結，右下角有關閉按鈕">

第一次使用時，接著會進入公司設定。

## 移除 EzAccounting

> [!WARNING]
> **帳務資料刪除後就無法復原。** 刪除之前，請先[備份](09-reports-backup.md#備份)到其他位置。只刪除程式、保留資料的話，之後重新下載就能繼續使用。紙本憑證仍要保存，見[第 4 章](04-documents.md#附上發票的照片或-pdf)。

您自己選擇的備份位置不會受影響，不需要時請自行刪除裡面的備份檔。

### Mac

> [!NOTE]
> 檔案的位置已經確認過，但沒有照這些步驟實際移除過。

1. 結束 EzAccounting，把「應用程式」裡的 EzAccounting 移到垃圾桶。
2. 要連同帳務資料一起刪除時，在 Finder 的選單列選「前往」→「前往檔案夾…」，輸入 `~/Library/Application Support`，再刪除裡面的 `EzAccounting` 資料夾。程式自動保留的備份也在裡面，會一起刪除。
3. 系統另外記錄了選擇檔案視窗的大小與上次開啟的資料夾，檔案是 `~/Library/Preferences/com.doway.ezaccounting.plist`，裡面沒有帳務資料，可以一起刪除。

### Windows

1. 關閉 EzAccounting，刪除解壓縮後的資料夾。
2. 要連同帳務資料一起刪除時，在檔案總管上方的網址列輸入 `%APPDATA%`，再刪除裡面的 `EzAccounting` 資料夾。程式自動保留的備份也在裡面，會一起刪除。
3. 程式執行時會把元件放在 `%TEMP%\.net\EzAccounting`，裡面沒有帳務資料，可以一起刪除。

[下一章：公司設定 →](02-setup.md)
