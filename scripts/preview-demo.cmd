@echo off
pushd "%~dp0\.." || exit /b 1
if not exist "dist\BluetoothAudioDock.exe" call scripts\build.cmd || exit /b 1
start "" "%CD%\dist\BluetoothAudioDock.exe" --demo
popd
