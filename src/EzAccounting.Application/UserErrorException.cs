using EzAccounting.Core;
using EzAccounting.Data;

namespace EzAccounting.Application;

/// <summary>可以直接顯示給使用者的錯誤，訊息說明原因與處理方式。發生時資料沒有任何改變。</summary>
public sealed class UserErrorException(string message, Exception? inner = null) : Exception(message, inner)
{
    internal static T Translate<T>(Func<T> action)
    {
        try
        {
            return action();
        }
        catch (AccountingException exception)
        {
            throw new UserErrorException(Describe(exception.Error, exception.Detail), exception);
        }
        catch (StorageException exception)
        {
            throw new UserErrorException(Describe(exception.Error), exception);
        }
    }

    internal static void Translate(Action action) => Translate(() =>
    {
        action();
        return true;
    });

    internal static string Describe(StorageError error) => error switch
    {
        StorageError.Busy => "資料庫正在使用中，可能另一個 EzAccounting 正在寫入。請稍候再試。",
        StorageError.DiskFull => "磁碟空間不足，資料沒有儲存。請清出空間後再試。",
        StorageError.AccessDenied => "無法寫入資料庫，資料沒有儲存。請確認資料夾可以寫入。",
        StorageError.Corrupt => "資料庫檔案可能已損毀。請停止使用並保留檔案，改用備份還原。",
        StorageError.BackupFailed => "無法建立備份，因此沒有進行這個操作。請確認磁碟空間足夠、資料夾可以寫入。",
        StorageError.AttachmentMissing => "找不到附件檔案，可能已被移走或刪除。請從備份找回，或重新附上檔案。",
        StorageError.AttachmentChanged => "附件的內容和登錄時不同，可能已被修改。請重新附上原始檔案。",
        StorageError.AttachmentTypeNotAllowed => "只能附加 PDF、JPEG、PNG 或 HEIC 檔案。",
        StorageError.AttachmentSizeNotAllowed => "附件不能是空檔案，也不能超過 50 MB。",
        StorageError.AttachmentFailed => "無法讀取或儲存附件。請確認磁碟空間足夠、檔案可以讀取，而且沒有被其他程式開啟。",
        StorageError.BackupFolderMissing => "找不到備份位置。如果是外接硬碟，請確認已經接上。",
        StorageError.BackupWriteFailed => "無法寫入備份位置。請確認空間足夠、資料夾可以寫入，外接硬碟仍然接著。",
        StorageError.BackupUnreadable => "無法讀取這個備份檔。請確認檔案存在、可以讀取，而且磁碟空間足夠。",
        StorageError.BackupInvalid => "這不是 EzAccounting 的備份檔。",
        StorageError.BackupDamaged => "這個備份檔已損毀或不完整，不能還原。目前的資料沒有改變，請改用其他備份。",
        StorageError.BackupPasswordWrong => "密碼錯誤，或備份檔已損毀。請確認密碼後再試。",
        StorageError.BackupNewer => "這份備份由較新的版本建立。請先更新 EzAccounting，再還原。",
        StorageError.BackupEmpty => "這份備份沒有公司資料，不能還原。",
        StorageError.RestoreFailed => "還原沒有完成，資料庫維持原本的內容。請確認磁碟空間足夠、資料夾可以寫入，再試一次。",
        StorageError.Unexpected => "資料庫發生未預期的錯誤，資料沒有儲存。",
        _ => throw new ArgumentOutOfRangeException(nameof(error), error, null),
    };

    internal static string Describe(AccountingError error, string detail) => error switch
    {
        AccountingError.CompanyExists => "公司已經設定過了。",
        AccountingError.CompanyLocked => "帳務開始日設定後不能修改。",
        AccountingError.AccountExists => "已經有相同編號的科目，請換一個編號。",
        AccountingError.AccountInUse => "這個科目已經用在傳票或憑證上，不能刪除，也不能改編號或類別。不再使用時可以停用。",
        AccountingError.AccountLocked => "這是程式需要的科目，不能刪除。",
        AccountingError.AccountMissing => "找不到這個科目，請重新選擇。",
        AccountingError.AccountInactive => $"科目「{detail}」已停用，請改選其他科目，或先重新啟用它。",
        AccountingError.PeriodNotOpen => "這個月份已經關帳，不能再新增或修改。請改用還沒關帳的日期。",
        AccountingError.PeriodNotEnded => "這個月還沒結束，月底過後才能關帳。",
        AccountingError.PeriodNotNext => "會計期間必須連續，不能跳過月份。",
        AccountingError.PeriodEarlierOpen => detail.Length > 0 ? $"必須依順序關帳，請先關 {detail}。" : "必須依順序關帳，請先關較早的月份。",
        AccountingError.PeriodHasDrafts => $"這個月還有 {detail} 張草稿，請先過帳或刪除，再關帳。",
        AccountingError.PeriodLocked => "這個月份已經關帳，不能再變更。",
        AccountingError.VoucherMissing => "找不到這張傳票，可能已經被刪除。",
        AccountingError.VoucherPosted => "已過帳的傳票不能修改或刪除。要更正時請用「沖銷」。",
        AccountingError.VoucherLocked => "這張傳票的識別資料不能變更。",
        AccountingError.VoucherMustStartAsDraft => "傳票必須先存成草稿再過帳。",
        AccountingError.VoucherBeforeOpening => "日期早於帳務開始日。成立前的支出請填帳務開始日，並在說明寫上實際日期。",
        AccountingError.VoucherInFuture => "日期不能晚於今天，請確認年份是否正確。",
        AccountingError.VoucherTooFewLines => "至少要有兩筆分錄才能過帳。",
        AccountingError.VoucherUnbalanced => $"借方與貸方相差 {detail} 元，請修正後再過帳。",
        AccountingError.VoucherNumberNotNext => "傳票號碼已被使用，請再過帳一次。",
        AccountingError.VoucherAlreadyReversed => "這張傳票已經沖銷過了。",
        AccountingError.ReversalTargetInvalid => "只有已過帳、而且本身不是沖銷的傳票才能沖銷。",
        AccountingError.ReversalBeforeOriginal => "沖銷日期不能早於原傳票的日期。",
        AccountingError.ReversalMismatch => "沖銷傳票的內容和原傳票不相符。",
        AccountingError.LineAmountInvalid => $"第 {detail} 筆分錄的金額不正確：借方或貸方只能填一邊，必須大於 0，最多兩位小數。",
        AccountingError.LineLocked => "這筆分錄不能變更。",
        AccountingError.VoucherFromDocument => "這張傳票是由憑證產生的，請到憑證頁修改。",
        AccountingError.DocumentExists => "這張發票已經登錄過了。",
        AccountingError.DocumentLocked => "憑證不能刪除，移除登錄後也不能再修改。",
        AccountingError.DocumentMissing => "找不到這張憑證，請重新整理。",
        AccountingError.DocumentPosted => "這張憑證的傳票已經過帳，不能修改金額、種類或分類，也不能移除。請先用「沖銷後更正」。",
        AccountingError.AttachmentLocked => "附件紀錄不能修改或刪除。",
        AccountingError.ReturnFiled =>
            "這一期的營業稅已經標示為申報完成，不能再新增、修改、移除或沖銷它的憑證。科目分錯時，請另外新增一張傳票調整；"
            + "金額或憑證有錯時，請到「營業稅」頁取消申報紀錄後再更正。",
        AccountingError.ReturnLocked => "申報紀錄不能修改或刪除。",
        AccountingError.ReturnMissing => "還沒有產生這一期的申報檔。",
        AccountingError.ReturnNotLatest => "只能取消最近一期的申報紀錄。請從最近一期開始，依序往前取消。",
        AccountingError.ReturnNotNext => "必須依期別順序申報，請先完成前一期。",
        AccountingError.ReturnOutdated => "產生申報檔之後，憑證或公司資料又有變動。請重新產生並在官方軟體重新上傳，再標示已申報。",
        AccountingError.DocumentPaid => "這張憑證已經對應到 PayPal 收款。請先到「PayPal」頁選擇那筆收款，按「取消入帳」，再更正憑證。",
        AccountingError.DocumentNotPosted => "這張憑證還沒有過帳。請先到「憑證」頁過帳，再對應收款。",
        AccountingError.ExchangeInsufficient =>
            $"帳上的原幣只有 {detail}，不夠支出。請先處理更早的收款或換匯；如果 PayPal 餘額真的是負數，目前還不支援。",
        AccountingError.PayPalTransactionExists => "這些 PayPal 交易已經匯入過了，請重新選擇檔案。",
        AccountingError.PayPalTransactionLocked => "已經入帳過的 PayPal 交易不能修改或移除。",
        AccountingError.PayPalPosted => "這筆 PayPal 交易已經處理過了，請重新整理。",
        AccountingError.PayPalNotLatest => "同一個幣別還有更晚的 PayPal 交易已經過帳。請從最近一筆開始依序取消，平均成本才會正確。",
        AccountingError.PayPalDateOrder => "日期不能早於同一個幣別最後一張 PayPal 傳票（包含沖銷傳票）的日期，請選擇較晚的日期。",
        AccountingError.PayPalAccountLocked => "PayPal 科目只能由「PayPal」頁入帳，不能用在一般傳票或憑證。",
        _ => throw new ArgumentOutOfRangeException(nameof(error), error, null),
    };
}
