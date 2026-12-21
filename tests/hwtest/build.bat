@echo off
call "C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat" >nul
set "ROOT=%~dp0..\..\"
set "OUT=%ROOT%build\hwtest"
if not exist "%OUT%" mkdir "%OUT%"
cl.exe /nologo /EHsc /std:c++17 /O2 /LD /I"%ROOT%third-party\lrcpp\include" "%~dp0hwtest_core.cpp" /Fo"%OUT%\\" /Fe"%OUT%\hwtest_libretro.dll"
echo BUILD_EXIT_CODE=%ERRORLEVEL%
