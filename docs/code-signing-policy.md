# Code signing policy（程式碼簽章政策）

> [!IMPORTANT]
> **目前所有版本都沒有數位簽章，還沒有申請，也還沒有決定申請的時間。** 這一頁是預先訂好的規則，向 SignPath Foundation 申請並核准之後才會適用。進度見 [issue #49](https://github.com/doway/EzAccounting/issues/49)。

## 簽章由誰提供

核准後適用：

> Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org).

簽章之後，Windows 顯示的發行者會是 SignPath Foundation，不是[多維科技有限公司](https://www.doway.com.tw)。只有 Windows 版會簽章；macOS 版沒有經過 Apple 公證，不在這份政策的範圍。

## 負責的人員

| 角色 | 負責的事 | 人員 |
|---|---|---|
| Committers and reviewers | 修改程式，並審查其他人提出的修改 | [flight-tom](https://github.com/flight-tom) |
| Approvers | 核准每一次發佈的簽章 | [flight-tom](https://github.com/flight-tom) |

- 其他人提出的修改，要經過上面的人員審查才會合併。
- 每次發佈都要由核准人員手動核准，才能簽章。

## 簽章的範圍

- 只簽本專案的 `EzAccounting.exe`，而且必須是由 [GitHub Actions](https://github.com/doway/EzAccounting/blob/main/.github/workflows/build.yml) 從這個 repo 的原始碼自動產生的檔案。在個人電腦打包的檔案不會簽章。
- 執行檔內含第三方元件，清單與授權全文在壓縮檔裡的 `THIRD-PARTY-NOTICES.txt`。這些元件不會另外用本專案的名義簽章。內附的 .NET 執行環境適用微軟的 [.NET Library License](https://dotnet.microsoft.com/dotnet_library_license.htm)，其他第三方元件都是開放原始碼授權。

## Privacy policy（隱私政策）

> This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

- 帳務資料只存在您的電腦。程式沒有上傳資料的功能，不蒐集使用紀錄，也不會自動檢查更新。
- 按下「操作手冊」、「教學影片」或網站連結時，會用瀏覽器開啟該網站，適用該網站自己的隱私政策。
- 把備份位置設在雲端硬碟時，備份檔會由您使用的雲端服務上傳。建議先[設定備份密碼](manual/09-reports-backup.md#設定密碼)。
- 程式當掉時，作業系統可能依您的系統設定，把錯誤報告傳給微軟或 Apple。Windows 版內附的 .NET 執行環境，會在 Windows 的錯誤報告加入額外的資訊，見[微軟的說明](https://github.com/dotnet/core/blob/main/license-information-windows.md)。

營業稅的上傳由財政部的官方申報軟體執行，和本程式無關。

## 對系統的影響與移除

- 不需要安裝，也不會修改系統設定。macOS 版要先經過您同意，才會安排通知。
- 移除的方法見[操作手冊](manual/01-install.md#移除-ezaccounting)。

## 回報問題

發現檔案有異常，或對這份政策有疑問，請到 [GitHub Issues](https://github.com/doway/EzAccounting/issues) 回報。
