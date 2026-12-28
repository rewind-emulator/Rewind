# Builds libRewindCore.so for phones (arm64-v8a) and the emulator (x86_64) with the Android NDK.
param([string]$Ndk = $(if ($env:ANDROID_NDK_HOME) { $env:ANDROID_NDK_HOME } else { "$env:USERPROFILE\Android\ndk\android-ndk-r27c" }))

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$clang = "$Ndk\toolchains\llvm\prebuilt\windows-x86_64\bin\clang++.exe"
if (-not (Test-Path $clang)) { throw "No NDK at $Ndk (pass -Ndk or set ANDROID_NDK_HOME)." }

$sources = "src\engine\RewindCore.cpp", "src\engine\HwRender.cpp", "src\engine\HwRenderAndroid.cpp", "src\engine\HwVulkan.cpp",
    "third-party\lrcpp\src\Components.cpp", "third-party\lrcpp\src\CoreFsm.cpp", "third-party\lrcpp\src\Frontend.cpp" |
    ForEach-Object { "$root\$_" }

foreach ($abi in @{ Name = 'arm64-v8a'; Target = 'aarch64-linux-android24' }, @{ Name = 'x86_64'; Target = 'x86_64-linux-android24' }) {
    $out = "$root\build\android\$($abi.Name)"
    New-Item -ItemType Directory -Force $out | Out-Null
    # 16 KB pages: required by Android 15 and Google Play.
    & $clang "--target=$($abi.Target)" -std=c++17 -O2 -fPIC -shared -fvisibility=hidden -static-libstdc++ `
        "-Wl,-z,max-page-size=16384" "-I$root\third-party\lrcpp\include" "-I$root\src\engine" `
        $sources -o "$out\libRewindCore.so" -ldl -llog -landroid -lEGL -lGLESv3
    if ($LASTEXITCODE -ne 0) { throw "Build failed for $($abi.Name)." }
    "Built $out\libRewindCore.so"
}
