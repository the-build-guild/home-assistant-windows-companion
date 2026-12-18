$ErrorActionPreference = 'Stop'
$directory = Join-Path $env:LOCALAPPDATA 'HomeAssistantCompanion/tools/InnoSetup'
$compiler = Join-Path $directory 'ISCC.exe'
if (Test-Path -LiteralPath $compiler) { Write-Output 'Inno Setup compiler already available.'; exit 0 }
$download = Join-Path $env:TEMP 'ha-companion-innosetup-7.1.1.exe'
curl.exe -L --fail --silent --show-error --connect-timeout 15 --max-time 180 --output $download 'https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/innosetup-7.1.1-x64.exe'
if ($LASTEXITCODE -ne 0) { throw 'Official compiler download failed.' }
if ((Get-FileHash -LiteralPath $download -Algorithm SHA256).Hash -ne '8a5a6711c3766a6e5fb74f280ba0e3551e719ce94538d901fdbd1f8f9920b3f0') { throw 'Compiler release checksum mismatch.' }
$signature = Get-AuthenticodeSignature -LiteralPath $download
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notlike 'CN=Pyrsys B.V.,*') { throw 'Compiler publisher signature could not be verified.' }
$process = Start-Process -FilePath $download -ArgumentList @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/CURRENTUSER',('/DIR="'+$directory+'"')) -WindowStyle Hidden -Wait -PassThru
if ($process.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $compiler)) { throw 'Compiler installation failed.' }
Write-Output 'Verified official Inno Setup 7 compiler installed for development.'
