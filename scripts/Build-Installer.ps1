param([switch]$SkipPublish, [switch]$StoreReady, [string]$Iscc)
$ErrorActionPreference = 'Stop'
$workspace = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $workspace
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
if (-not $SkipPublish) { & (Join-Path $PSScriptRoot 'Build.ps1') -Publish }
$package = Join-Path $workspace 'artifacts/package'
if (-not (Test-Path -LiteralPath (Join-Path $package 'service/Companion.SensorHost.exe'))) { throw 'Publish the complete package first.' }
if (-not $Iscc) {
    $candidates = @((Join-Path $env:LOCALAPPDATA 'HomeAssistantCompanion/tools/InnoSetup/ISCC.exe'),(Join-Path $env:ProgramFiles 'Inno Setup 7/ISCC.exe'))
    $Iscc = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
}
if (-not $Iscc) { throw 'Inno Setup 7 is required. Install the official compiler and pass -Iscc or set its supported location.' }
$version = ([xml](Get-Content -Raw -LiteralPath Directory.Build.props)).Project.PropertyGroup.Version
$artifactItem = Get-Item -LiteralPath (Join-Path $workspace 'artifacts')
$artifactRoot = if ($artifactItem.LinkType -and $artifactItem.Target) { @($artifactItem.Target)[0] } else { $artifactItem.FullName }
$output = Join-Path $artifactRoot 'installer'
New-Item -ItemType Directory -Path $output -Force | Out-Null
if ($StoreReady) {
    foreach ($file in Get-ChildItem -LiteralPath $package -Recurse -File | Where-Object { $_.Extension -in @('.exe','.dll','.sys') }) {
        if ((Get-AuthenticodeSignature -LiteralPath $file.FullName).Status -ne 'Valid') { throw 'Store signing gate failed: every required PE must have a trusted code signature before publishing.' }
    }
}
& $Iscc --quiet-progress ('--output-dir='+$output) ('--define=PackageDir='+$package) ('--define=AppVersion='+$version) (Join-Path $workspace 'installer/Companion.iss')
if ($LASTEXITCODE -ne 0) { throw 'Native installer compilation failed.' }
$inner = Join-Path $output 'Companion.InnerSetup.exe'
$hash = (Get-FileHash -LiteralPath $inner -Algorithm SHA256).Hash
$dotnet = $env:COMPANION_DOTNET
if (-not $dotnet) {
    $privateSdk = Join-Path $env:LOCALAPPDATA 'HomeAssistantCompanion/sdk/dotnet.exe'
    $dotnet = if (Test-Path -LiteralPath $privateSdk) { $privateSdk } else { 'dotnet' }
}
& $dotnet publish src/Companion.Setup/Companion.Setup.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ('-p:InnerInstaller='+$inner) ('-p:InnerInstallerSha256='+$hash) -o (Join-Path $artifactRoot 'setup-bootstrap') --nologo
if ($LASTEXITCODE -ne 0) { throw 'Setup bootstrapper publication failed.' }
$setup = Join-Path $artifactRoot ('HomeAssistantWindowsCompanion-'+$version+'-Setup.exe')
Copy-Item -LiteralPath artifacts/setup-bootstrap/HomeAssistantWindowsCompanion.Setup.exe -Destination $setup -Force
if ($StoreReady) {
    foreach ($file in @($setup,$inner)) { if ((Get-AuthenticodeSignature -LiteralPath $file).Status -ne 'Valid') { throw 'Store signing gate failed: installer/bootstrap signatures are not valid.' } }
}
$setupHash = (Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -LiteralPath ($setup+'.sha256') -Value ($setupHash+'  '+[IO.Path]::GetFileName($setup)) -Encoding ASCII
Write-Output ('Native offline installer built: '+[IO.Path]::GetFileName($setup))
if (-not $StoreReady) { Write-Output 'Unsigned private preview. Store signing/certification remains a separate release gate.' }
