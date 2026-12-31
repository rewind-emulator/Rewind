# Downloads the libretro cores the Android app ships with, from the libretro build server, into
# build\android-cores. The list matches src\Rewind.Mobile\Player\BundledCore.cs.
# -Abi arm64-v8a is for phones; add x86_64 for the emulator.
param(
    [string[]]$Abi = @('arm64-v8a'),
    [string[]]$Cores = @(
        'fceumm', 'bsnes', 'gambatte', 'mgba', 'melondsds', 'mednafen_vb', 'mupen64plus_next_gles3', 'dolphin',
        'pcsx_rearmed', 'armsx2', 'ppsspp', 'gearsystem', 'blastem', 'clownmdemu', 'yabasanshiro', 'flycast',
        'stella', 'a5200', 'prosystem', 'handy', 'virtualjaguar',
        'rpcs3', 'xemu', 'xenia_edge',
        'azahar', 'vita3k', 'atari800', 'hatari'))

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = Split-Path $PSScriptRoot
$temp = Join-Path ([IO.Path]::GetTempPath()) "rewind-cores-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Force $temp | Out-Null

try {
    foreach ($one in $Abi) {
        $out = "$root\build\android-cores\$one"
        New-Item -ItemType Directory -Force $out | Out-Null
        foreach ($core in $Cores) {
            $file = if ($core -eq 'azahar') { "${core}_libretro.so" } else { "${core}_libretro_android.so" }
            try {
                Invoke-WebRequest "https://buildbot.libretro.com/nightly/android/latest/$one/$file.zip" -OutFile "$temp\core.zip" -UseBasicParsing
                Expand-Archive "$temp\core.zip" -DestinationPath "$temp\$one-$core" -Force
                # Android only unpacks libraries whose name starts with "lib".
                Move-Item "$temp\$one-$core\$file" "$out\lib${core}_libretro_android.so" -Force
                "{0,-10} {1,-24} {2,6:N1} MB" -f $one, $core, ((Get-Item "$out\lib${core}_libretro_android.so").Length / 1MB)
            }
            catch { Write-Warning "$one $core : $($_.Exception.Message)" }
        }
    }
}
finally { Remove-Item $temp -Recurse -Force }
