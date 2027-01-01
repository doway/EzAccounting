<img src="src/EzAccounting.Desktop/Assets/AppIcon.png" width="128" alt="EzAccounting 圖示">

# EzAccounting

給台灣一人公司使用的簡易會計系統，為 macOS 與 Windows 的單機版桌面應用程式，先以軟體開發服務業為對象。目標是讓使用者不靠會計師或記帳士，自己完成稅務申報。

> **還在開發中，沒有實際用來報過稅。** 申報前請自行核對，或與會計師、國稅局確認。

## 功能

- 傳票、會計科目、沖銷與關帳
- 進銷項憑證：匯入財政部平台的媒體申報檔、附件、自動產生傳票
- 營業稅 401：計算並產生申報檔，搭配申報步驟引導與期限提醒（Windows 版沒有系統通知，期限顯示在程式裡）
- 財務報表：損益表、資產負債表、試算表、總分類帳、日記帳、兌換損益計算表，可匯出 PDF 與 CSV
- PayPal 匯入、外幣憑證與兌換損益
- 備份（可加密）與還原，macOS 與 Windows 的備份可以互相還原

資料只存在自己的電腦，程式不會上傳任何資料。營業稅的審核與上傳，要在 Windows 用財政部的官方申報軟體完成。目前還不支援零稅率與免稅申報。

<img width="1086" height="757" alt="截圖 2026-12-26 下午3 16 59" src="https://github.com/user-attachments/assets/5f24330e-28ab-4816-ae80-3f6d90c99784" />
<img width="1081" height="747" alt="截圖 2026-12-26 下午2 47 05" src="https://github.com/user-attachments/assets/03042161-c241-4181-979a-42608cd58059" />

## 下載

**[下載最新版本](https://github.com/doway/EzAccounting/releases/latest)**

| 系統 | 需要 | 檔案 |
|---|---|---|
| macOS | Apple Silicon（M1 以後）的 Mac，macOS 14 以上 | `EzAccounting-macos-arm64.zip` |
| Windows | Windows 11，Intel、AMD 或 Arm 處理器都可以 | `EzAccounting-windows-x64.zip`（Arm 電腦也下載這一個） |

**macOS**：解壓縮後把 `EzAccounting.app` 移到「應用程式」。本程式沒有經過 Apple 公證，第一次開啟會被 macOS 擋下。確認檔案是從上面的頁面下載後，到「系統設定」→「隱私權與安全性」，向下捲動按「強制打開」。說明見 [Apple 支援](https://support.apple.com/zh-tw/102445)。

**Windows**：解壓縮後開啟 `EzAccounting.exe`，不需要安裝。本程式還沒有數位簽章，第一次開啟時系統可能會警告；電腦有開啟「智慧型應用程式控制」時會直接擋下，[而且不能只放行單一程式](https://support.microsoft.com/zh-tw/windows/security/threat-malware-protection/smart-app-control-frequently-asked-questions)。做法見[操作手冊](docs/manual/01-install.md#第一次開啟被擋下時)。

不再使用時，移除的方法見[操作手冊](docs/manual/01-install.md#移除-ezaccounting)。

## Code signing policy（程式碼簽章政策）

目前所有版本都沒有數位簽章，還沒有決定申請的時間。負責的人員、簽章的範圍與隱私政策，見 [Code signing policy](docs/code-signing-policy.md)。

## 使用說明

**[操作手冊](docs/manual/README.md)**：從安裝、記帳到用官方軟體審核營業稅申報，附有截圖與流程圖。

**操作教學影片**：[Mac 版](https://www.youtube.com/watch?v=O2FMokQhqU4)、[Windows 版](https://www.youtube.com/watch?v=6Z5QsY2J8ao)，各約 18 分鐘，共 9 章，有繁體中文字幕。旁白為電腦合成語音。

## 從原始碼建置

需要 .NET SDK 10.0.4xx；打包 macOS 版另外需要 Xcode Command Line Tools。

```bash
dotnet build
dotnet test
scripts/build-app.sh       # 產生 artifacts/EzAccounting.app
scripts/build-windows.sh   # 產生 artifacts/windows/EzAccounting-windows-x64.zip，可以在 macOS 執行
```

開發時請指定測試用的資料位置，避免動到正式資料：

```bash
EZACCOUNTING_DATA_DIR="$PWD/artifacts/dev-data" dotnet run --project src/EzAccounting.Desktop
```

## 作者

[DOWAY 多維科技](https://www.doway.com.tw/zh-tw/)（多維科技有限公司）。

## 授權

© 2026 多維科技有限公司。採用 [GPL-3.0](LICENSE)，不提供任何擔保。DOWAY 名稱與標誌屬於[多維科技有限公司](https://www.doway.com.tw/zh-tw/)，不在 GPL-3.0 的授權範圍內。使用到的第三方軟體與授權，打包時會寫入 `THIRD-PARTY-NOTICES.txt`：macOS 版在 `EzAccounting.app/Contents/Resources`，Windows 版在壓縮檔裡。Windows 版內附的 .NET 執行環境適用微軟的 [.NET Library License](https://dotnet.microsoft.com/dotnet_library_license.htm)，不是開放原始碼授權；著作權人依 GPL-3.0 第 7 條加上[附加許可](packaging/gpl-additional-permission.txt)，允許和它一起散布。
