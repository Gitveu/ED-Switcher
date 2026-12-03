param(
    [ValidateSet("win-x64", "win-arm64", "all")]
    [string]$Runtime = "win-x64",
    [switch]$SkipTests,
    [switch]$Package
)

$ErrorActionPreference = "Stop"

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$Csproj = Join-Path $RepoRoot "EDAccountSwitcher.csproj"
$TestsCsproj = Join-Path $RepoRoot "tests\EDSwitcher.Tests.csproj"

[xml]$projXml = Get-Content $Csproj -Encoding UTF8
$Version = ($projXml.Project.PropertyGroup.Version | Select-Object -First 1).Trim()
if ([string]::IsNullOrWhiteSpace($Version)) {
    throw "Could not read <Version> from EDAccountSwitcher.csproj"
}

if (-not $SkipTests) {
    Write-Host "==> Running tests..." -ForegroundColor Cyan
    dotnet test $TestsCsproj -c Release
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

$Runtimes = if ($Runtime -eq "all") { @("win-x64", "win-arm64") } else { @($Runtime) }

foreach ($rid in $Runtimes) {
    $outDir = Join-Path $RepoRoot "publish\$rid"
    Write-Host "==> Publishing $rid (v$Version) -> $outDir" -ForegroundColor Cyan

    dotnet publish $Csproj `
        -c Release `
        -r $rid `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -o $outDir

    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    if ($Package) {
        $distDir = Join-Path $RepoRoot "dist"
        New-Item -ItemType Directory -Force -Path $distDir | Out-Null

        $exePath = Join-Path $outDir "ED Switcher.exe"
        $zipName = "EDSwitch.$Version-$rid.zip"
        $zipPath = Join-Path $distDir $zipName
        if (Test-Path $zipPath) { Remove-Item $zipPath -Force }

        Compress-Archive -Path $exePath -DestinationPath $zipPath -CompressionLevel Optimal
        Write-Host "    Packaged $zipPath" -ForegroundColor Green
    }
}

Write-Host "==> Done." -ForegroundColor Green
