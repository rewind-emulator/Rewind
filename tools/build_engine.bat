@echo off
if not defined REWIND_VCVARS set "REWIND_VCVARS=C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat"
call "%REWIND_VCVARS%" >nul

set "ROOT=%~dp0..\"
set "LRCPP=%ROOT%third-party\lrcpp"
set "ENGINE=%ROOT%src\engine"
set "OUT=%ROOT%build"

if not exist "%OUT%" mkdir "%OUT%"

cl.exe /nologo /EHsc /std:c++17 /O2 /W3 /D_CRT_SECURE_NO_WARNINGS /LD ^
  /I"%LRCPP%\include" /I"%ENGINE%" /I"%ROOT%third-party\vulkan\include" ^
  "%ENGINE%\RewindCore.cpp" ^
  "%ENGINE%\HwRender.cpp" ^
  "%ENGINE%\HwVulkan.cpp" ^
  "%LRCPP%\src\Components.cpp" ^
  "%LRCPP%\src\CoreFsm.cpp" ^
  "%LRCPP%\src\Frontend.cpp" ^
  /Fo"%OUT%\\" ^
  /Fe"%OUT%\RewindCore.dll" ^
  opengl32.lib gdi32.lib user32.lib
if errorlevel 1 goto done

rem The host that runs the cores which cannot run inside a .NET process (xemu, Xenia)
cl.exe /nologo /EHsc /std:c++17 /O2 /W3 /D_CRT_SECURE_NO_WARNINGS "%ROOT%src\host\RewindCoreHost.cpp" /Fo"%OUT%\\" /Fe"%OUT%\RewindCoreHost.exe"
:done

echo BUILD_EXIT_CODE=%ERRORLEVEL%
