@echo off
rem Builds ScreenSnipePro.exe with the compiler that ships with Windows.
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set APP=src\Program.cs src\Native.cs src\Overlay.cs src\Settings.cs src\PrintKey.cs src\Sections.cs
if not exist obj mkdir obj
"%CSC%" /nologo /unsafe /out:obj\MakeIcon.exe /main:MakeIcon src\MakeIcon.cs %APP% || exit /b 1
obj\MakeIcon.exe obj\app.ico icon.png || exit /b 1
"%CSC%" /nologo /unsafe /target:winexe /optimize+ /warn:4 /main:Program /win32icon:obj\app.ico /win32manifest:src\app.manifest /out:ScreenSnipePro.exe %APP% || exit /b 1
echo Built ScreenSnipePro.exe
