# Chay hub X-MCP (tac vu XMCP-Hub goi luc dang nhap). Log: %LOCALAPPDATA%\xmcp\hub.log (cat khi > 5 MB).
# Khong doc, khong in token: hub tu lay token tu kho SQLite cua no. File chi dung ASCII (PowerShell 5.1).
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$py = Join-Path $repo '.venv\Scripts\python.exe'
$dir = Join-Path $env:LOCALAPPDATA 'xmcp'
$log = Join-Path $dir 'hub.log'
New-Item -ItemType Directory -Force -Path $dir | Out-Null
if ((Test-Path $log) -and ((Get-Item $log).Length -gt 5MB)) {
    Move-Item -Force $log ($log + '.old')
}
Set-Location $repo
# Chuyen huong bang cmd: PowerShell 5.1 coi dong stderr dau tien cua uvicorn la loi va dung (ErrorActionPreference=Stop).
$ErrorActionPreference = 'Continue'
# Vong lap tu dung lai: Task Scheduler khong tu chay lai khi tien trinh con bi giet (da thu), nen script tu lo.
while ($true) {
    cmd.exe /c ('"' + $py + '" -m xmcp serve >> "' + $log + '" 2>&1')
    Start-Sleep -Seconds 5
}
