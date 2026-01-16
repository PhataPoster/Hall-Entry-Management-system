@echo off
echo Starting Hall Entry Management System with Auto-Reload...
echo.
echo This will automatically restart when you make changes to your code.
echo Press Ctrl+C to stop the application.
echo.
cd /d "%~dp0"
dotnet watch run --project HallEntryManagement.csproj
pause