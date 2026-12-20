@echo off
setlocal
pushd "%~dp0" || exit /b 1
if not exist bin mkdir bin
set "main=src\Kivo.Preview\Program.cs"
if /i "%~1"=="-Test" set "main=tests\Smoke.cs"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /out:bin\Kivo.Preview.exe src\Kivo.Preview\Search.cs "%main%" || exit /b 1
bin\Kivo.Preview.exe %*
popd
