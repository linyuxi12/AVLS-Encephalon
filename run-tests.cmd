@echo off
setlocal
cd /d "%~dp0"
set "WAIT_FOR_KEY="
if "%~1"=="" set "WAIT_FOR_KEY=1"
set "DOTNET_EXE=dotnet.exe"
where.exe dotnet.exe >nul 2>nul
if errorlevel 1 (
    if not exist "%USERPROFILE%\AppData\Local\Temp\avls-encephalon-sdk9\dotnet.exe" (
        echo Install .NET 9 Runtime for the release, or .NET 9 SDK for a source build.
        set "TEST_EXIT=1"
        goto finish
    )
    set "DOTNET_EXE=%USERPROFILE%\AppData\Local\Temp\avls-encephalon-sdk9\dotnet.exe"
)
set "TEST_DLL=tools\verify\Encephalon.Smoke.dll"
if exist "%TEST_DLL%" goto run
"%DOTNET_EXE%" build "test\Encephalon.Smoke\Encephalon.Smoke.csproj" -c Release -m:1 -p:UseSharedCompilation=false --nologo -v:quiet
set "TEST_EXIT=%errorlevel%"
if not "%TEST_EXIT%"=="0" goto finish
set "TEST_DLL=test\Encephalon.Smoke\bin\Release\net9.0\Encephalon.Smoke.dll"
:run
if /i "%~1"=="--no-pause" (
    "%DOTNET_EXE%" "%TEST_DLL%"
) else (
    "%DOTNET_EXE%" "%TEST_DLL%" %*
)
set "TEST_EXIT=%errorlevel%"

:finish
if defined WAIT_FOR_KEY (
    echo.
    if "%TEST_EXIT%"=="0" (
        echo All tests passed.
    ) else (
        echo Test run failed. Exit code: %TEST_EXIT%
    )
    pause
)
exit /b %TEST_EXIT%
