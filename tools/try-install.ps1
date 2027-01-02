# Installs control, UI and runner from this checkout as services, lets the runner do a step,
# updates the control and removes everything. It changes this machine: for one that is
# thrown away, as in the CI.
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$source = (Get-Location).Path; $control = 'http://127.0.0.1:5100'
function Invoke-Trial { & python tools/try-installed.py $control @args; if ($LASTEXITCODE -ne 0) { throw 'the trial failed.' } }

try {
    $out = & install/install.ps1 control -Service -Source $source 6>&1 | ForEach-Object { "$_" }
    $out | Out-Host
    $setup = ($out | Select-String 'first administrator: (.+)$').Matches[0].Groups[1].Value
    & install/install.ps1 ui -Service -Control $control -Source $source
    $code = Invoke-Trial code $setup
    & install/install.ps1 runner -Service -Control $control -Code $code -Labels trial -Source $source
    Invoke-Trial run trial
    Write-Host '--- again, as an update'
    & install/install.ps1 control -Service -Source $source
    & install/install.ps1 runner -Service -Source $source
    Invoke-Trial run trial
} catch {
    Get-Content "$env:ProgramData\AgentFlowCode\*\logs\*.log" -Tail 60 -ErrorAction SilentlyContinue | Out-Host
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; Level = 1, 2, 3 } -MaxEvents 15 -ErrorAction SilentlyContinue | Format-List TimeCreated, ProviderName, Message | Out-Host
    throw
}
foreach ($part in 'runner', 'ui', 'control') { & install/install.ps1 $part -Remove }
