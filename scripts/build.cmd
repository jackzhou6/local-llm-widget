@echo off
rem 一键编译 Qwen4Widget.exe（需要 Windows 自带的 .NET Framework 4 csc.exe）
setlocal
set ROOT=%~dp0..
set WPF=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:winexe /codepage:65001 ^
  /out:%ROOT%\widget\Qwen4Widget.exe /win32icon:%ROOT%\widget\qwen4_mascot.ico ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
  /r:"%WPF%\UIAutomationClient.dll" /r:"%WPF%\UIAutomationTypes.dll" ^
  %ROOT%\src\Core.cs %ROOT%\src\Bubble.cs %ROOT%\src\Widget.cs
if errorlevel 1 (echo Build FAILED & exit /b 1)
echo Build OK: %ROOT%\widget\Qwen4Widget.exe
