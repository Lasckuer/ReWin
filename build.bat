@echo off
setlocal
cd /d "%~dp0"

set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set FX=C:\Windows\Microsoft.NET\Framework64\v4.0.30319

if not exist "%CSC%" (
    echo [ERROR] .NET Framework 4.x compiler not found at %CSC%
    exit /b 1
)

if not exist "dist" mkdir "dist"

set ICON_ARG=
if exist "resources\app.ico" set ICON_ARG=/win32icon:resources\app.ico

"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ ^
    /out:dist\ReWin.exe ^
    /win32manifest:resources\app.manifest ^
    %ICON_ARG% ^
    /resource:resources\presets.json,presets.json ^
    /r:"%FX%\WPF\PresentationFramework.dll" ^
    /r:"%FX%\WPF\PresentationCore.dll" ^
    /r:"%FX%\WPF\WindowsBase.dll" ^
    /r:"%FX%\System.Xaml.dll" ^
    /r:"%FX%\System.Net.Http.dll" ^
    /r:"%FX%\System.Web.Extensions.dll" ^
    /r:"%FX%\System.IO.Compression.dll" ^
    /r:"%FX%\System.IO.Compression.FileSystem.dll" ^
    src\Models.cs ^
    src\Logger.cs ^
    src\JsonCodec.cs ^
    src\SystemInspector.cs ^
    src\SettingsEngine.cs ^
    src\DevEnvEngine.cs ^
    src\DebloatAndFeatures.cs ^
    src\DotfilesAndAutomation.cs ^
    src\InstallerInspector.cs ^
    src\ApplyEngine.cs ^
    src\DwmHelper.cs ^
    src\ThemeResources.cs ^
    src\MainWindow.cs ^
    src\Program.cs

if %ERRORLEVEL% NEQ 0 (
    echo [ERROR] Build failed with code %ERRORLEVEL%
    exit /b %ERRORLEVEL%
)

echo [OK] Built dist\ReWin.exe successfully!
dir dist\ReWin.exe
endlocal
