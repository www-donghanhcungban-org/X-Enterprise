# Cai X-MCP tren may nay (file chi dung ASCII vi Windows PowerShell 5.1 doc UTF-8 khong BOM theo ANSI).
#  (1) add-in AutoCAD 2026 vao ApplicationPlugins (tu nap khi AutoCAD mo)
#  (2) hub chay nen, tu bat khi dang nhap Windows, tu dung lai khi chet. Khong can quyen quan tri.
#   powershell -NoProfile -ExecutionPolicy Bypass -File scripts\cai-dat.ps1          # ca hai (dong AutoCAD truoc)
#   powershell -NoProfile -ExecutionPolicy Bypass -File scripts\cai-dat.ps1 -ChiHub  # chi dich vu hub
#   powershell -NoProfile -ExecutionPolicy Bypass -File scripts\cai-dat.ps1 -Go      # go ca hai
param([switch]$ChiHub, [switch]$Go)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$taskName = 'XMCP-Hub'
$bundle = Join-Path $env:APPDATA 'Autodesk\ApplicationPlugins\XmcpBridge.bundle'

if ($Go) {
    if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
        Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
        Unregister-ScheduledTask -TaskName $taskName -Confirm:$false
    }
    if (Test-Path $bundle) { Remove-Item -Recurse -Force $bundle }
    Write-Host 'Da go tac vu hub va add-in.'
    exit 0
}

if (-not $ChiHub) {
    if (Get-Process acad -ErrorAction SilentlyContinue) { throw 'Dong AutoCAD truoc khi cai add-in (hoac dung -ChiHub).' }
    $out = Join-Path $repo '.build\xmcp-addin'
    dotnet build (Join-Path $repo 'addin\autocad') -c Release -o $out
    if ($LASTEXITCODE -ne 0) { throw 'dotnet build loi.' }
    $contents = Join-Path $bundle 'Contents\2026'
    New-Item -ItemType Directory -Force -Path $contents | Out-Null
    foreach ($f in 'XmcpBridge.AutoCAD.dll', 'XmcpBridge.AutoCAD.deps.json', 'XmcpBridge.AutoCAD.runtimeconfig.json') {
        Copy-Item -Force (Join-Path $out $f) $contents
    }
    Copy-Item -Force (Join-Path $repo 'addin\autocad\PackageContents.xml') $bundle
    Write-Host ('Da cai add-in vao ' + $bundle)
}

$venvPy = Join-Path $repo '.venv\Scripts\python.exe'
if (-not (Test-Path $venvPy)) { throw ('Thieu ' + $venvPy + ' - tao venv va pip install -e . truoc.') }

# pythonw.exe + chay_hub.pyw: khong cua so nao (powershell -WindowStyle Hidden van co the nhay cua so luc khoi dong).
$venvPyw = Join-Path $repo '.venv\Scripts\pythonw.exe'
if (-not (Test-Path $venvPyw)) { throw ('Thieu ' + $venvPyw) }
$run = Join-Path $repo 'scripts\chay_hub.pyw'
$action = New-ScheduledTaskAction -Execute $venvPyw -Argument ('"' + $run + '"')
# Hai trigger: luc dang nhap, va lap moi 5 phut. Lan lap chi co tac dung khi hub/vong lap da chet (IgnoreNew bo qua khi con chay).
$trigger = @(
    (New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME),
    (New-ScheduledTaskTrigger -Once -At (Get-Date) -RepetitionInterval (New-TimeSpan -Minutes 5) -RepetitionDuration (New-TimeSpan -Days 3650))
)
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
    -StartWhenAvailable -MultipleInstances IgnoreNew -ExecutionTimeLimit ([TimeSpan]::Zero) `
    -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1)
# Dung ban cu truoc: dang ky lai khi dang chay lam Task Scheduler giet ban cu va tu choi Start (IgnoreNew) -> khong con hub.
if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
    Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 2
}
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Settings $settings `
    -Description 'Hub X-MCP (127.0.0.1:8930), tu bat khi dang nhap' -Force | Out-Null
Start-ScheduledTask -TaskName $taskName
Write-Host ('Da dang ky tac vu ' + $taskName + ' va khoi dong hub.')
