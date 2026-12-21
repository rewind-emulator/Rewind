# Builds the release installer: publish\ and then dist\Rewind-<version>-setup.exe (needs Inno Setup 6).
# Upload that file to a GitHub release tagged v<version>; installed copies will offer the update.
param([Parameter(Mandatory)][string]$Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot

& "$PSScriptRoot\build_engine.bat"
if (-not (Test-Path "$root\build\RewindCore.dll")) { throw 'The engine did not build.' }

$publish = "$root\publish"
if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }
dotnet publish "$root\src\Rewind.Desktop\Rewind.Desktop.csproj" -c Release -r win-x64 --self-contained -p:Version=$Version -o $publish
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

# Cores are downloaded by the app, so the test copies are not shipped.
if (Test-Path "$publish\cores") { Remove-Item -Recurse -Force "$publish\cores" }

$iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
if (-not (Test-Path $iscc)) { throw 'Inno Setup 6 is not installed.' }
& $iscc "/DAppVersion=$Version" "/DSourceDir=$publish" "/O$root\dist" "$root\installer\Rewind.iss"
