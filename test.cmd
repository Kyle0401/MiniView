@echo off
setlocal
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /optimize+ /platform:x64 /codepage:65001 /out:IsolationTests.exe /r:System.Web.Extensions.dll Mini.cs Windows.cs IsolationTests.cs
if errorlevel 1 exit /b 1
IsolationTests.exe
exit /b %errorlevel%
