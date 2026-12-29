@echo off
rem Runs the overlay checks off-screen. Pictures of the result go to obj\.
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist obj mkdir obj
"%CSC%" /nologo /unsafe /out:obj\OverlayTest.exe /main:OverlayTest tests\OverlayTest.cs src\Program.cs src\Native.cs src\Overlay.cs src\Settings.cs src\PrintKey.cs src\Sections.cs || exit /b 1
obj\OverlayTest.exe obj\offscreen.png obj\full.png obj\snip.png obj\settings.png