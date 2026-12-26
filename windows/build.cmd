@echo off
rem Builds Lidproof.exe with the C# compiler that ships with Windows. Nothing to install.
cd /d "%~dp0"
if not exist build mkdir build
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /codepage:65001 /optimize /target:winexe /win32icon:Lidproof.ico /res:Lidproof.ico /out:build\Lidproof.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll Lidproof.cs
