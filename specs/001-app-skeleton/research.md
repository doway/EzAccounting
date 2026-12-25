# 研究紀錄：專案骨架

查證與實測日期：2026-12-25。開發機：Apple M4、macOS 27.2.1、.NET SDK 10.0.405。

## R1：Avalonia 能不能在 macOS 27 使用？

- **決定**：使用 Avalonia 12.2.2，搭配 Fluent 佈景。
- **理由**：以最小程式實測，在 macOS 27.2.1 可以開啟視窗、讀到系統深色外觀、載入 SQLite，建置 0 警告。
- **限制**：[官方支援表](https://docs.avaloniaui.net/docs/supported-platforms)的第一級只列到 macOS 26，沒有 macOS 27。中文輸入、深淺色即時切換與縮放要在實作後以打包好的程式逐項確認；不能接受就停下來提出替代方案。
- **其他選項**：.NET MAUI（在 Mac 走 Mac Catalyst，偏 iPad 介面）、SwiftUI（要改用 Swift，且無法保留 Windows 版）。

## R2：套件與授權

| 套件 | 版本 | 用途 | 授權 |
|---|---|---|---|
| Avalonia、Avalonia.Desktop、Avalonia.Themes.Fluent | 12.2.2 | 介面 | MIT |
| CommunityToolkit.Mvvm | 8.4.2 | 檢視模型的屬性與命令 | MIT |
| Microsoft.Data.Sqlite | 10.0.16 | 資料庫（內含 SQLite 3.54.0） | MIT |
| SQLitePCLRaw（上者的相依） | 2.1.14 | SQLite 原生函式庫 | Apache-2.0 |
| Avalonia.Angle.Windows.Natives（Windows 版相依） | 2.1.27548 | Windows 繪圖 | BSD 三條款 |
| xunit.v3、xunit.runner.visualstudio | 3.2.2、3.1.5 | 測試 | Apache-2.0 |
| Avalonia.Headless.XUnit | 12.2.2 | 沒有螢幕的介面測試 | MIT |
| Microsoft.CodeAnalysis.CSharp | 5.6.0 | 規則檢查時解析原始碼 | MIT |
| Microsoft.NET.Test.Sdk | 18.13.0 | 測試執行 | MIT |

- 以上授權都和 GPL-3.0 相容。日後要把 `.app` 交給別人時，需附上這些套件的授權聲明；自用階段不需要。
- xunit.v3 用 3.2.2 而不是最新的 4.0.4，因為 Avalonia.Headless.XUnit 12.2.2 限定低於 4.0.0。
- Microsoft.Data.Sqlite 用 10.0.x，與 .NET 10 的支援週期一致，不用 11.0.x。
- **不加入 Dapper**：目前只有幾個查詢，直接用 ADO.NET 即可。憲章允許 Dapper，#4 需要時再加。

## R3：Avalonia 的建置遙測

- **決定**：在 `Directory.Build.targets` 以同名的空目標覆寫 `AvaloniaStats`，讓任何人在任何電腦建置都不會送出。
- **理由**：Avalonia 套件在每次建置時會把匿名統計送到廠商伺服器，[官方的關閉方式](https://github.com/AvaloniaUI/Avalonia.BuildServices)是設定環境變數 `AVALONIA_TELEMETRY_OPTOUT=1`，但每台電腦都要記得設。這只影響建置，不影響做出來的程式。
- **注意**：升級 Avalonia 時要確認目標名稱沒有改變，因此加一個測試檢查。

## R4：主鍵（ULID）自己實作還是用套件？

- **決定**：自己實作，約 100 行，放在會計核心專案。
- **做法**：值以 128 位元無號整數表示，高 48 位元是毫秒時間，低 80 位元是密碼學亂數。若時間沒有比上一個大（同一毫秒或時鐘倒退），就用「上一個值加 1」。如此一來，低位溢位時會自然進位到時間，仍然嚴格遞增。
- **理由**：憲章要求只有一份實作、維持 big-endian、同毫秒遞增。常見的 `Ulid` 套件不保證同毫秒遞增，還要再包一層；自己寫反而比較短，也少一個相依。

## R5：資料庫的開啟方式

- **日誌模式用預設的 rollback journal，不用 WAL**：WAL 會多出 `-wal`、`-shm` 檔，使用者若只複製 `.db` 檔會遺失最近的資料。單人使用不需要 WAL 的並行能力。
- **一律使用 STRICT 資料表**：SQLite 預設不檢查型別，STRICT 會拒絕把文字或浮點數寫進整數欄位，等於讓資料庫幫忙守住憲章原則 III。
- **外鍵**：每次開啟都啟用。升級時先關閉，提交前執行 `foreign_key_check`，這是 SQLite 官方建議的重建資料表做法。

## R6：升級如何做到「全部成功或全部不生效」？

- **決定**：所有待執行的腳本放在同一個 `BEGIN IMMEDIATE` 交易。取得寫入鎖之後才重新讀取版本、備份、套用、記錄、提交；任何一步失敗就全部復原。
- **理由**：SQLite 的結構變更可以復原。先取得鎖再重讀版本，可避免同時開啟兩份程式時重複升級。備份在持有鎖的期間進行，內容必定等於升級前的狀態。
- **備份要用第二個連線當來源**：SQLite 不能從正在寫入交易中的連線備份；第二個連線在第一個連線實際寫入前仍可讀取。
- **升級前的檢查也要在同一個讀取交易內**：檢查由多個查詢組成，實測兩份程式同時第一次啟動時，其中一份會在另一份剛建立完成的瞬間讀到前後不一致的狀態，誤判成別的程式的資料庫。
- **腳本不可用 `ExecuteNonQuery()` 執行**：實測發現，只要腳本中有語句回傳資料列，後面語句的錯誤就會被默默忽略，等於升級一半卻回報成功。改為逐一讀完每個結果，並有測試防止改回去。
- **備份**：用 SQLite 的線上備份功能寫到暫存檔名，通過完整性檢查後才改成正式檔名，避免留下看似完整的半成品。

## R7：如何辨識「不是我們的資料庫」？

- **決定**：在第一支腳本設定 `application_id` 為 `0x455A4143`（ASCII 的 `EZAC`）。既有且非空的檔案若數值不符就拒絕開啟。
- **理由**：避免把別的程式的 SQLite 檔誤認成空資料庫而寫入。

## R8：規則檢查用什麼做？

- **決定**：寫成一般的單元測試。C# 以 Roslyn 解析語法樹；資料庫結構則實際建立資料庫後查詢。
- **理由**：
  - 用文字搜尋會誤判註解，也看不懂字串內插；用語法樹可以分辨字串與程式碼。
  - 檢查函式吃「一段原始碼」，所以違規樣本可以直接寫在測試裡，不必在專案內放壞掉的檔案。
  - 套件採**允許清單**：每個專案能用哪些套件寫死在測試中。EF Core 或 macOS 專用套件不必逐一列黑名單，沒列入就會失敗。
- **其他選項**：自訂分析器（建置時就能提示，但開發成本高很多）、NetArchTest 等套件（只看型別相依，抓不到字串裡的 SQL）。

## R9：打包成 `.app`

- **決定**：以 shell 腳本 `scripts/build-app.sh` 執行 self-contained 單一執行檔發佈、組成 bundle、寫入 `Info.plist`，再用臨時簽章（ad-hoc）逐一簽署原生函式庫，最後簽 bundle。
- **理由**：
  - self-contained 才能做到「不要求另外安裝執行環境」，實測約 161 MB，可以接受。
  - 單一執行檔讓 bundle 內只剩主程式與 4 個原生函式庫，不必逐一簽署上百個受控組件。
  - 預先編譯（ReadyToRun）讓平常的啟動時間從約 1.1 秒縮短到約 0.7 秒，代價是多約 54 MB。
  - 打包後第一次啟動較慢，約 2.5 秒（未預先編譯時最慢 2.9 秒），推測是系統第一次檢查簽章與載入檔案。
  - Apple Silicon 規定執行檔必須有簽章，臨時簽章不需要開發者帳號。[Avalonia 文件](https://docs.avaloniaui.net/docs/distribution-publishing/macos)建議不要用 `--deep`，要逐一簽署。
  - 不裁剪（trimming）、不用 Native AOT：體積會變小，但可能在執行時才出錯，現在沒有必要冒險。
- 最低系統版本設為 macOS 14（Avalonia 第二級支援的最舊版本），**只在 macOS 27 實測過**。
- bundle 識別碼先用 `com.doway.ezaccounting`。開始使用鑰匙圈或通知後就不宜再改。

## R10：Windows 版

- **決定**：以 `dotnet publish -r win-arm64` 與 `win-x64` 在 Mac 上交叉建置。
- **理由**：實測兩者都是 0 錯誤、0 警告。只確認建置得出來，沒有在 Windows 上執行。
- 兩種版本平行建置時各用獨立的 `--artifacts-path`，因為共用 `obj` 會互相覆蓋。

## R11：中文字型

- **決定**：指定 `PingFang TC`，並關閉字型的 `locl` 功能。
- **理由**：不指定時，共用漢字可能顯示成其他地區的字形。實測在台灣語系下，`locl` 會把「，。」換成偏左下的樣式；關閉後恢復臺灣慣用的置中。
