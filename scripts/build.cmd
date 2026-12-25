@echo off
setlocal DisableDelayedExpansion
pushd "%~dp0\.." || exit /b 1

set "FW=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FW%\csc.exe" set "FW=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319"
if not exist "%FW%\csc.exe" (
    echo [ERROR] Microsoft .NET Framework 4.x csc.exe was not found.
    exit /b 1
)

if not exist "dist" mkdir "dist"

set "UIA_ARGS="
if exist "%FW%\WPF\WindowsBase.dll" if exist "%FW%\WPF\UIAutomationClient.dll" if exist "%FW%\WPF\UIAutomationTypes.dll" (
    set "UIA_ARGS=/define:BATTERY_UI_AUTOMATION /r:%FW%\WPF\WindowsBase.dll /r:%FW%\WPF\UIAutomationClient.dll /r:%FW%\WPF\UIAutomationTypes.dll"
)

"%FW%\csc.exe" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 ^
  /win32icon:assets\BluetoothAudioDock.ico ^
  /out:dist\BluetoothAudioDock.exe ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  /r:"%FW%\System.Runtime.dll" ^
  /r:"%FW%\System.Runtime.InteropServices.WindowsRuntime.dll" ^
  /r:"%SystemRoot%\System32\WinMetadata\Windows.Media.winmd" ^
  /r:"%SystemRoot%\System32\WinMetadata\Windows.Devices.winmd" ^
  /r:"%SystemRoot%\System32\WinMetadata\Windows.Foundation.winmd" ^
  %UIA_ARGS% ^
  src\Program.cs ^
  src\Core\Devices.cs ^
  src\Core\Discovery.cs ^
  src\Core\StandardHid.cs ^
  src\Core\MchoseDevices.cs ^
  src\Core\History.cs ^
  src\Core\BatteryDiagnostics.cs ^
  src\Core\Preferences.cs ^
  src\Core\TaskbarDock.cs ^
  src\Audio\BluetoothAudioBridge.cs ^
  src\Audio\SystemAudioVolume.cs ^
  src\UI\Typography.cs ^
  src\UI\Theme.cs ^
  src\UI\FluentControls.cs ^
  src\UI\TaskbarStrip.cs ^
  src\UI\ControlCenter.cs

if errorlevel 1 (
    echo [ERROR] Build failed.
    popd
    exit /b 1
)

start "" /wait "%CD%\dist\BluetoothAudioDock.exe" --self-test
if errorlevel 1 (
    echo [ERROR] Self-test failed with code %errorlevel%.
    popd
    exit /b 1
)

echo [OK] Built dist\BluetoothAudioDock.exe and passed self-test.
popd
exit /b 0
