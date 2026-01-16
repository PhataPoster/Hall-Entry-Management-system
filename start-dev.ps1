Write-Host "Starting Hall Entry Management System with Auto-Reload..." -ForegroundColor Green
Write-Host ""
Write-Host "This will automatically restart when you make changes to your code." -ForegroundColor Yellow
Write-Host "Press Ctrl+C to stop the application." -ForegroundColor Yellow
Write-Host ""

# Change to the script directory
Set-Location $PSScriptRoot

# Run with dotnet watch
dotnet watch run --project HallEntryManagement.csproj