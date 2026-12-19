param([switch]$Publish)
$ErrorActionPreference = 'Stop'
$workspace = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $workspace
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$dotnet = $env:COMPANION_DOTNET
if (-not $dotnet) {
    $privateSdk = Join-Path $env:LOCALAPPDATA 'HomeAssistantCompanion\sdk\dotnet.exe'
    if (Test-Path -LiteralPath $privateSdk) { $dotnet = $privateSdk } else { $dotnet = 'dotnet' }
}
& $dotnet build Companion.sln -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw 'Release build failed.' }
& $dotnet test Companion.sln -c Release --no-build --nologo --logger 'trx;LogFileName=automated.trx' --results-directory artifacts/TestResults
if ($LASTEXITCODE -ne 0) { throw 'Automated tests failed.' }
$python = if (Test-Path -LiteralPath '.venv/Scripts/python.exe') { Join-Path $workspace '.venv/Scripts/python.exe' } else { 'python' }
& $python scripts/test_blueprint.py
if ($LASTEXITCODE -ne 0) { throw 'Blueprint validation failed.' }
if ($Publish) {
    foreach ($project in @(@{Name='service';Path='src/Companion.Service/Companion.Service.csproj'}, @{Name='service';Path='src/Companion.SensorHost/Companion.SensorHost.csproj'}, @{Name='desktop';Path='src/Companion.App/Companion.App.csproj'}, @{Name='desktop';Path='src/Companion.DesktopHost/Companion.DesktopHost.csproj'})) {
        & $dotnet publish $project.Path -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o (Join-Path $workspace ('artifacts/package/' + $project.Name)) --nologo
        if ($LASTEXITCODE -ne 0) { throw ('Publish failed for ' + $project.Name) }
    }
    Copy-Item -LiteralPath scripts/Install.ps1,scripts/Uninstall.ps1 -Destination artifacts/package/
    Copy-Item -LiteralPath src/Companion.App/app.ico -Destination artifacts/package/desktop/WindowsCompanion.ico
    Copy-Item -LiteralPath blueprints/laptop_charging.yaml,blueprints/direct_pc_command.yaml -Destination artifacts/package/
    Copy-Item -LiteralPath docs -Destination artifacts/package/ -Recurse -Force
    Copy-Item -LiteralPath README.md -Destination artifacts/package/
    Get-ChildItem -LiteralPath artifacts/package -Recurse -File | Where-Object { $_.Name -ne 'SHA256SUMS.txt' } | ForEach-Object {
        $hash = Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256
        $relative = $_.FullName.Substring((Join-Path $workspace 'artifacts/package').Length + 1)
        $hash.Hash.ToLowerInvariant() + '  ' + $relative
    } | Set-Content -LiteralPath artifacts/package/SHA256SUMS.txt -Encoding UTF8
}
