# Dang ky tac vu XMCP-Hub cho ban cai mot file (do XMCP-Setup.exe goi). Chi dung ASCII (Windows PowerShell 5.1).
# Hub chay bang pythonw.exe cua Python nhung + chay_hub.pyw: khong cua so, tu bat khi dang nhap, tu dung lai khi chet.
param([Parameter(Mandatory = $true)][string]$App)
$ErrorActionPreference = 'Stop'
$taskName = 'XMCP-Hub'
$pythonw = Join-Path $App 'python\pythonw.exe'
$run = Join-Path $App 'chay_hub.pyw'
if (-not (Test-Path $pythonw)) { throw ('Thieu ' + $pythonw) }
if (-not (Test-Path $run)) { throw ('Thieu ' + $run) }

# Dung ban cu truoc: dang ky lai khi dang chay lam Task Scheduler giet ban cu va tu choi Start (IgnoreNew).
if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
    Stop-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 2
}
$action = New-ScheduledTaskAction -Execute $pythonw -Argument ('"' + $run + '"')
$trigger = @(
    (New-ScheduledTaskTrigger -AtLogOn -User $env:USERNAME),
    (New-ScheduledTaskTrigger -Once -At (Get-Date) -RepetitionInterval (New-TimeSpan -Minutes 5) -RepetitionDuration (New-TimeSpan -Days 3650))
)
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
    -StartWhenAvailable -MultipleInstances IgnoreNew -ExecutionTimeLimit ([TimeSpan]::Zero) `
    -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1)
Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Settings $settings `
    -Description 'Hub X-MCP (127.0.0.1:8930), tu bat khi dang nhap' -Force | Out-Null
Start-ScheduledTask -TaskName $taskName
Write-Host ('Da dang ky tac vu ' + $taskName)
