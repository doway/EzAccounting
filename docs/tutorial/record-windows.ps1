# 在 Windows 執行教學腳本並存下畫面：record-windows.ps1 <測試程式資料夾> <錄製資料夾>
# 測試程式在任何一種系統用 dotnet publish 產生，做法見 README。
# 畫面會出現檔案路徑，所以示範資料放在看起來和實際使用時相同的位置，錄完就刪除；已經有檔案的位置不會使用。
param([Parameter(Mandatory)][string]$App, [Parameter(Mandatory)][string]$Output)
$ErrorActionPreference = 'Stop'
$files = 'C:\公司文件'; $returns = 'C:\申報檔'; $public = 'C:\Users\Public\AppData'; $data = "$public\Roaming\EzAccounting"
$used = @($files, $returns, $public, 'E:\') | Where-Object { Test-Path $_ }
if ($used) { throw "下列位置已經有東西，請先確認並移走：$($used -join '、')" }
$drive = Join-Path $env:TEMP ('ez-tutorial-' + [guid]::NewGuid())   # 當成外接硬碟 E:，示範備份用
New-Item $Output, $files, $drive -ItemType Directory -Force | Out-Null
$Output = (Resolve-Path $Output).ProviderPath
subst E: $drive
try {
    $env:EZACCOUNTING_DATA_DIR = $null
    $env:EZACCOUNTING_TUTORIAL_DIR = $Output
    $env:EZACCOUNTING_TUTORIAL_FILES = $files
    $env:EZACCOUNTING_TUTORIAL_RETURNS = $returns
    $env:EZACCOUNTING_TUTORIAL_BACKUP = 'E:\EzAccounting 備份'
    $env:EZACCOUNTING_TUTORIAL_DATA = $data
    & (Join-Path $App 'EzAccounting.Tests.exe') -class EzAccounting.Tests.Tutorial.WindowsChaptersTests -noColor
    if ($LASTEXITCODE -ne 0) { throw '錄製失敗，原因見上方。' }
    Copy-Item $returns (Join-Path $Output '申報檔') -Recurse -Force
}
finally {
    subst E: /D
    $files, $returns, $public, $drive | Where-Object { Test-Path $_ } | ForEach-Object { Remove-Item $_ -Recurse -Force }
}
