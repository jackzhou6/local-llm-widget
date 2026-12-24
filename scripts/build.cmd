@echo off
rem Build Qwen4Widget.exe with the .NET Framework 4 csc.exe that ships with Windows.
setlocal
set ROOT=%~dp0..
set WPF=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF
if not exist "%ROOT%\widget" mkdir "%ROOT%\widget"
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /codepage:65001 ^
  /out:"%ROOT%\widget\Qwen4Widget.exe" ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
  /r:"%WPF%\UIAutomationClient.dll" /r:"%WPF%\UIAutomationTypes.dll" ^
  "%ROOT%\src\Core.cs" "%ROOT%\src\Adapters.cs" "%ROOT%\src\Bubble.cs" "%ROOT%\src\Widget.cs"
if errorlevel 1 (echo Build FAILED & exit /b 1)
echo Build OK: %ROOT%\widget\Qwen4Widget.exe
