@echo off
setlocal
rem Builds ScreenTranslator.exe with the in-box C# compiler of .NET Framework 4.8 (no SDK, no NuGet).
rem Usage: build\build.cmd
set "ROOT=%~dp0.."
set "SRC=%ROOT%\src"
set "OUT=%ROOT%\dist"
set "FW=%windir%\Microsoft.NET\Framework64\v4.0.30319"
set "CSC=%FW%\csc.exe"
if not exist "%CSC%" set "FW=%windir%\Microsoft.NET\Framework\v4.0.30319"
if not exist "%CSC%" (
    echo ERROR: csc.exe not found. .NET Framework 4.8 is required.
    exit /b 1
)

rem Facade assemblies needed by the WinRT metadata (Windows.winmd).
set "GAC=%windir%\Microsoft.NET\assembly\GAC_MSIL"
set REF=
for %%n in (System.Runtime System.Collections System.Collections.Concurrent System.Threading.Tasks System.Threading System.ObjectModel System.Dynamic.Runtime System.Runtime.InteropServices.WindowsRuntime System.Runtime.Extensions System.IO System.Text.Encoding System.Text.Encoding.Extensions System.Linq System.Linq.Expressions System.Resources.ResourceManager System.Diagnostics.Debug System.Diagnostics.Tools System.Reflection System.Reflection.Extensions System.Reflection.Primitives System.Globalization System.Runtime.Numerics System.Xml.ReaderWriter System.ComponentModel System.ComponentModel.EventAsync) do (
    for /d %%d in ("%GAC%\%%n\v4.0_*") do call set "REF=%%REF%% -r:"%%~fd\%%n.dll""
)

rem Windows.winmd ships with the Windows SDK (Windows Kits 10).
set "WINMD="
set "KITS="
for /f "tokens=2,*" %%a in ('reg query "HKLM\SOFTWARE\Microsoft\Windows Kits\Installed Roots" /v KitsRoot10 2^>nul ^| findstr /i "KitsRoot10"') do set "KITS=%%b"
if defined KITS for /d %%d in ("%KITS%UnionMetadata\10.*") do if exist "%%~d\Windows.winmd" set "WINMD=%%~fd\Windows.winmd"
if not defined WINMD for %%p in ("%ROOT%\lib\Windows.winmd" "%ProgramFiles(x86)%\Windows Kits\10\UnionMetadata\10.0.26100.0\Windows.winmd" "%ProgramFiles(x86)%\Windows Kits\10\UnionMetadata\10.0.22621.0\Windows.winmd" "%ProgramFiles(x86)%\Windows Kits\10\UnionMetadata\10.0.19041.0\Windows.winmd") do if not defined WINMD if exist %%p set "WINMD=%%~p"
if not defined WINMD (
    echo ERROR: Windows.winmd not found. Install the Windows 10/11 SDK or put Windows.winmd into %ROOT%\lib\
    exit /b 1
)

if not exist "%OUT%" mkdir "%OUT%"

rem Native resources (icon, manifest, version info) are compiled by rc.exe from the Windows SDK.
set "RC="
if defined KITS for /d %%v in ("%KITS%bin\10.*") do if exist "%%~fv\x64\rc.exe" set "RC=%%~fv\x64\rc.exe"
if defined RC (
    "%RC%" /nologo /i "%SRC%" /fo "%ROOT%\build\app.res" "%SRC%\app.rc"
    if errorlevel 1 (
        echo ERROR: rc.exe failed
        exit /b 1
    )
    set "WIN32=-win32res:"%ROOT%\build\app.res""
) else (
    echo WARNING: rc.exe from the Windows SDK not found - building without version info.
    set "WIN32=-win32icon:"%SRC%\app.ico" -win32manifest:"%SRC%\app.manifest""
)

"%CSC%" -nologo -optimize+ -target:winexe -platform:anycpu -codepage:65001 ^
  -out:"%OUT%\ScreenTranslator.exe" ^
  %WIN32% ^
  -resource:"%SRC%\app.ico",app.ico ^
  -r:"%FW%\System.dll" -r:"%FW%\System.Core.dll" -r:"%FW%\System.Drawing.dll" ^
  -r:"%FW%\System.Windows.Forms.dll" -r:"%FW%\System.Net.Http.dll" -r:"%FW%\System.Xml.dll" ^
  -r:"%FW%\System.Runtime.WindowsRuntime.dll" %REF% -r:"%WINMD%" ^
  "%SRC%\*.cs"
set "RC_RESULT=%errorlevel%"
if exist "%ROOT%\build\app.res" del "%ROOT%\build\app.res"
if not "%RC_RESULT%"=="0" (
    echo BUILD FAILED
    exit /b 1
)
echo OK: %OUT%\ScreenTranslator.exe
