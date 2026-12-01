$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $root
dotnet run --project tests/ChudMods.Tests -c Release
if($LASTEXITCODE -ne 0){throw 'Tests failed'}
dotnet publish src/ChudMods.Desktop -c Release -r win-x64 --self-contained true -o artifacts/desktop
if($LASTEXITCODE -ne 0){throw 'Publish failed'}
$compiler=Get-Command ISCC.exe -ErrorAction SilentlyContinue
if($compiler){& $compiler.Source installer/ChudMods.iss;if($LASTEXITCODE -ne 0){throw 'Installer build failed'}}else{Write-Output 'Portable build ready. Install Inno Setup 6 to build the per-user installer.'}
