@echo off
pushd "%~dp0\.." || exit /b 1
if not exist "dist\BluetoothAudioDock.exe" call scripts\build.cmd || exit /b 1
start "" /wait "%CD%\dist\BluetoothAudioDock.exe" --diagnose
popd
