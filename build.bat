@echo off
setlocal
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe ^
  /nologo /target:winexe /optimize+ /platform:anycpu ^
  /r:System.Windows.Forms.dll /r:System.Drawing.dll ^
  /out:SeirenV3MiniLedSetup.exe ^
  SeirenV3MiniLed.cs
if errorlevel 1 exit /b %errorlevel%
echo Built SeirenV3MiniLedSetup.exe
