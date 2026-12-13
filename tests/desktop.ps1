$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path "$PSScriptRoot/../artifacts/Desktop/EnLer.exe").Path
$env:ENLER_DESKTOP_TEST_DIR = Join-Path $env:TEMP ("EnLerTest-"+[guid]::NewGuid())
$env:Qwen__Enabled = 'false'
$base = 'http://127.0.0.1:5188'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$app = Start-Process -FilePath $exe -PassThru
try {
    $ready = $false
    for ($i=0; $i -lt 60; $i++) {
        Start-Sleep -Milliseconds 300
        $app.Refresh()
        if ($app.HasExited) { throw "Early exit $($app.ExitCode)" }
        if ($app.MainWindowHandle -eq [IntPtr]::Zero) { continue }
        $window = [System.Windows.Automation.AutomationElement]::FromHandle($app.MainWindowHandle)
        $elements = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants,[System.Windows.Automation.Condition]::TrueCondition)
        $names = $elements | ForEach-Object { $_.Current.Name }
        if ($names -contains 'Словник') { $ready = $true; break }
    }
    if (!$ready) { throw "UI unavailable: $($app.MainWindowTitle) $($names | Select-Object -First 12)" }
    $words = Invoke-RestMethod "$base/api/words"
    if ($words.Count -ne 12) { throw 'Unexpected database' }
    $owned = @($app.Id)
    $children = Get-CimInstance Win32_Process -Filter "Name='msedgewebview2.exe'"
    do {
        $more = @($children | Where-Object { $_.ParentProcessId -in $owned -and $_.ProcessId -notin $owned } | Select-Object -ExpandProperty ProcessId)
        $owned += $more
    } while ($more.Count)
    if ($owned.Count -lt 2) { throw 'No WebView processes' }
    Write-Output "Angular and API OK. Process IDs: $owned"
} finally {
    if (!$app.HasExited) {
        $app.Refresh(); $null = $app.CloseMainWindow()
        if (!$app.WaitForExit(15000)) { throw 'Shutdown timeout' }
    }
    Remove-Item Env:ENLER_DESKTOP_TEST_DIR,Env:Qwen__Enabled
}
if ($app.ExitCode -ne 0) { throw "Exit code $($app.ExitCode)" }
Start-Sleep -Milliseconds 500
if (Get-Process -Id $owned -ErrorAction SilentlyContinue) { throw 'Process still running' }
$tcp = [Net.Sockets.TcpClient]::new()
try { $tcp.Connect('127.0.0.1',5188) } catch [Net.Sockets.SocketException] {}
if ($tcp.Connected) { throw 'Server still running' }
$tcp.Dispose()
Write-Output 'Window, API and WebView2 processes closed.'

