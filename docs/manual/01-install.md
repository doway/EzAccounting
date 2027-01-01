# 1. 認識與安裝

[目錄](README.md)｜[下一章：公司設定 →](02-setup.md)

▶ [觀看這一章的影片](https://www.youtube.com/watch?v=O2FMokQhqU4&t=0s)（從 0:00 開始）

EzAccounting 是給台灣一人公司使用的簡易會計系統，可以記錄收支與統一發票、計算營業稅 401 並產生申報檔、提醒申報期限。資料只存在您自己的電腦，程式不會上傳任何資料。

## 開始之前，請先準備

- **Apple Silicon（M1 以後）的 Mac**，macOS 14 以上。
- **Windows 電腦，或 Mac 上的 Windows 虛擬機**。財政部的申報軟體只支援 Windows，審核和上傳要在那裡完成。
- 公司的**統一編號**與**稅籍編號**。
- 上傳申報用的**工商憑證**，或報稅網站的密碼。

```mermaid
flowchart LR
    A[Mac<br/>EzAccounting] -->|申報檔| B[Windows<br/>官方申報軟體] -->|上傳| C[財政部]
    B -->|回來標示已申報| A
```

## 下載與安裝

1. 開啟[最新版本的下載頁面](https://github.com/doway/EzAccounting/releases/latest)。
2. 下載 `EzAccounting-macos-arm64.zip`。
3. 解壓縮，把 EzAccounting 移到「應用程式」資料夾。

## 第一次開啟被擋下時

> [!NOTE]
> 這一段依 [Apple 的說明](https://support.apple.com/zh-tw/102445)整理，沒有實際操作過。

程式沒有經過 Apple 公證，第一次開啟會被 macOS 擋下。請先確認檔案是從上面的頁面下載的，然後：

1. 先開啟一次 EzAccounting，看到警告後關閉。
2. 打開「系統設定」→「隱私權與安全性」。
3. 往下捲動，按「強制打開」。

## 關於 EzAccounting

每次開啟程式，都會先看到這個視窗，裡面有版本、授權，以及作者 [DOWAY 多維科技](https://www.doway.com.tw/zh-tw/) 的介紹。右上角的「操作手冊」與「教學影片」會用瀏覽器開啟，按標誌、網址或產品名稱則會開啟網站。看完之後按「關閉」。

<img src="images/01-about.png" width="560" alt="關於 EzAccounting 視窗，右上角有操作手冊與教學影片的連結，下方有版權與授權、作者標誌與產品連結，右下角有關閉按鈕">

第一次使用時，接著會進入公司設定。

[下一章：公司設定 →](02-setup.md)
