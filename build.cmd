@echo off
setlocal
cd /d "%~dp0"
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /optimize+ /platform:x64 /codepage:65001 /out:MiniView2.exe /r:System.Web.Extensions.dll /resource:index.html,index.html /resource:style.css,style.css /resource:viewer.js,viewer.js Mini.cs Windows.cs Relay.cs
exit /b %errorlevel%
