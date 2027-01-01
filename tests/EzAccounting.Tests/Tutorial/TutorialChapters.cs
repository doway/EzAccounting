using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using EzAccounting.Application;
using EzAccounting.Desktop;

namespace EzAccounting.Tests.Tutorial;

/// <summary>Mac 版教學影片：只有官方申報軟體的第 6、7 章在 Windows。</summary>
public sealed class MacChaptersTests() : TutorialChapters(HostSystem.Mac);

/// <summary>Windows 版教學影片：從記帳到官方軟體審核都在同一台電腦，不提 Mac。</summary>
public sealed class WindowsChaptersTests() : TutorialChapters(HostSystem.Windows);

/// <summary>
/// 教學影片裡操作 EzAccounting 的章節。今天固定為 2026-11-03，正好在 115 年 9–10 月營業稅的申報期間。
/// 各章依序操作同一間示範公司，第 5 章產生的申報檔會用在官方申報軟體的章節。
/// 兩種系統用同一套步驟，只有說明的文字不同。
/// </summary>
public abstract class TutorialChapters(HostSystem host) : TutorialRecorder("2026-11-03 09:00", host), IDisposable
{
    private const string Untested = "依官方說明整理，這部分沒有實際操作過";

    private readonly TestDirectory _outside = new();

    /// <summary>使用者自己的資料夾。路徑會出現在畫面上，錄製時用 <c>EZACCOUNTING_TUTORIAL_FILES</c> 指定適合公開的位置。</summary>
    private string Folder => Setting("EZACCOUNTING_TUTORIAL_FILES") ?? _outside.Path;

    /// <summary>申報檔存放的位置。官方軟體的章節會從 <c>C:\申報檔</c> 開始，Windows 版錄製時要指定同一個位置。</summary>
    private string ReturnFolder => Setting("EZACCOUNTING_TUTORIAL_RETURNS") ?? Path.Combine(Folder, "營業稅申報");

    /// <summary>備份要放在另一顆硬碟，Windows 版錄製時指定另一個磁碟機。</summary>
    private string BackupFolder => Setting("EZACCOUNTING_TUTORIAL_BACKUP") ?? Path.Combine(Folder, "EzAccounting 備份");

    private bool IsWindows => Host == HostSystem.Windows;

    private string OpenButton => IsWindows ? "開啟(O)" : "打開";

    private string FolderButton => IsWindows ? "選擇資料夾" : "打開";

    [AvaloniaFact]
    public async Task 教學影片的每個操作都能完成()
    {
        Directory.CreateDirectory(Folder);
        // Windows 版沒有系統通知，畫面要和實際使用時相同
        Scheduler.Access = IsWindows ? ReminderAccess.Unavailable : ReminderAccess.NotAsked;
        var window = await OpenAsync(setUp: false, isTestData: !IsWindows, host: Host);
        (window.Width, window.Height) = (1040, 660);
        Use(window);
        await Introduction(window);
        await SetUpCompany(window);
        await Vouchers(window);
        await Documents(window);
        await VatReturn(window);
        await FileReturn(window);
        await ReportsAndBackup(window);
        FinishChapter();
    }

    void IDisposable.Dispose()
    {
        _outside.Dispose();
        Dispose();
    }

    private static string? Setting(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : null;

    private async Task Introduction(MainWindow window)
    {
        Chapter(1, "認識與安裝", "這套軟體能做什麼", "下載與安裝", "第一次開啟");
        string[] flow = ["收集發票", "整理憑證", "產生申報檔", "官方軟體\n審核上傳", "標示已申報"];
        await (IsWindows ? WindowsInstallation(flow) : MacInstallation(flow));
        await Say(3, "每次開啟程式，都會先看到「關於 EzAccounting」，裡面有版本、授權和作者資訊。", async () =>
        {
            AboutWindow.Open(window);
            var about = window.OwnedWindows.OfType<AboutWindow>().Single();
            Use(about, over: window);
            await CaptureAsync();
        });
        await Say(3, "計算結果僅供參考，申報之前請自行核對。看完之後，按「關閉」。", async () =>
        {
            await Highlight(Find<SelectableTextBlock>(Current, "WarrantyText"));
            await PauseAsync(1.6);
            await Press("CloseButton");
        });
        Assert.Empty(window.OwnedWindows);
        await Say(3, "接著就會進入公司設定。下一章，我們來填寫公司資料。");
    }

    private async Task WindowsInstallation(string[] flow)
    {
        await Card(1, "EzAccounting 是給台灣一人公司使用的簡易會計系統，讓您自己記帳、自己報營業稅。", new TutorialCard(
            "自己記帳，自己報營業稅", ["記錄收入、支出與統一發票", "計算營業稅 401，並產生申報檔", "列出每一期的申報期限與步驟", "資料只存在您自己的電腦"]));
        await Card(1, "營業稅每兩個月申報一次。從記帳、產生申報檔，到用財政部的申報軟體審核和上傳，都在同一台 Windows 電腦完成。", new TutorialCard(
            "一台 Windows 電腦，從記帳做到申報", ["EzAccounting：收集發票、整理憑證、產生申報檔", "財政部的申報軟體：審核並上傳", "上傳成功後，回到 EzAccounting 標示已申報"]) { Flow = flow });
        await Card(1, "開始之前，請準備一台 Windows 11 的電腦、公司的統一編號和稅籍編號，還有上傳申報用的憑證或密碼。", new TutorialCard(
            "開始之前，請先準備", ["Windows 11 的電腦，Intel、AMD 或 Arm 處理器都可以", "公司的統一編號與稅籍編號", "上傳申報用的工商憑證，或報稅網站的密碼"]));
        await Card(2, "請到 GitHub 的發佈頁面，下載檔名是 windows x64 的壓縮檔。", new TutorialCard(
            "下載", ["開啟 github.com/doway/EzAccounting/releases/latest", "下載 EzAccounting-windows-x64.zip"]));
        await Card(2, "在壓縮檔按右鍵，選「解壓縮全部」，把資料夾放到固定的位置，再開啟裡面的 EzAccounting.exe。不需要安裝。", new TutorialCard(
            "解壓縮，直接開啟", ["在檔案按右鍵，選「解壓縮全部」", "把解壓縮後的資料夾移到固定的位置，例如「文件」", "開啟裡面的 EzAccounting.exe"]));
        await Card(2, "程式還沒有數位簽章，第一次開啟時，Windows 可能會警告。確認檔案是從發佈頁面下載的，再按「其他資訊」，選「仍要執行」。", new TutorialCard(
            "出現「Windows 已保護您的電腦」時", ["先確認檔案是從 GitHub 的發佈頁面下載的", "按「其他資訊」，再按「仍要執行」"], Untested));
        await Card(2, "電腦有開啟「智慧型應用程式控制」時，程式會直接被擋下，也沒辦法只放行這一個程式。不建議為了使用本程式，而關閉這項保護。", new TutorialCard(
            "「智慧型應用程式控制」擋下時", ["Windows 不提供只放行單一程式的方法", "不建議為了使用本程式而關閉這項保護"], Untested));
    }

    private async Task MacInstallation(string[] flow)
    {
        await Card(1, "EzAccounting 是給台灣一人公司使用的簡易會計系統，讓您自己記帳、自己報營業稅。", new TutorialCard(
            "自己記帳，自己報營業稅", ["記錄收入、支出與統一發票", "計算營業稅 401，並產生申報檔", "提醒每一期的申報期限", "資料只存在您自己的電腦"]));
        await Card(1, "營業稅每兩個月申報一次。前三個步驟在 Mac 上完成，審核和上傳要用財政部的申報軟體。", new TutorialCard(
            "每兩個月申報一次的流程", ["EzAccounting：收集發票、整理憑證、產生申報檔", "財政部的申報軟體：審核並上傳", "上傳成功後，回到 EzAccounting 標示已申報"]) { Flow = flow });
        await Card(1, "官方申報軟體只支援 Windows，所以除了 Mac，還需要一台 Windows 電腦，或是在 Mac 上安裝虛擬機。", new TutorialCard(
            "開始之前，請先準備", ["Apple Silicon 的 Mac，macOS 14 以上", "Windows 電腦，或 Mac 上的 Windows 虛擬機", "公司的統一編號與稅籍編號", "上傳申報用的工商憑證，或報稅網站的密碼"]));
        await Card(2, "請到 GitHub 的發佈頁面，下載檔名是 macos arm64 的壓縮檔，解壓縮之後，移到「應用程式」。", new TutorialCard(
            "下載與安裝", ["開啟 github.com/doway/EzAccounting/releases/latest", "下載 EzAccounting-macos-arm64.zip", "解壓縮，把 EzAccounting 移到「應用程式」資料夾"]));
        await Card(2, "第一次開啟會被 macOS 擋下，因為程式沒有經過 Apple 公證。請到「系統設定」的「隱私權與安全性」，按「強制打開」。", new TutorialCard(
            "第一次開啟被擋下時", ["先開啟一次 EzAccounting，看到警告後關閉", "打開「系統設定」→「隱私權與安全性」", "往下捲動，按「強制打開」"], Untested));
    }

    private async Task SetUpCompany(MainWindow window)
    {
        Chapter(2, "公司設定", "填寫公司資料", "認識主畫面", "補齊申報資料", "會計科目");
        await Say(1, "第一次使用時，要先填寫公司資料。標示「必填」的只有兩欄，其他的之後都可以補。");
        await Say(1, "在「公司名稱」輸入登記的全名。", () => Enter("NameBox", "教學示範有限公司"));
        await Say(1, "「帳務開始日」通常填公司的設立日。設定之後就不能修改，請先確認清楚。", () => EnterDate("OpenedOnBox", "2026-09-01"));
        await Say(1, "接著輸入八碼的統一編號，和九碼的稅籍編號。", async () =>
        {
            await Enter("BusinessTaxIdBox", "12345675");
            await Enter("TaxRegistrationBox", "420127777");
        });
        await Say(1, "「開業資本額」填已經存進銀行的金額，程式會自動記下第一張傳票。", () => Enter("CapitalBox", "500,000"));
        await Say(1, "確認沒問題，按下「完成設定」。", () => Press("FinishButton"));

        await Say(2, "設定完成後，會看到「待辦」頁。左邊的清單，可以切換到其他功能。", () => Highlight(Find<ListBox>(window, "PageList")));
        await Say(2, "上方是目前的收入、支出、預估營業稅和銀行餘額，按一下就能查看明細。", () => Highlight(Find<ItemsControl>(window, "SummaryTiles")));
        await Say(2, "中間列出每一項稅務工作的期限。", () => Highlight(Find<ListBox>(window, "TaskList")));
        await Say(2, "右邊會一步一步告訴您，這一期要做哪些事。", () => Highlight(Find<ItemsControl>(window, "StepList")));
        if (IsWindows)
        {
            await Say(2, "Windows 版目前沒有系統通知，請記得定期開啟程式，在這一頁查看期限。", async () =>
            {
                var status = Find<TextBlock>(window, "ReminderStatus");
                Assert.Contains("Windows 版還沒有系統通知", status.Text, StringComparison.Ordinal);
                await ScrollTo(status);
                await Highlight(status);
            });
            await Say(2, "左下角有「操作手冊」、「教學影片」和「關於」，需要的時候隨時可以開啟。", () =>
                Highlight(Find<HyperlinkButton>(window, "ManualLink"), Find<HyperlinkButton>(window, "VideoLink"), Find<HyperlinkButton>(window, "AboutLink")));
        }

        await Say(3, "產生申報檔之前，還要補幾項申報人的資料。請切換到「公司」頁。", () => OpenPage("公司"));
        await Say(3, "選擇公司所在的縣市。", () => Pick<Choice>("CountyBox", county => county.Name.Contains("桃園", StringComparison.Ordinal)));
        await Say(3, "再填寫申報人的姓名、電話區碼和電話。", async () =>
        {
            await Enter("FilerNameBox", "王示範");
            await Enter("PhoneAreaBox", "03");
            await Enter("PhoneBox", "1234567");
        });
        await Say(3, "填好之後，按「儲存」。", () => Press("SaveCompanyButton"));
        AssertNoError(window);

        await Say(4, "「科目」頁列出常用的會計科目，都已經準備好，一般不需要修改。", async () =>
        {
            await OpenPage("科目");
            await Highlight(Find<ListBox>(window, "AccountList"));
        });
        await Say(4, "需要更細的分類時，可以在右邊新增自己的科目。", () => Highlight(Find<TextBox>(window, "NewCodeBox"), Find<TextBox>(window, "NewNameBox"), Find<Button>(window, "AddAccountButton")));
    }

    private async Task Vouchers(MainWindow window)
    {
        Chapter(3, "傳票", "記一筆支出", "更正記錯的傳票", "其他種類");
        await Say(1, "沒有統一發票的收支，例如保險費，用「傳票」記錄。第一張開業資本額的傳票，剛才已經自動建立。", () => OpenPage("傳票"));
        await Say(1, "按「新增」。", () => Press("NewButton"));
        await Say(1, "種類預設是「支出」。先填付款的日期，再寫一句看得懂的說明。", async () =>
        {
            await EnterDate("DateBox", "2026-10-08");
            await Enter("DescriptionBox", "辦公室火災保險費");
        });
        await Say(1, "輸入金額。", () => Enter("AmountBox", "3,600"));
        await Say(1, "「用途」選擇「保險費」。", () => Pick<AccountItem>("ToBox", account => account.Code == "6120"));
        await Say(1, "「付款方式」選擇「銀行存款」。如果是自己先墊付，就選「業主（股東）往來」。", () => Pick<AccountItem>("FromBox", account => account.Code == "1113"));
        await Say(1, "下方會列出對應的借貸分錄。看不懂也沒關係，程式會確保兩邊相等。", async () =>
        {
            var lines = Find<Control>(window, "PreviewList");
            await ScrollTo(lines);
            await Highlight(lines);
        });
        await Say(1, "確認之後按「過帳」，這筆支出就正式入帳了。", () => Press("SaveAndPostButton"));
        AssertNoError(window);

        await Say(2, "已經過帳的傳票不能修改。如果發現金額打錯了，要先「沖銷」，再重新輸入正確的一張。", () => Highlight(Find<Button>(window, "ReverseButton")));
        await Say(2, "把沖銷日期改成和原來同一天，當月的金額才會正確。", () =>
            EnterDate(Find<StackPanel>(window, "DetailView").GetVisualDescendants().OfType<CalendarDatePicker>().Single(), "2026-10-08"));
        await Say(2, "按「沖銷」，再按一次確認。", async () =>
        {
            await Press("ReverseButton");
            await Press("ConfirmButton");
        });
        AssertNoError(window);
        await Say(2, "程式會新增一張借貸相反的傳票，兩張都會保留，之後查帳才找得到原因。", () => Highlight(Find<ListBox>(window, "VoucherList")));
        await Say(2, "最後，重新輸入正確的金額，再過帳一次。", async () =>
        {
            await Press("NewButton");
            await EnterDate("DateBox", "2026-10-08");
            await Enter("DescriptionBox", "辦公室火災保險費");
            await Enter("AmountBox", "3,060");
            await Pick<AccountItem>("ToBox", account => account.Code == "6120");
            await Pick<AccountItem>("FromBox", account => account.Code == "1113");
            await Press("SaveAndPostButton");
        });
        AssertNoError(window);

        await Say(3, "傳票還有其他種類。收入和轉帳的填法，和剛才一樣。", async () =>
        {
            await Press("NewButton");
            await Press(Find<ComboBox>(window, "ModeBox"));
        });
        await Say(3, "如果公司已經營業一段時間，用「期初餘額」輸入開始記帳那一天，各個科目的餘額。", async () =>
        {
            var modes = Find<ComboBox>(window, "ModeBox");
            await PauseAsync(0.4);
            await Highlight(modes.ContainerFromIndex(4)!);
            await PauseAsync(2.4);
        });
        await Say(3, "這裡先不用輸入，按「取消」離開。有統一發票的收支，要到「憑證」頁處理，我們下一章說明。", async () =>
        {
            Find<ComboBox>(window, "ModeBox").IsDropDownOpen = false;
            await CaptureAsync();
            await Press("CancelEditButton");
        });
    }

    private async Task Documents(MainWindow window)
    {
        Chapter(4, "進銷項憑證", "匯入發票", "分類與過帳", "輸入紙本發票", "附上檔案");
        var media = Path.Combine(Folder, "12345675_11510.TXT");
        await File.WriteAllTextAsync(media, MediaFileText(), Encoding.ASCII, TestContext.Current.CancellationToken);
        await Card(1, "開給客戶的發票，和買東西拿到的發票，都要登錄在「憑證」。先到財政部的電子發票平台，下載這一期的媒體申報檔。", new TutorialCard(
            "從電子發票平台下載", ["登入「電子發票整合服務平台」的營業人功能（www.einvoice.nat.gov.tw）", "下載這一期進項與銷項的媒體申報檔，副檔名是 .TXT", "平台要幾天時間產生檔案，請提早下載"], Untested));
        await Say(1, "下載之後，到「憑證」頁，按「匯入」，選擇剛才的檔案。", async () =>
        {
            await OpenPage("憑證");
            await PressToPickFile("ImportButton");
            await PickFile("選擇媒體申報檔（.TXT）", OpenButton, "12345675_11510.TXT", "12345675_11510.TXT");
            Page<DocumentsViewModel>(window).PreviewImport(media);
            await CaptureAsync();
        });
        AssertNoError(window);
        Assert.Equal(4, Page<DocumentsViewModel>(window).Import!.Preview.NewCount);
        await Say(1, "匯入之前會先預覽，這時候還沒有寫入任何資料。請核對張數和金額。");
        await Say(1, "沒問題的話，按下匯入按鈕。同一張發票重複匯入，也不會重複登錄。", () => Press("ConfirmImportButton"));
        AssertNoError(window);

        await Say(2, "剛匯入的發票還不知道用途，所以標示「待分類」。先選一張買進的發票。", () => PickRow(DocumentList(window), Row(window, "EK20000001")));
        await Say(2, "按「修改」。", () => Press("EditDocumentButton"));
        await Say(2, "填上賣方的名稱，之後比較容易辨認。", async () =>
        {
            await ScrollTo(Find<TextBox>(window, "CounterpartNameBox"));
            await Enter("CounterpartNameBox", "示範雲端主機公司");
        });
        await Say(2, "「用途」選擇「軟體及雲端服務費」，「付款方式」選擇「銀行存款」。", async () =>
        {
            await ScrollTo(Find<ComboBox>(window, "PurposeBox"));
            await Pick<AccountItem>("PurposeBox", account => account.Code == "6135");
            await Pick<AccountItem>("SettlementBox", account => account.Code == "1113");
        });
        await Say(2, "按「儲存」。", () => Press("SaveDocumentButton"));
        AssertNoError(window);
        await Say(2, "再按「過帳」，程式就會自動產生傳票，把費用和進項稅額分開記好。", () => Press("PostDocumentButton"));
        AssertNoError(window);
        await Say(2, "銷項發票的做法也一樣：選擇發票，按「修改」。", async () =>
        {
            await PickRow(DocumentList(window), Row(window, "EJ10000001"));
            await Press("EditDocumentButton");
        });
        await Say(2, "填上客戶名稱，「收入項目」選「勞務收入」，「收到哪裡」選「銀行存款」，然後儲存。還沒收到錢的，就選「應收帳款」。", async () =>
        {
            await ScrollTo(Find<TextBox>(window, "CounterpartNameBox"));
            await Enter("CounterpartNameBox", "示範客戶甲公司");
            await ScrollTo(Find<ComboBox>(window, "PurposeBox"));
            await Pick<AccountItem>("PurposeBox", account => account.Code == "4121");
            await Pick<AccountItem>("SettlementBox", account => account.Code == "1113");
            await Press("SaveDocumentButton");
        });
        AssertNoError(window);
        await Say(2, "同一個對象分類過一次之後，按「帶入過去的分類」，其他發票就會自動填好。", async () =>
        {
            await ClearSelection(window);
            await Press("ClassifyAllButton");
        });
        AssertNoError(window);
        await Say(2, "最後按「草稿全部過帳」，再按一次確認。", async () =>
        {
            await Press("PostAllButton");
            await Press("ConfirmButton");
        });
        AssertNoError(window);
        Assert.All(Page<DocumentsViewModel>(window).Items, row => Assert.Contains("已過帳", row.Status, StringComparison.Ordinal));

        await Say(3, "平台上沒有的紙本發票，要自己輸入。按「新增」。", () => Press("NewDocumentButton"));
        await Say(3, "先選擇憑證的種類。這裡以手寫的三聯式發票為例。", () => Pick<DocumentTypeItem>("TypeBox", type => type.Code == "21"));
        await Say(3, "照著發票，輸入號碼、日期、賣方的統一編號和名稱。", async () =>
        {
            await Enter("NumberBox", "EC30000001");
            await EnterDate("DocumentDateBox", "2026-10-15");
            await Enter("CounterpartTaxIdBox", "10000303");
            await Enter("CounterpartNameBox", "示範文具行");
        });
        await Say(3, "輸入未稅金額，稅額會自動算好。如果和發票上不同，以發票為準。", async () =>
        {
            await ScrollTo(Find<TextBox>(window, "DocumentAmountBox"));
            await Enter("DocumentAmountBox", "3,000");
            await Highlight(Find<TextBox>(window, "TaxBox"));
        });
        await Say(3, "有些支出的稅額不能扣抵，例如交際費，要在這裡選擇原因。這張是文具，維持「可以扣抵」。", () => Highlight(Find<ComboBox>(window, "DeductionBox")));
        await Say(3, "選擇用途和付款方式，按「儲存」，再按「過帳」。", async () =>
        {
            await ScrollTo(Find<ComboBox>(window, "PurposeBox"));
            await Pick<AccountItem>("PurposeBox", account => account.Code == "6113");
            await Pick<AccountItem>("SettlementBox", account => account.Code == "1113");
            await Press("SaveDocumentButton");
            await Press("PostDocumentButton");
        });
        AssertNoError(window);

        var photo = Path.Combine(Folder, "文具發票.pdf");
        await File.WriteAllBytesAsync(photo, "%PDF-1.4\n%%EOF\n"u8.ToArray(), TestContext.Current.CancellationToken);
        await Say(4, "可以把發票的照片或 PDF 附在憑證上，按「附上檔案」選擇。", async () =>
        {
            await ScrollTo(Find<Button>(window, "AddAttachmentButton"));
            await PressToPickFile("AddAttachmentButton");
            await PickFile("選擇憑證的 PDF 或照片", OpenButton, "文具發票.pdf", "文具發票.pdf");
            Page<DocumentsViewModel>(window).Attachments!.Add([photo]);
            await CaptureAsync();
        });
        Assert.Null(Page<DocumentsViewModel>(window).Attachments!.Error);
        await Say(4, "附上檔案只是方便查閱，紙本發票仍然要依規定保存，不可以直接丟掉。");
    }

    private async Task VatReturn(MainWindow window)
    {
        Chapter(5, "營業稅申報檔", "核對金額", "查看來源", "產生申報檔");
        await Say(1, "發票都過帳之後，到「營業稅」頁。程式會自動選擇這一次要申報的期別。", () => OpenPage("營業稅"));
        await Say(1, "最上面是計算結果，這一期應繳 16,350 元。", async () =>
        {
            Assert.Equal("應繳 16,350 元", Page<VatReturnViewModel>(window).ResultText);
            await Highlight(Find<TextBlock>(window, "VatResult"));
        });
        await Say(1, "如果有必須修正的問題，會列在這個位置，處理完才能產生申報檔。", () =>
        {
            Assert.Null(Page<VatReturnViewModel>(window).ProblemText);
            return Highlight(Find<TextBlock>(window, "VatResult"), Find<TextBlock>(window, "VatStatus"));
        });
        await Say(1, "下方是 401 申報書的各欄金額，方括號裡的數字，就是申報書上的欄位代號。", async () =>
        {
            var sections = Find<ItemsControl>(window, "VatSections");
            await ScrollTo(sections);
            await Highlight(sections);
        });

        await Say(2, "想知道金額怎麼來的，按有金額的任何一列，就會列出組成它的憑證。", () =>
            Press(Find<ItemsControl>(window, "VatSections").GetVisualDescendants().OfType<Button>().First(button => button.IsHitTestVisible)));
        await Say(2, "請和手邊的發票逐張核對，看完按「回到申報書」。", async () =>
        {
            await Highlight(Find<ItemsControl>(window, "SourceList"));
            await PauseAsync(1.4);
            await Press("HideSourcesButton");
        });

        var output = Directory.CreateDirectory(ReturnFolder).FullName;
        await Say(3, "核對無誤之後，按「產生申報檔」，選擇要存放的資料夾。", async () =>
        {
            await PressToPickFile("GenerateButton");
            await PickFile("選擇存放申報檔的資料夾", FolderButton, Path.GetFileName(output), "公司文件", Path.GetFileName(output));
            Page<VatReturnViewModel>(window).Generate(output);
            await CaptureAsync();
            await Highlight(Find<SelectableTextBlock>(window, "NoticeText"));
        });
        AssertNoError(window);
        var files = Directory.GetFiles(Path.Combine(output, "11510")).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["12345675.TET_U", "12345675.TXT"], files);
        await Card(3, $"程式會建立一個資料夾，用民國年月命名，裡面有兩個檔案，接下來要{(IsWindows ? "放進官方申報軟體" : "拿到 Windows 使用")}。", new TutorialCard(
            "產生的申報檔", ["資料夾 11510：115 年 9–10 月這一期", "12345675.TXT：進項與銷項的憑證明細", "12345675.TET_U：401 申報書"]));
        await Card(3, "產生之後，如果又修改了這一期的憑證，舊的檔案就不能用了，請重新產生一次。", new TutorialCard(
            "修改憑證之後，要重新產生", ["檔案的內容固定在產生的那一刻", "資料有變動時，「營業稅」頁會提醒您", IsWindows ? "重新產生後，官方軟體的資料夾也要換成新的檔案" : "重新產生後，在 Windows 也要換成新的檔案"]));
    }

    private async Task FileReturn(MainWindow window)
    {
        Chapter(8, "上傳與收尾", "繳稅與上傳", "標示已申報", "記下繳款", "關帳");
        string[] flow = ["一到四　審核", "五　繳稅方式登錄", "六　申報上傳"];
        await Card(1, "四個審核步驟都通過之後，還有兩個步驟，都在官方申報軟體裡完成。這部分我們沒有實際操作，請以官方說明為準。", new TutorialCard(
            "審核通過之後", ["不要關閉官方軟體，關閉後要重新審核才能上傳", "先登錄繳稅方式，再上傳申報"], Untested) { Flow = flow });
        await Card(1, "步驟五是登錄繳稅方式，預設是網際網路繳稅。如果已經先到銀行或超商繳款，要改選對應的項目。", new TutorialCard(
            "步驟五：繳稅方式登錄", ["預設：網際網路繳稅", "已經繳款：選「已赴代收稅款機構繳納」"], Untested) { Flow = flow, Active = 1 });
        await Card(1, "步驟六是申報上傳，需要工商憑證，或是報稅網站的密碼。密碼只在官方軟體輸入，EzAccounting 不會詢問。", new TutorialCard(
            "步驟六：申報上傳", ["使用工商憑證，或報稅網站的密碼", "上傳成功後，列印申報書並存成 PDF，上面有收件編號"], Untested) { Flow = flow, Active = 2 });

        await Say(2, "確定上傳成功之後，回到 EzAccounting 的「營業稅」頁，選擇申報的日期。", async () =>
        {
            await OpenPage("營業稅");
            await ScrollTo(Find<CalendarDatePicker>(window, "FiledOnBox"));
            await Highlight(Find<CalendarDatePicker>(window, "FiledOnBox"));
        });
        await Say(2, "按「標示已申報」，再按一次確認。", async () =>
        {
            await Press("MarkFiledButton");
            await PauseAsync(1.2);
            await Press("ConfirmButton");
        });
        AssertNoError(window);
        await Say(2, "標示之後，這一期的憑證會鎖住，避免不小心改到，並且自動結轉稅額。");

        await Say(3, "接著記下繳稅的那筆錢。到「傳票」頁新增，種類選擇「轉帳」。", async () =>
        {
            await OpenPage("傳票");
            await Press("NewButton");
            await Pick<EntryModeOption>("ModeBox", option => option.Name == "轉帳");
        });
        await Say(3, "輸入說明和繳納的金額。", async () =>
        {
            await EnterDate("DateBox", "2026-11-03");
            await Enter("DescriptionBox", "繳納 9–10 月營業稅");
            await Enter("AmountBox", "16,350");
        });
        await Say(3, "轉到「應付營業稅」，從「銀行存款」轉出，然後過帳。", async () =>
        {
            await Pick<AccountItem>("ToBox", account => account.Code == "2194");
            await Pick<AccountItem>("FromBox", account => account.Code == "1113");
            await Press("SaveAndPostButton");
        });
        AssertNoError(window);

        await Say(4, "最後，到「關帳」頁，關閉已經申報的月份。", () => OpenPage("關帳"));
        await Say(4, "關帳之後，這個月就不能再新增或修改任何傳票，也沒辦法重新開放。請先確認銀行往來都已經輸入。", () => Highlight(Find<ItemsControl>(window, "PeriodList")));
        await Say(4, "從九月開始，按「關帳」，再按一次確認。", () => CloseMonth(window, "2026-09"));
        await Say(4, "十月也用同樣的方式關閉。", () => CloseMonth(window, "2026-10"));
        await Say(4, "回到「待辦」，可以看到這一期完成的進度。繳完稅之後，在「繳稅」這一步按「標示完成」。", async () =>
        {
            await OpenPage("待辦");
            var button = Find<ItemsControl>(window, "StepList").GetVisualDescendants().OfType<Button>()
                .Single(button => button.Name == "MarkStepButton" && button.IsEffectivelyVisible);
            await ScrollTo(button);
            await Press(button);
        });
        AssertNoError(window);
        await Say(4, "最後，把收執聯和繳款證明附在這裡，方便以後查閱。這一期的工作就全部完成了。", async () =>
        {
            var button = Find<Button>(window, "AddAttachmentButton");
            await ScrollTo(button);
            await Highlight(button);
        });
    }

    private async Task ReportsAndBackup(MainWindow window)
    {
        Chapter(9, "報表與備份", "查看報表", "匯出報表", "自動備份", "從備份還原");
        await Say(1, "「報表」頁提供損益表、資產負債表等六種報表。", () => OpenPage("報表"));
        await Say(1, "損益表可以看出這段期間賺了多少錢。", () => Highlight(Find<ListBox>(window, "ReportList")));
        await Say(1, "從這裡切換報表。例如「資產負債表」，可以看出公司現在有多少資產和負債。", () => Pick<ReportKindOption>("ReportKindBox", kind => kind.Name == "資產負債表"));
        await Say(1, "也可以改變期間，例如只看上個月。", async () =>
        {
            await Pick<ReportKindOption>("ReportKindBox", kind => kind.Name == "損益表");
            await Pick<ReportPreset>("PresetBox", preset => preset.Name == "上月");
        });
        await Say(1, "想看明細，就按那個科目，會列出每一筆傳票。看完按「返回上一張報表」。", async () =>
        {
            var list = Find<ListBox>(window, "ReportList");
            var line = Page<ReportsViewModel>(window).Table!.Lines.First(line => line.Row.Link is { Report: not null });
            await Press(list.ContainerFromItem(line)!);
            await PauseAsync(1.6);
            await Press("BackButton");
        });
        await Say(2, "需要列印或交給別人時，按「匯出 PDF」。要用試算表整理，就按「匯出 CSV」。", () => Highlight(Find<Button>(window, "PdfButton"), Find<Button>(window, "CsvButton")));

        var folder = Directory.CreateDirectory(BackupFolder).FullName;
        await Say(3, $"資料只存在這台{(IsWindows ? "電腦" : " Mac")}，硬碟損壞就會全部遺失，所以一定要設定備份。請到「備份」頁。", () => OpenPage("備份"));
        await Say(3, "按「選擇備份位置」。建議選外接硬碟或雲端硬碟的資料夾，不要放在同一顆硬碟。", async () =>
        {
            await PressToPickFile("ChooseFolderButton");
            await PickFile("選擇備份位置", FolderButton, "EzAccounting 備份", "EzAccounting 備份", "公司文件");
            await Page<BackupViewModel>(window).ChooseFolderAsync(folder);
            await CaptureAsync();
        });
        AssertNoError(window);
        await Say(3, "選好之後會立刻備份一次。以後每天自動備份，關閉程式時，如果資料有變動也會再備份。", () => Highlight(Find<SelectableTextBlock>(window, "BackupFolder"), Find<SelectableTextBlock>(window, "LastBackup")));
        await Say(3, "備份放在雲端時，建議設定密碼。但是忘記密碼，就沒有人能救回來，請務必記在安全的地方。", async () =>
        {
            await ScrollTo(Find<TextBox>(window, "BackupPasswordBox"));
            await Highlight(Find<TextBox>(window, "BackupPasswordBox"), Find<TextBox>(window, "RepeatedPasswordBox"), Find<Button>(window, "SetPasswordButton"));
        });

        var backup = Directory.GetFiles(folder).Single();
        await Say(4, "換電腦或資料損壞時，按「從備份還原」，選擇最近的備份檔。", async () =>
        {
            await ScrollTo(Find<Button>(window, "PickBackupButton"));
            await PressToPickFile("PickBackupButton");
            await PickFile("選擇備份檔", OpenButton, Path.GetFileName(backup), Path.GetFileName(backup));
            await Page<BackupViewModel>(window).Restore.SelectAsync(backup);
            await CaptureAsync();
        });
        await Say(4, "程式會先檢查檔案，並比較備份和目前資料的差異。確認之後才按「還原」，原本的資料也會保留一份。", async () =>
        {
            var preview = Find<StackPanel>(window, "PreviewPanel");
            await ScrollTo(preview);
            await Highlight(preview);
        });
        await Say(4, "這裡只是示範，按「取消」離開。", () => Press("CancelRestoreButton"));
        await Card(4, "以上就是 EzAccounting 的完整流程。每兩個月照著「待辦」頁一步一步完成，就能自己報營業稅。", new TutorialCard(
            "每一期只要做這些事", ["匯入發票，補上紙本憑證，分類並過帳", "核對 401，產生申報檔", "在官方軟體審核、繳稅並上傳", "標示已申報、記下繳款、關帳"])
        {
            Flow = ["收集發票", "整理憑證", "產生申報檔", "官方軟體\n審核上傳", "標示已申報"],
        });
    }

    private async Task CloseMonth(MainWindow window, string month)
    {
        var row = Find<ItemsControl>(window, "PeriodList").GetVisualDescendants().OfType<Button>()
            .Single(button => button.IsEffectivelyVisible && button.CommandParameter is PeriodItem item && item.Month == month);
        await Press(row);
        await Press("ConfirmButton");
        AssertNoError(window);
    }

    private async Task ClearSelection(MainWindow window)
    {
        Page<DocumentsViewModel>(window).Selected = null;
        await CaptureAsync();
    }

    private static ListBox DocumentList(MainWindow window) => Find<ListBox>(window, "DocumentList");

    private static DocumentRow Row(MainWindow window, string number) =>
        Page<DocumentsViewModel>(window).Items.Single(row => row.Item.Number.Contains(number, StringComparison.Ordinal));

    private static void AssertNoError(MainWindow window) => Assert.Null(Shell(window).SelectedPage.Error);

    /// <summary>電子發票平台格式的媒體申報檔：兩張銷項、兩張進項，全部是假資料。</summary>
    private static string MediaFileText()
    {
        const string Company = "12345675";
        (string Format, string Month, string Buyer, string Seller, string Number, int Amount, int Tax, string Deduction)[] rows =
        [
            ("35", "11509", "10000004", Company, "EJ10000001", 100_000, 5_000, " "),
            ("35", "11510", "10000004", Company, "EJ10000002", 250_000, 12_500, " "),
            ("25", "11509", Company, "10000200", "EK20000001", 5_000, 250, "1"),
            ("25", "11510", Company, "10000200", "EK20000002", 15_000, 750, "1"),
        ];
        return string.Concat(rows.Select((row, index) => string.Create(
            CultureInfo.InvariantCulture,
            $"{row.Format}420127777{index + 1:0000000}{row.Month}{row.Buyer}{row.Seller}{row.Number}{row.Amount:000000000000}1{row.Tax:0000000000}{row.Deduction}{new string(' ', 8)}\r\n")));
    }
}
