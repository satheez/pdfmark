# Builds Pdfmark for Windows. Run from a PowerShell prompt, with Rust, NASM and the .NET 10 SDK installed:
#   ./windows/build.ps1        builds the engine, runs the tests, then builds windows/out/x64/Pdfmark.exe
#   ./windows/build.ps1 -Zip   also makes dist/Pdfmark-<version>-windows-x64.zip for a release
param([switch]$Zip, [switch]$SkipTests)
$ErrorActionPreference = "Stop"
# Works from the windows folder, and puts you back where you were afterwards.
Push-Location $PSScriptRoot
try {
    Write-Host "→ Building the PDF engine (Rust)…"
    Push-Location ..
    cargo build -p pdfmark-core --release
    if ($LASTEXITCODE -ne 0) { Pop-Location; throw "The engine didn't build." }
    Pop-Location
    $engine = Resolve-Path ../target/release/pdfmark_core.dll

    if (-not $SkipTests) {
        Write-Host "→ Testing (the cases in shared/tests, and the engine through the app's own code)…"
        dotnet test Pdfmark.Tests/Pdfmark.Tests.csproj -c Release
        if ($LASTEXITCODE -ne 0) { throw "The tests failed, so nothing was built." }
    }

    Write-Host "→ Building Pdfmark…"
    if (Test-Path out/x64) { Remove-Item -Recurse -Force out/x64 }
    dotnet publish Pdfmark/Pdfmark.csproj -c Release -r win-x64 --self-contained true `
      -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
      -p:DebugType=none -o out/x64
    if ($LASTEXITCODE -ne 0) { throw "The build failed." }
    # The engine sits next to Pdfmark.exe.
    Copy-Item $engine out/x64/ -Force
    Write-Host "✓ Built windows/out/x64/Pdfmark.exe"

    if ($Zip) {
        $version = ([xml](Get-Content Directory.Build.props)).Project.PropertyGroup.Version
        if ($env:PDFMARK_VERSION) { $version = $env:PDFMARK_VERSION }
        New-Item -ItemType Directory -Force ../dist | Out-Null
        $zipPath = "../dist/Pdfmark-$version-windows-x64.zip"
        if (Test-Path $zipPath) { Remove-Item $zipPath }
        $pack = Join-Path ([IO.Path]::GetTempPath()) "Pdfmark-pack"
        if (Test-Path $pack) { Remove-Item -Recurse -Force $pack }
        New-Item -ItemType Directory $pack | Out-Null
        Copy-Item -Recurse out/x64 (Join-Path $pack "Pdfmark")
        Compress-Archive -Path (Join-Path $pack "Pdfmark") -DestinationPath $zipPath
        Write-Host "✓ Packaged dist/Pdfmark-$version-windows-x64.zip"
    }
} finally {
    Pop-Location
}
