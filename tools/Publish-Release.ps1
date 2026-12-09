[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = Split-Path $PSScriptRoot -Parent
$project = Join-Path $repo 'src\PrintDeck.App\PrintDeck.App.csproj'
$version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version
$name = "PrintDeck-$version-win-x64"
$output = Join-Path $repo 'publish'
$archive = Join-Path $output "$name.zip"
$checksum = Join-Path $output "$name.sha256"
if ((Test-Path -LiteralPath $archive) -or (Test-Path -LiteralPath $checksum)) {
    throw "Release artifacts already exist in $output. Move them aside before rebuilding."
}

$staging = Join-Path $output ([Guid]::NewGuid().ToString('N'))
$payload = Join-Path $staging $name
New-Item -ItemType Directory -Path $payload -Force | Out-Null
Push-Location $repo
try {
    & dotnet publish $project -c Release -r win-x64 --self-contained true `
        -p:Platform=x64 -p:DebugType=None -p:DebugSymbols=false `
        -p:CopyOutputSymbolsToPublishDirectory=false -p:IncludeSourceRevisionInInformationalVersion=false `
        --output $payload --nologo --verbosity quiet
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }

    foreach ($required in @('PrintDeck.exe', 'coreclr.dll', 'hostfxr.dll', 'Microsoft.UI.Xaml.dll',
        'Assets\PrintDeck.ico', 'Assets\PrintDeck.png', 'Assets\demo-workshop.json')) {
        if (-not (Test-Path -LiteralPath (Join-Path $payload $required))) {
            throw "The self-contained package is missing $required."
        }
    }

    $runtime = Get-Content -LiteralPath (Join-Path $payload 'PrintDeck.runtimeconfig.json') -Raw | ConvertFrom-Json
    if (-not $runtime.runtimeOptions.PSObject.Properties['includedFrameworks']) {
        throw 'The package does not declare its bundled .NET runtime.'
    }

    $readme = @"
PrintDeck $version - Windows x64 prerelease

Extract the entire ZIP to a folder before running PrintDeck.exe.
Keep the adjacent files and Assets folder: this is not a single-file executable.
.NET and Windows App SDK runtimes are bundled. This build is unsigned.
Do not bypass operating-system security warnings.

Try the workshop without a printer or saved credentials:
    .\PrintDeck.exe --demo

Demo data is temporary and is removed when the app closes.
Normal data is in %LOCALAPPDATA%\PrintDeck.
Export workshop backups regularly from Print planner.

Documentation: https://github.com/kasuken/PrintDeck
Releases: https://github.com/kasuken/PrintDeck/releases

The planner never starts prints automatically. Printer-control commands are
experimental and have not been validated against hardware.
"@
    [IO.File]::WriteAllText((Join-Path $payload 'README.txt'), $readme)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($payload, $archive,
        [IO.Compression.CompressionLevel]::Optimal, $true)
    $hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText($checksum, "$hash  $name.zip`n")
    Write-Output "Package: $archive"
    Write-Output "Checksum: $checksum"
    Write-Output "Smoke-test executable: $(Join-Path $payload 'PrintDeck.exe')"
}
finally {
    Pop-Location
}
