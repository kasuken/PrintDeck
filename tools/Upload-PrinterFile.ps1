<#
.SYNOPSIS
    Upload sliced files to a Bambu Lab printer's SD card over LAN (FTPS), list them, or delete them.

.DESCRIPTION
    Works without Bambu Studio's Send dialog. Export the plate from Bambu Studio with
    "File > Export > Export plate sliced file" (.gcode.3mf), upload it with this script,
    then start it on the printer: Files > pick the file > Print.

    Connection settings come from, in order: parameters, environment variables
    (BAMBU_IP, BAMBU_ACCESS_CODE), then bambu.config.json next to this script
    ({ "ip": "...", "accessCode": "..." }; git ignores it). PrintDeck's Files page does the
    same from the app.

.EXAMPLE
    .\tools\Upload-PrinterFile.ps1 "C:\prints\bracket_plate_1.gcode.3mf"
.EXAMPLE
    .\tools\Upload-PrinterFile.ps1 -List
.EXAMPLE
    .\tools\Upload-PrinterFile.ps1 -Delete "old_print.gcode.3mf"
#>
#Requires -Version 7
[CmdletBinding(DefaultParameterSetName = 'Upload')]
param(
    [Parameter(ParameterSetName = 'Upload', Mandatory, Position = 0)]
    [string[]] $File,

    [Parameter(ParameterSetName = 'List', Mandatory)]
    [switch] $List,

    [Parameter(ParameterSetName = 'Delete', Mandatory)]
    [string] $Delete,

    [string] $Ip,
    [string] $AccessCode
)

$ErrorActionPreference = 'Stop'

# --- settings -------------------------------------------------------------
$configPath = Join-Path $PSScriptRoot 'bambu.config.json'
$config = if (Test-Path $configPath) { Get-Content $configPath -Raw | ConvertFrom-Json } else { $null }
if (-not $Ip)         { $Ip         = $env:BAMBU_IP          ?? $config.ip }
if (-not $AccessCode) { $AccessCode = $env:BAMBU_ACCESS_CODE ?? $config.accessCode }
if (-not $Ip -or -not $AccessCode) {
    throw "Printer IP or access code missing. Set them in $configPath or BAMBU_IP / BAMBU_ACCESS_CODE."
}

$curl = (Get-Command curl.exe -ErrorAction SilentlyContinue).Source
if (-not $curl) { throw 'curl.exe not found (it ships with Windows 10/11).' }

$base = "ftps://${Ip}:990"
# Credentials go through a temporary netrc file so they never appear on the command line.
$netrc = New-TemporaryFile
Set-Content -Path $netrc -Value "machine $Ip login bblp password $AccessCode" -NoNewline

function Invoke-Ftps([string[]] $CurlArgs) {
    # -k: the printer uses a certificate signed by Bambu's own CA, not a public one.
    & $curl -sS -k --ssl-reqd --netrc-file $netrc --connect-timeout 10 @CurlArgs
    if ($LASTEXITCODE -ne 0) { throw "curl failed with exit code $LASTEXITCODE" }
}

try {
    switch ($PSCmdlet.ParameterSetName) {
        'List' {
            Write-Host "Files on the printer's SD card ($Ip):" -ForegroundColor Cyan
            Invoke-Ftps @('--list-only', "$base/") |
                Where-Object { $_ -match '\.(3mf|gcode)$' } |
                ForEach-Object { "  $_" }
        }
        'Delete' {
            Invoke-Ftps @('-Q', "DELE $Delete", "$base/") | Out-Null
            Write-Host "Deleted $Delete from the printer." -ForegroundColor Green
        }
        'Upload' {
            foreach ($f in $File) {
                $item = Get-Item -LiteralPath $f
                if ($item.Name -notmatch '\.(3mf|gcode)$') {
                    Write-Warning "$($item.Name) is not a .gcode.3mf/.gcode file; the printer may not list it."
                }
                if ($item.Name -match '\.3mf$' -and $item.Name -notmatch '\.gcode\.3mf$') {
                    Write-Warning "$($item.Name) looks like a project file, not a sliced plate. Use 'Export plate sliced file' in Studio."
                }
                $remote = [uri]::EscapeDataString($item.Name)
                $sizeMb = [math]::Round($item.Length / 1MB, 2)
                Write-Host "Uploading $($item.Name) ($sizeMb MB) to $Ip ..." -ForegroundColor Cyan
                $sw = [Diagnostics.Stopwatch]::StartNew()
                & $curl -k --ssl-reqd --netrc-file $netrc --connect-timeout 10 --progress-bar `
                    -T $item.FullName "$base/$remote"
                if ($LASTEXITCODE -ne 0) { throw "Upload failed (curl exit code $LASTEXITCODE)" }
                Write-Host ("Done in {0:N1} s. On the printer: Files > {1} > Print." -f $sw.Elapsed.TotalSeconds, $item.Name) -ForegroundColor Green
            }
        }
    }
}
finally {
    Remove-Item $netrc -Force -ErrorAction SilentlyContinue
}
