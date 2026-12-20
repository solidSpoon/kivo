@echo off
setlocal
pushd "%~dp0" || exit /b 1
dotnet publish src\Launcher\Kivo.csproj -c Release -o bin\Stable --source https://api.nuget.org/v3/index.json || exit /b 1
if not exist bin\Stable\Kivo.dll exit /b 1
if not defined NUGET_PACKAGES set "NUGET_PACKAGES=%USERPROFILE%\.nuget\packages"
"%NUGET_PACKAGES%\tools.innosetup\6.7.3\tools\ISCC.exe" installer\Kivo.iss || exit /b 1
popd

