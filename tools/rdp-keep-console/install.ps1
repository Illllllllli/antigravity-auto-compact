param(
    [Parameter(Mandatory = $true)][string]$User,
    [string]$TaskName = 'Antigravity-RDP-KeepConsole',
    # Only render the task XML and print its path; do not register anything.
    [switch]$DryRun
)

$ErrorActionPreference = 'Stop'

$dir = $PSScriptRoot
$scriptPath = Join-Path $dir 'keep-console.ps1'
$templatePath = Join-Path $dir 'task-template.xml'
$psExe = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'

if (-not (Test-Path $scriptPath)) { throw "keep-console.ps1 not found: $scriptPath" }
if (-not (Test-Path $templatePath)) { throw "task-template.xml not found: $templatePath" }

$arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$scriptPath`" -User `"$User`""

function Escape-Xml([string]$s) { [System.Security.SecurityElement]::Escape($s) }

$xml = [IO.File]::ReadAllText($templatePath)
$xml = $xml.Replace('__USER__', (Escape-Xml $User))
$xml = $xml.Replace('__COMMAND__', (Escape-Xml $psExe))
$xml = $xml.Replace('__ARGUMENTS__', (Escape-Xml $arguments))

# schtasks /XML requires UTF-16LE with BOM (otherwise: "(1,40) cannot switch encoding").
$outXml = Join-Path $env:TEMP "$TaskName.xml"
[IO.File]::WriteAllText($outXml, $xml, [Text.Encoding]::Unicode)

if ($DryRun) {
    Write-Host "Rendered task XML: $outXml"
    exit 0
}

Write-Host "[1/2] Registering Scheduled Task '$TaskName' for user '$User' ..."
& schtasks.exe /Create /TN $TaskName /XML $outXml /F
$code = $LASTEXITCODE
Remove-Item $outXml -ErrorAction SilentlyContinue
if ($code -ne 0) {
    Write-Host ''
    Write-Host '[ERROR] Failed to register Scheduled Task.' -ForegroundColor Red
    exit 1
}

Write-Host ''
Write-Host '[2/2] Verifying task status ...'
& schtasks.exe /Query /TN $TaskName /FO LIST

Write-Host ''
Write-Host '==================================================================='
Write-Host '[OK] Installed!' -ForegroundColor Green
Write-Host "Whenever the RDP session of '$User' is disconnected, it will be moved"
Write-Host 'to the local console ~2 seconds later so AntigravityAutoCompact can'
Write-Host 'keep sending /compact while you are away.'
Write-Host "Log file: $(Join-Path $dir 'keep-console.log')"
Write-Host '==================================================================='
