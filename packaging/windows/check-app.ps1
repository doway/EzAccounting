# 解壓縮要發佈的檔案並實際開啟，確認使用者下載的程式可以使用。不會碰到正式資料。
# 用法：check-app.ps1 -Archive EzAccounting-windows-x64.zip -Version 0.16.0.0
param(
    [Parameter(Mandatory)][string]$Archive,
    [Parameter(Mandatory)][string]$Version
)
$ErrorActionPreference = 'Stop'

function Check([bool]$passed, [string]$text) {
    if (-not $passed) { throw "沒有通過：$text" }
    Write-Host "通過：$text"
}

function WaitFor([scriptblock]$condition) {
    $limit = (Get-Date).AddSeconds(90)
    while (-not (& $condition)) {
        if ((Get-Date) -gt $limit) { return $false }
        Start-Sleep -Milliseconds 500
    }
    return $true
}

$folder = Join-Path ([IO.Path]::GetTempPath()) "EzAccounting-check-$PID"
$started = @()
function Open {
    $process = Start-Process $exe -PassThru
    # 先取得控制代碼，結束後才讀得到結束代碼
    $null = $process.Handle
    $script:started += $process
    return $process
}

try {
    $expected = (Get-Content "$Archive.sha256").Split(' ')[0]
    Check ((Get-FileHash $Archive -Algorithm SHA256).Hash -eq $expected) '核對碼相符'

    Expand-Archive $Archive "$folder\app"
    $files = (Get-ChildItem "$folder\app" -Recurse -File).Name | Sort-Object
    Check (($files -join ' ') -eq 'EzAccounting.exe LICENSE.txt THIRD-PARTY-NOTICES.txt') '壓縮檔只有執行檔與授權檔'
    $notices = Get-Content "$folder\app\THIRD-PARTY-NOTICES.txt" -Raw -Encoding UTF8
    Check ($notices.Contains('MICROSOFT .NET LIBRARY') -and $notices.Contains('The MIT License')) '授權聲明包含 .NET 執行環境的兩種授權'
    Check ($notices.Contains('Additional permission under GNU GPL version 3 section 7')) '授權聲明包含 GPL 的附加許可'

    $info = (Get-Item "$folder\app\EzAccounting.exe").VersionInfo
    Check ($info.FileVersion -eq $Version) "檔案版本是 $Version"
    Check ($info.ProductName -eq 'EzAccounting' -and $info.LegalCopyright -like '*多維科技有限公司*') '檔案內容有名稱與版權'

    # 直接在壓縮檔裡開啟時，Windows 只會取出執行檔
    $null = New-Item -ItemType Directory "$folder\alone"
    Copy-Item "$folder\app\EzAccounting.exe" "$folder\alone"
    $exe = "$folder\alone\EzAccounting.exe"
    $env:EZACCOUNTING_DATA_DIR = "$folder\data"

    $first = Open
    Check (WaitFor { $first.Refresh(); $first.HasExited -or $first.MainWindowTitle -like '*EzAccounting*' }) '有回應'
    Check (-not $first.HasExited) '視窗出現'
    Check (WaitFor { Test-Path "$folder\data\ezaccounting.db" }) '建立資料庫'

    $second = Open
    Check ($second.WaitForExit(60000) -and $second.ExitCode -eq 0) '再次開啟時，第二個程式自行結束'
    Check (-not $first.HasExited) '第一個程式繼續執行'

    Stop-Process $first
    $first.WaitForExit()
    $third = Open
    Check (WaitFor { $third.Refresh(); $third.HasExited -or $third.MainWindowTitle -like '*EzAccounting*' }) '不正常結束後再次開啟有回應'
    Check (-not $third.HasExited) '不正常結束後可以再次開啟'
}
finally {
    foreach ($process in $started) {
        if (-not $process.HasExited) {
            Stop-Process $process
            $process.WaitForExit()
        }
    }
    # 程式剛結束時，Windows 可能還沒釋放檔案
    $null = WaitFor { Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue; -not (Test-Path $folder) }
}
