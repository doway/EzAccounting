# 研究紀錄：Windows 版（第一版）

**日期**：2027-01-01。評估階段的結果見 issue #47。以下是設計前另外確認的事。

## R1：「金額」欄輸入不進去

- **實測**：Windows 11 ARM64 虛擬機、0.15.1.0、微軟注音，同一個腳本送出主鍵盤的 `1234`。

  | 輸入法模式 | 欄位的值 | 畫面 |
  |---|---|---|
  | 英文 | `1234` | `1234` |
  | 中文 | 空白 | 組字中的注音符號 |
  | 中文，改用數字鍵盤 | 正常 | 正常 |

- **決定**：在 Windows 對只有數字與英文的欄位設定 `InputMethod.IsInputMethodEnabled="False"`。Avalonia 會對視窗停用輸入法，離開欄位後恢復。
- **做法**：共用樣式 `TextBox.plain`，值只在 Windows 是 `False`。另外用測試檢查每個輸入框都已分類，新增欄位時才不會漏掉。
- **不採用**：把組字中的注音符號轉回數字。要知道每種輸入法的鍵盤配置，倉頡、行列等都不同。

## R2：PDF 太大

- **原因**：SkiaSharp 沒有內建精簡字型的功能，TrueType 字型會整套嵌入。蘋方不是 TrueType 格式，所以 macOS 沒有這個問題。
- **實作後發現**：同一個字形常同時對應一般的字與部首符號（「目」U+76EE 與 U+2F6C），PDF 會記成後者，搜尋不到「科目」。因此精簡時重做字碼對照表，只放用到的字。macOS 的蘋方也有同樣的現象，是這次之前就有的問題，不在範圍內；後來在 #50 修正。
- **重現**：在 Mac 用黑體產生同一頁報表。

  | 字型 | 整套嵌入 | 只留用到的字 |
  |---|---|---|
  | Heiti TC | 57.3 MB | 0.5 MB |
  | STHeiti | 17.6 MB | 0.3 MB |
  | Arial Unicode MS | 15.2 MB | 0.1 MB |
  | 蘋方（只有韓文等其他字型改變） | 0.3 MB | 0.1 MB |

- **決定**：自己清空字型裡沒有用到的字形（`FontSubset`），再交給 SkiaSharp。保留字形編號，其他資料表可以照用。報表先畫一次但不輸出，取得用到的字。
- **驗證**：逐像素比較精簡前後，Arial Unicode MS 完全相同；黑體只有筆畫邊緣的深淺不同，肉眼看不出差別。文字仍然可以搜尋與複製。
- **陷阱**：表情符號等彩色字型的圖形在另外的資料表，精簡後會消失，所以這些字型不處理（SkiaSharp 本來就只嵌入用到的圖形）。
- **不採用**：
  - 把文字畫成線條：不能搜尋與複製。
  - 附上開放授權的中文字型：執行檔增加 10 MB 以上，macOS 的外觀也會改變。
  - 加入排版或精簡字型的套件：只為了一個功能增加相依套件與授權。

## R3：`database is locked`

- **原因**：寫入鎖被占用時，`Microsoft.Data.Sqlite` 每 150 毫秒才重試一次，總共 10 秒。另一個工作連續寫入時，兩次寫入之間的空檔不到 1 毫秒，很難剛好碰到。磁碟越慢，占用的比例越高，所以在 GitHub 的主機出現。這和 Windows 無關。
- **重現**：在 Mac 讓一個工作連續寫入（每次占用 30 毫秒），另一個工作的寫入要等 1 到 4 秒，偶爾超過 10 秒而失敗。
- **決定**：同一個程式內，寫入同一個資料庫時先排隊（`System.Threading.Lock`）。.NET 的這種鎖會讓等太久的一方優先。等候上限維持 10 秒，超過時仍回報「資料庫正在使用中」。
- **不採用**：加長等候時間（沒有解決搶不到的原因）；改用 WAL（備份與還原要處理更多檔案，既有的設計是單一檔案）。

## R4：唯讀的檔案

- Windows 不能覆蓋、刪除唯讀的檔案，macOS 可以。複製檔案時也會複製唯讀屬性。
- **決定**：複製到暫存檔後立即取消唯讀；取代既有的附件前，先取消目標的唯讀屬性。
- **檢查過的其他位置**：

  | 位置 | 會不會遇到唯讀檔案 |
  |---|---|
  | `StagedBackup.Dispose`、`CleanStaging` | 不會。取出的附件由程式新建，不是唯讀；移到正式位置後才設為唯讀 |
  | `BackupArchive.ExtractDatabase` | 備份檔本身可能唯讀，但只讀取內容再寫到新檔案 |
  | 從唯讀的 `.db` 還原 | 複製內容，不複製屬性 |
  | `DatabaseRestore.ReplaceFile` | `File.Copy` 的來源是程式自己的檔案，不是唯讀 |
  | `OutputFile.Replace` | 使用者選擇覆蓋唯讀的檔案時會失敗，維持拒絕並顯示原因 |

## R5：只開啟一份

- **決定**：用 Windows 的具名事件，名稱包含資料位置的雜湊。第一份建立並等候；之後開啟的發現已經存在，就通知第一份顯示視窗，然後結束。程式結束或當掉時，系統會自動移除事件，不會留下需要清理的鎖定檔。
- 只有前景的程式可以把視窗切到最前面，所以第二份要先呼叫 `AllowSetForegroundWindow`。
- 範圍是登入中的使用者（`Local\`）。資料放在各自的使用者資料夾，不同的 Windows 帳號不會使用同一份。

## R6：發佈的形式

- **決定**：`win-x64`、自帶執行環境、單一執行檔，原生函式庫也放進去（`IncludeNativeLibrariesForSelfExtract`），第一次開啟時由 .NET 取出到使用者的暫存資料夾。壓縮檔包含 `EzAccounting.exe`、`LICENSE.txt`、`THIRD-PARTY-NOTICES.txt`。
- **理由**：直接在壓縮檔裡開啟時，Windows 只取出被點的檔案。
- 原生函式庫的 `.pdb` 約 105 MB，打包時排除。
- **授權**：和 macOS 相比，只多了 5 個套件，套件本身都附有授權檔。Windows 版的 .NET 執行環境另外適用 .NET Library License，套件裡沒有附上（2027-01-01 更正，#52）。

  | 套件 | 授權 |
  |---|---|
  | `Avalonia.Angle.Windows.Natives` | BSD 3-Clause（ANGLE） |
  | `HarfBuzzSharp.NativeAssets.Win32`、`SkiaSharp.NativeAssets.Win32` | MIT，另附第三方聲明 |
  | `Microsoft.NETCore.App.Runtime.win-x64`、`Microsoft.NETCore.App.Host.win-x64` | 單一執行檔內含的執行環境適用 [.NET Library License](https://github.com/dotnet/core/blob/main/license-information-windows.md)，其他部分是 MIT，另附第三方聲明 |

## R7：自動檢查

- GitHub 的公開 repo 可以免費使用 Windows 主機與暫存空間，所以 PR 也可以上傳壓縮檔，讓 Windows 主機啟動要發佈的同一個檔案。
- 評估時在 x64 主機分三組同時測試，每組都在 15 分鐘內完成。只發佈 x64，所以不測 ARM64。
