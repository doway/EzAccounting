namespace EzAccounting.Application;

/// <summary>程式在哪一種系統上執行，用來顯示適用的說明。由介面判斷後傳入，這裡不自行判斷，才能在一種系統測試兩種說明。</summary>
public enum HostSystem
{
    Mac,
    Windows,
}
