# 操作教學影片的製作方式

對應 issue #32 與 #55。影片分成 Mac 版與 Windows 版，各有 9 章，另有一支接起來的完整版；操作手冊（#33）的截圖從 Mac 版的錄製資料輸出。

影片與截圖不放進 repo，這裡只有產生它們的程式。公開的影片在 YouTube：[Mac 版](https://www.youtube.com/watch?v=O2FMokQhqU4)、[Windows 版](https://www.youtube.com/watch?v=6Z5QsY2J8ao)。

```mermaid
flowchart LR
    A[record-mac.sh 或<br/>record-windows.ps1<br/>第 1–5、8、9 章] --> R[錄製資料夾<br/>畫面與時間軸]
    B[record-window.swift<br/>擷取官方軟體的視窗] --> C[windows_chapters.py<br/>第 6、7 章]
    C --> R
    R --> D[compose.py]
    V[旁白錄音] --> D
    D --> E[各章影片與字幕]
    D --> F[完整版]
    D --> G[操作手冊截圖]
```

## 畫面怎麼來的

- **EzAccounting 的章節**（第 1–5、8、9 章）由 `tests/EzAccounting.Tests/Tutorial/` 的腳本操作真正的畫面程式，再逐張存下。視窗標題列、滑鼠游標和標示是合成時畫上去的；選擇檔案的視窗是示意圖，畫面上有註明。兩種版本共用同一份腳本，和系統有關的說明依 `HostSystem` 改變，各自在 `MacChaptersTests` 與 `WindowsChaptersTests` 執行。
- **Windows 版要在 Windows 上錄製**，文字才會是微軟正黑體，路徑也才正確。在 Mac 執行 `WindowsChaptersTests` 只能確認步驟可以完成。Windows 版的畫面與旁白不提 Mac，也不提虛擬機。
- **官方軟體的章節**（第 6、7 章）是在虛擬機實際操作官方軟體時擷取的畫面，再依旁白剪接：剪掉等待與輸入錯誤的片段，游標與標示是合成時畫上去的。離開官方軟體的提醒，影片示範按「否」，錄製時按的是「是」，後面接的是先前擷取的主畫面。桌面、工作列與檔案總管左側的資料夾換成單色，避免露出個人資料。
- 日期固定在 2026-11-03，公司是虛構的「教學示範有限公司」（12345675）。**產生的申報檔只能用來示範，不可上傳。**
- 沒有實際操作過的步驟（繳稅方式登錄、申報上傳、電子發票平台下載、macOS 的「強制打開」、Windows 的安全警告）用說明卡呈現，並標示「這部分沒有實際操作過」。

## 需要的工具

.NET SDK、ffmpeg、Python 3.10 以上（Pillow、numpy）、Xcode Command Line Tools，並在 macOS 上執行。Windows 版另外需要一台 Windows 11 來錄製，不必安裝 .NET。

## 重新製作

以下的 `錄製`、`影片`、`截圖` 都是自訂的資料夾，要放在 repo 以外或 `artifacts/` 底下。

```bash
# 1. Mac 的章節，約 2 分鐘。畫面有改動時，腳本找不到按鈕會直接失敗
docs/tutorial/record-mac.sh 錄製

# 2. 合成影片與字幕。同一章只改旁白時不必重新錄製
python3 docs/tutorial/compose.py 錄製 影片
python3 docs/tutorial/compose.py 錄製 影片 --chapters 4,5                 # 只做其中幾章
python3 docs/tutorial/compose.py 錄製 影片 --join                              # 接成完整版

# 3. 操作手冊的截圖，檔名是「章-步驟-順序」
python3 docs/tutorial/compose.py 錄製 截圖 --stills
```

### Windows 版

Windows 版的 `錄製`、`影片` 要和 Mac 版分開放。

```bash
# 1. 在 Mac 產生測試程式，連同 docs/tutorial/record-windows.ps1 放到 Windows。Arm 的電腦改用 win-arm64
dotnet publish tests/EzAccounting.Tests -c Release -r win-x64 --self-contained -o 測試程式
```

```powershell
# 2. 在 Windows 錄製，約 3 分鐘，不會出現視窗。會暫時使用 C:\公司文件、C:\申報檔、C:\Users\Public\AppData 與 E: 磁碟機，錄完就刪除
powershell -ExecutionPolicy Bypass -File record-windows.ps1 測試程式 錄製
```

```bash
# 3. 把 Windows 錄好的資料夾拿回來，加上第 6、7 章，再合成
python3 docs/tutorial/windows_chapters.py --windows 擷取畫面 錄製
python3 docs/tutorial/compose.py 錄製 影片 --edition "Windows 版"
python3 docs/tutorial/compose.py 錄製 影片 --edition "Windows 版" --join
```

錄製時設定環境變數 `EZACCOUNTING_TUTORIAL_THEME=dark` 會改用深色外觀，宣傳短片的畫面就是這樣錄的。

### 官方軟體的章節

兩種版本使用同一份擷取畫面。

```bash
swiftc -O docs/tutorial/record-window.swift -o 擷取工具
./擷取工具 "Windows 11" 擷取畫面          # 在該資料夾建立名為 stop 的檔案就會停止
python3 docs/tutorial/windows_chapters.py 擷取畫面 錄製
```

- 把第 1 步產生的 `錄製/申報檔/11510` 拿到虛擬機，依 `docs/vat-filing/README.md` 操作到步驟四（勾稽審核）為止。**不可執行步驟五與步驟六。**
- 重新擷取後，`windows_chapters.py` 裡的時間與座標都要重新對過；可以用 `--stills` 逐張確認標示的位置。
- 錄完要刪除官方軟體裡的示範公司，以及 `UpLoad\Default\11510` 裡的檔案。
- 擷取的原始畫面會拍到整個桌面和私人資料夾名稱，不可公開，也不可放進 repo。剪好之後只留下有用到的，其餘刪除。

## 旁白與字幕

- 旁白與字幕是同一份文字，寫在腳本裡。讀音和寫法不同的詞（例如 11510、401）對照 `pronunciation.json`。
- 沒有指定 `--voice-dir` 時，會用 macOS 內建的「美佳」。使用者於 2026-12-26 決定正式影片採用它。其他人要重新製作並公開時，請先自行確認 Apple 的授權條款。
- `--list-lines` 會列出每一句的代碼與讀法。改用其他旁白時，錄音以代碼為檔名，放在 `--voice-dir` 指定的資料夾；格式只要 ffmpeg 讀得懂即可。少了任何一句都會停止並指出是哪一句。
- 公開的影片要在說明欄寫明語音的來源與授權。
