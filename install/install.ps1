<#
Installs a part of AgentFlowCode on Windows: in Docker (Linux containers), or with
-Service as a Windows service. Run it again to update it or to change an option; what
was said before stays. In PowerShell as an administrator:

  install.ps1 control                                       API, database, distributor
  install.ps1 ui     -Control http://server:5100            the pages
  install.ps1 runner -Control http://server:5100 -Code CODE

-Service        no Docker: needs the .NET SDK 10 and Git for Windows. Steps of a runner
                then run WITHOUT a sandbox, with the rights of the account of the service:
                take a machine that is only for this, and only for builds that need Windows.
-Version REF    branch or tag to install (default main)
-Dir DIR        where it is kept (default C:\ProgramData\AgentFlowCode\PART)
-Remove         stops it and removes the program; what it stored stays
-Port, -Listen  control and ui: default 5100 or 5152, on all addresses
-Database KIND  control: Postgres, SqlServer, MySql, MariaDb or Sqlite instead of the one that
                comes along; its connection string in the variable DATABASE_CONNECTION
-PublicApi URL  ui: address of the control for runners and MCP (default -Control)
-Code, -Name, -Labels, -Slots, -AllowHttp   runner, see install.sh
#>
param(
    [Parameter(Position = 0)][string]$Part, [string]$Control, [string]$Code, [string]$Name, [string]$Labels, [int]$Slots,
    [switch]$AllowHttp, [switch]$Service, [switch]$Remove, [string]$Version = 'main', [string]$Dir, [string]$Source,
    [int]$Port, [string]$Listen, [string]$Database, [string]$PublicApi)
Set-StrictMode -Version 2
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$repository = 'https://github.com/2-Solution/AgentFlowCode'
function Stop-Install([string]$text) { throw "install: $text" }
function Test-Program([string]$program, [string]$text) { if (-not (Get-Command $program -ErrorAction SilentlyContinue)) { Stop-Install $text } }
function Invoke-Program([string]$program, [string[]]$arguments) {
    & $program @arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { Stop-Install "$program $($arguments[0]) ended with $LASTEXITCODE." }
}
# Linux reads these files, too: no byte order mark, no carriage returns.
function Write-Text([string]$path, [string[]]$lines) { [IO.File]::WriteAllText($path, (($lines -join "`n") + "`n"), (New-Object Text.UTF8Encoding $false)) }
function Get-Old([string]$path, [string]$key) {
    if (-not (Test-Path $path)) { return '' }
    $line = Get-Content $path | Where-Object { $_.StartsWith("$key=") } | Select-Object -First 1
    if ($line) { $line.Substring($key.Length + 1) } else { '' }
}
function Get-First { foreach ($value in $args) { if ($value) { return "$value" } }; '' }

if (@('control', 'ui', 'runner') -cnotcontains $Part) { Stop-Install 'say what to install: control, ui or runner.' }
foreach ($value in @($Control, $Code, $Name, $Labels, $Version, $Listen, $Database, $PublicApi)) {
    if ($value -cmatch '[^A-Za-z0-9:/._, \-]') { Stop-Install 'only letters, digits and : / . _ , - are possible in the values.' }
}
if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Stop-Install 'run this in a PowerShell as an administrator.'
}
if (-not $Dir) { $Dir = Join-Path $env:ProgramData "AgentFlowCode\$Part" }
if (-not [IO.Path]::IsPathRooted($Dir)) { Stop-Install '-Dir must be a full path.' }
$unit = 'AgentFlowCode' + $Part.Substring(0, 1).ToUpperInvariant() + $Part.Substring(1)
$compose = Join-Path $Dir 'compose.yaml'
$installed = Get-Service $unit -ErrorAction SilentlyContinue

if ($Remove) {
    if ($installed) { Stop-Service $unit -Force; Invoke-Program 'sc.exe' @('delete', $unit) }
    if (Test-Path $compose) { Invoke-Program 'docker' @('compose', '-f', $compose, 'down') }
    Write-Host "Stopped. What it stored is in $Dir and, with Docker, the volumes agentflowcode-${Part}_*."
    if ($Part -eq 'runner') { Write-Host 'Remove it on the page Resources, too.' }
    return
}

# An update keeps what was said before.
New-Item -ItemType Directory -Force $Dir | Out-Null
$settings = Join-Path $Dir "$Part.env"; $own = Join-Path $Dir '.env'; $keys = Join-Path $Dir 'keys.env'; $stageKeys = Join-Path $Dir 'stages.env'
$Listen = Get-First $Listen (Get-Old $own 'LISTEN') '0.0.0.0'
$Port = Get-First $(if ($Port) { $Port }) (Get-Old $own 'PORT') $(if ($Part -eq 'ui') { 5152 } else { 5100 })
if ($Part -eq 'ui') {
    $Control = Get-First $Control (Get-Old $settings 'Api__BaseUrl')
    $PublicApi = Get-First $PublicApi (Get-Old $settings 'Api__PublicUrl') $Control
}
if ($Part -eq 'runner') {
    $Control = Get-First $Control (Get-Old $settings 'Runner__Control')
    $Name = Get-First $Name (Get-Old $settings 'Runner__Name') $env:COMPUTERNAME
    $Labels = Get-First $Labels (Get-Old $settings 'Runner__Labels')
    $Slots = Get-First $(if ($Slots) { $Slots }) (Get-Old $settings 'Runner__Slots') 2
    $Code = Get-First $Code (Get-Old $settings 'Runner__Code')
    $http = Get-First $(if ($AllowHttp) { 'true' }) (Get-Old $settings 'Runner__AllowHttp') 'false'
    if (-not $Code) { Stop-Install '-Code is missing. Get one on the page Resources.' }
}
if ($Part -ne 'control') {
    $Control = $Control.TrimEnd('/')
    if ($Control -notmatch '^https?://.') { Stop-Install '-Control is the address of the API, such as https://agentflow.example:5100.' }
    $address = [Uri]$Control
    if (-not $Service -and $address.IsLoopback) { Stop-Install "inside Docker '$($address.Host)' is the container itself; use the name of this machine, or host.docker.internal." }
}

if ($Service) {
    Test-Program 'dotnet' 'the .NET SDK 10 is missing.'
    Test-Program 'git' 'Git for Windows is missing.'
} else {
    Test-Program 'docker' 'Docker is missing. Install Docker Desktop, or use -Service.'
    if ((& docker info --format '{{.OSType}}') -ne 'linux') { Stop-Install 'Docker does not run, or is set to Windows containers. Switch it to Linux containers.' }
}

if (-not $Source) {
    $Source = Join-Path $Dir 'source'; $new = "$Source.new"; $archive = Join-Path $Dir 'source.zip'
    Write-Host "Loading version $Version ..."
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    try { Invoke-WebRequest -UseBasicParsing "$repository/archive/$Version.zip" -OutFile $archive } catch { Stop-Install "version $Version could not be loaded." }
    foreach ($old in @($new, $Source)) { if (Test-Path $old) { Remove-Item -Recurse -Force $old } }
    Expand-Archive $archive $new; Remove-Item $archive
    Move-Item (Get-ChildItem $new | Select-Object -First 1).FullName $Source; Remove-Item -Recurse -Force $new
}

# ------------------------------------------------------------ settings
$keyFiles = @($keys); if ($Part -eq 'control') { $keyFiles += $stageKeys }
# Only administrators and the system; the account of a service is added below.
Invoke-Program 'icacls.exe' @($Dir, '/inheritance:r', '/grant:r', '*S-1-5-18:(OI)(CI)F', '*S-1-5-32-544:(OI)(CI)F', '/q')
foreach ($file in $keyFiles) { if (-not (Test-Path $file)) { Write-Text $file @('# NAME=value, one per line; they stay on this machine.') } }
$password = Get-Old $own 'DATABASE_PASSWORD'; $userProfile = ''
switch ($Part) {
    'control' {
        $Database = Get-First $Database (Get-Old $settings 'Database__Provider') $(if ($Service) { 'Sqlite' } else { 'Postgres' })
        $connection = Get-First $env:DATABASE_CONNECTION (Get-Old $settings "ConnectionStrings__$Database").Trim("'")
        if ($connection.Contains("'")) { Stop-Install "DATABASE_CONNECTION must not contain the character '." }
        if (-not $connection -and $Service -and $Database -eq 'Sqlite') { $connection = "Data Source=$Dir\data\agentflow.db" }
        if (-not $connection -and -not $Service -and $Database -eq 'Postgres') {
            $bytes = New-Object byte[] 24; $random = [Security.Cryptography.RandomNumberGenerator]::Create(); $random.GetBytes($bytes)
            $password = -join ($bytes | ForEach-Object { $_.ToString('x2') })
            $connection = "Host=postgres;Database=agentflow;Username=agentflow;Password=$password"
        }
        if (-not $connection) { Stop-Install 'set DATABASE_CONNECTION to the connection string of the database.' }
        if ($connection.Contains('Host=postgres;')) { $userProfile = 'database' }
        Write-Text $settings @("Database__Provider=$Database", "ConnectionStrings__$Database='$connection'")
    }
    'ui' { Write-Text $settings @("Api__BaseUrl=$Control", "Api__PublicUrl=$PublicApi") }
    'runner' {
        Write-Text $settings @("Runner__Control=$Control", "Runner__Code=$Code", "Runner__Name=$Name", "Runner__Labels=$Labels", "Runner__Slots=$Slots", "Runner__AllowHttp=$http")
    }
}
$lines = @("SOURCE=$($Source.Replace('\', '/'))", "PORT=$Port", "LISTEN=$Listen")
if ($Part -eq 'control') { $lines += @("DATABASE_PASSWORD=$password", "COMPOSE_PROFILES=$userProfile") }
Write-Text $own $lines

# ------------------------------------------------------------ start
$logs = Join-Path $Dir 'logs'
if (-not $Service) {
    Copy-Item (Join-Path $Source "install\$Part.compose.yaml") $compose -Force
    if ($Part -eq 'runner') {
        $allowed = Join-Path $Dir 'allowed-hosts.txt'
        if (-not (Test-Path $allowed)) { Write-Text $allowed (Get-Content (Join-Path $Source 'docker\agents\allowed-hosts.txt')) }
        $kind = if ($address.HostNameType -eq 'IPv4') { 'dst' } else { 'dstdomain' }
        Write-Text (Join-Path $Dir 'control.conf') @("acl control $kind $($address.Host)", "acl control_port port $($address.Port)", 'http_access allow control control_port')
    }
    Write-Host 'Building; the first time takes some minutes ...'
    $started = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    Invoke-Program 'docker' @('compose', '-f', $compose, 'up', '-d', '--build', '--quiet-pull')
    $show = "docker compose -f $compose logs -f"
} else {
    $program = @{ control = 'Api'; ui = 'Web'; runner = 'AgentHost' }[$Part]
    $app = Join-Path $Dir 'app'; $state = Join-Path $Dir 'state'; $work = Join-Path $Dir 'work'; $data = Join-Path $Dir 'data'
    Write-Host 'Building ...'
    if (Test-Path "$app.new") { Remove-Item -Recurse -Force "$app.new" }
    Invoke-Program 'dotnet' @('publish', (Join-Path $Source "src\AgentFlowCode.$program\AgentFlowCode.$program.csproj"), '-c', 'Release', '-o', "$app.new", '-v', 'q', '-nologo')

    $config = @{}
    if ($Part -ne 'runner') {
        $config.Kestrel = @{ Endpoints = @{ Http = @{ Url = "http://${Listen}:$Port" } } }
        $config.DataProtection = @{ Path = "$state\keys" }
        $config.Serilog = @{ Using = @('Serilog.Sinks.File'); WriteTo = @(@{ Name = 'File'; Args = @{ path = "$logs\$Part-.log"; rollingInterval = 'Day'; retainedFileCountLimit = 14; shared = $true } }) }
    }
    switch ($Part) {
        'control' {
            $config.Database = @{ Provider = $Database }; $config.ConnectionStrings = @{ $Database = $connection }
            $config.CodingAgents = @{ Enabled = $true; BuiltIn = $false; WorktreeRoot = "$work\trees"; CloneRoot = "$work\repos" }
            $config.Results = @{ Root = "$work\results" }; $config.Stages = @{ RunHere = $true; StateDirectory = "$state\stages" }
        }
        'ui' { $config.Api = @{ BaseUrl = $Control; PublicUrl = $PublicApi } }
        'runner' {
            $agents = @{}
            foreach ($agent in @('claude', 'codex', 'copilot')) {
                $found = Get-Command "$agent.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
                if ($found) { $agents[$agent] = @{ Command = $found.Source } }
            }
            $config.Runner = @{ Control = $Control; Code = $Code; Name = $Name; Labels = $Labels; Slots = [int]$Slots; AllowHttp = ($http -eq 'true'); StateDirectory = $state }
            $config.CodingAgents = @{ UseBubblewrap = $false; WorktreeRoot = "$work\trees"; CloneRoot = "$work\repos"; HomeRoot = "$state\homes"; Harnesses = $agents }
        }
    }
    Write-Text "$app.new\appsettings.Production.json" @(ConvertTo-Json $config -Depth 8)

    if ($installed) { Stop-Service $unit -Force }
    for ($i = 0; (Test-Path $app) -and $i -lt 20; $i++) { try { Remove-Item -Recurse -Force $app } catch { Start-Sleep 1 } } # Until the files are let go.
    Move-Item "$app.new" $app
    if (-not $installed) {
        New-Service $unit -BinaryPathName "`"$app\AgentFlowCode.$program.exe`"" -DisplayName "AgentFlowCode $Part" -StartupType Automatic | Out-Null
        # An account of its own, without a password and without rights elsewhere.
        Invoke-Program 'sc.exe' @('config', $unit, 'obj=', "NT SERVICE\$unit")
        Invoke-Program 'sc.exe' @('failure', $unit, 'reset=', '86400', 'actions=', 'restart/10000/restart/10000/restart/60000')
    }
    Invoke-Program 'icacls.exe' @($app, '/grant:r', "NT SERVICE\${unit}:(OI)(CI)RX", '/q')
    foreach ($folder in @($state, $work, $data, $logs)) {
        New-Item -ItemType Directory -Force $folder | Out-Null
        Invoke-Program 'icacls.exe' @($folder, '/grant:r', "NT SERVICE\${unit}:(OI)(CI)M", '/q')
    }
    Invoke-Program 'icacls.exe' @($Dir, '/grant:r', "NT SERVICE\${unit}:(RX)", '/q')
    if (-not [Diagnostics.EventLog]::SourceExists($unit)) { [Diagnostics.EventLog]::CreateEventSource($unit, 'Application') }

    # The keys become variables of the service. Others could read them in the registry, so that is closed.
    $variables = @('DOTNET_ENVIRONMENT=Production', 'ASPNETCORE_ENVIRONMENT=Production')
    foreach ($file in $keyFiles) { $variables += @(Get-Content $file | Where-Object { $_ -match '^[A-Za-z_][A-Za-z0-9_]*=.' }) }
    $key = "HKLM:\SYSTEM\CurrentControlSet\Services\$unit"
    $rights = New-Object Security.AccessControl.RegistrySecurity
    $rights.SetAccessRuleProtection($true, $false)
    foreach ($sid in @('S-1-5-18', 'S-1-5-32-544')) {
        $rights.AddAccessRule((New-Object Security.AccessControl.RegistryAccessRule (New-Object Security.Principal.SecurityIdentifier $sid), 'FullControl', 'ContainerInherit', 'None', 'Allow'))
    }
    Set-Acl $key $rights
    Set-ItemProperty $key -Name Environment -Type MultiString -Value ([string[]]$variables)
    Start-Service $unit
    $show = if ($Part -eq 'runner') { "Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = '$unit' } -MaxEvents 20" } else { "Get-Content $logs\*.log -Tail 20 -Wait" }
}

# ------------------------------------------------------------ does it work?
$probe = if ($Listen -eq '0.0.0.0') { '127.0.0.1' } else { $Listen }
function Test-Works {
    if ($Part -eq 'runner') {
        if ($Service) { return (Test-Path "$state\runner.json") -and (Get-Service $unit).Status -eq 'Running' }
        return [bool](& docker compose -f $compose logs --no-log-prefix --since $started runner | Select-String 'works for' -Quiet)
    }
    $page = if ($Part -eq 'ui') { 'sign-in' } else { 'health' }
    try { Invoke-WebRequest -UseBasicParsing -TimeoutSec 3 "http://${probe}:$Port/$page" | Out-Null; $true } catch { $false }
}
for ($i = 0; -not (Test-Works); $i++) {
    if ($i -ge 60) {
        if (-not $Service) { & docker compose -f $compose logs --no-log-prefix --tail 15 | Out-Host }
        elseif ($Part -eq 'runner') { Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = $unit } -MaxEvents 5 -ErrorAction SilentlyContinue | Format-List Message | Out-Host }
        else { Get-Content "$logs\*.log" -Tail 15 -ErrorAction SilentlyContinue | Out-Host }
        Stop-Install "it does not work yet. Look at the log: $show"
    }
    Start-Sleep 1
}

Write-Host ''
switch ($Part) {
    'control' {
        Write-Host "The control answers on port $Port."
        $log = if ($Service) { Get-Content "$logs\*.log" } else { & docker compose -f $compose logs --no-log-prefix --since $started api }
        $found = $log | Select-String 'setup code:\s*"?([0-9A-F]{16})' | Select-Object -Last 1
        if ($found) { Write-Host "Setup code for the first administrator: $($found.Matches[0].Groups[1].Value)" }
        Write-Host "Next, the UI:     install.ps1 ui -Control http://$($env:COMPUTERNAME):$Port"
        Write-Host "Back up:          the database and the keys in $(if ($Service) { $state } else { 'the volume agentflowcode-control_keys' })"
        Write-Host "Keys, stages:     $keys, $stageKeys; run this again after a change"
    }
    'ui' { Write-Host "Open http://$($env:COMPUTERNAME):$Port" }
    'runner' {
        Write-Host "The runner '$Name' works and stands on the page Resources."
        if (-not $Service) { Write-Host "Sign agents in:   docker compose -f $compose exec runner agent-login claude" }
        Write-Host "Keys of agents:   $keys; run this again after a change"
    }
}
Write-Host "Log:              $show"
if ($Part -ne 'runner') { Write-Host 'It speaks http. Put a server with a certificate in front of it before others reach it over a network you do not trust. The firewall of Windows may have to let the port in.' }
