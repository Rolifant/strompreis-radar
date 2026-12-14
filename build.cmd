@echo off
rem Baut StrompreisRadar.exe mit dem in Windows enthaltenen C#-Compiler (.NET Framework 4.x).
rem Keine Installation noetig.
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo csc.exe aus .NET Framework 4 nicht gefunden.
  pause
  exit /b 1
)
tasklist /FI "IMAGENAME eq StrompreisRadar.exe" 2>nul | find /I "StrompreisRadar.exe" >nul && (
  echo Strompreis-Radar laeuft noch. Bitte zuerst ueber das Symbol im Infobereich beenden.
  pause
  exit /b 1
)
"%CSC%" /nologo /codepage:65001 /target:winexe /platform:anycpu /optimize+ /out:StrompreisRadar.exe /win32icon:src\app.ico /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll src\*.cs
if errorlevel 1 (
  echo Build fehlgeschlagen.
  pause
  exit /b 1
)
echo Fertig: StrompreisRadar.exe
