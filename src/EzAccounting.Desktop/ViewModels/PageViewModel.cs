using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EzAccounting.Application;

namespace EzAccounting.Desktop;

/// <summary>等待使用者確認的動作。</summary>
public sealed record Confirmation(string Message, string ConfirmText, Action Action);

/// <summary>每個頁面共用的訊息、確認與錯誤處理。</summary>
public abstract partial class PageViewModel : ObservableObject
{
    public abstract string Title { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string? Error { get; protected set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string? Notice { get; protected set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial Confirmation? Pending { get; private set; }

    public bool HasMessage => Error is not null || Notice is not null || Pending is not null;

    /// <summary>切換到這個頁面時重新讀取資料。</summary>
    public virtual void Refresh()
    {
    }

    public void ClearMessages() => (Error, Notice, Pending) = (null, null, null);

    /// <summary>執行並把錯誤顯示在畫面上；失敗時保留使用者已輸入的內容。</summary>
    protected bool Try(Action action, string? notice = null)
    {
        ClearMessages();
        try
        {
            action();
        }
        catch (UserErrorException exception)
        {
            Error = exception.Message;
            return false;
        }

        // 動作本身可能已經設定更明確的訊息
        Notice ??= notice;
        return true;
    }

    protected void Ask(string message, string confirmText, Action action)
    {
        ClearMessages();
        Pending = new Confirmation(message, confirmText, action);
    }

    [RelayCommand]
    private void Confirm()
    {
        if (Pending is { } pending)
        {
            Try(pending.Action);
        }
    }

    [RelayCommand]
    private void CancelConfirm() => Pending = null;
}
