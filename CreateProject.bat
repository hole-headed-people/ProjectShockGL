@echo off
setlocal
set "project_pwsh=pwsh.exe"
where pwsh.exe >nul 2>&1
if errorlevel 1 (
    set "project_pwsh=%ProgramFiles%\PowerShell\7\pwsh.exe"
    if not exist "%ProgramFiles%\PowerShell\7\pwsh.exe" (
        echo PowerShell 7 was not found. Install PowerShell 7 and try again.
        if "%~1"=="" pause
        exit /b 1
    )
)
if "%~1"=="" (
    echo Create a new OxygenGL project.
    echo Enter the project Name and parent Directory when prompted.
    echo Example: Name = MyGame, Directory = D:\RiderProjects
    echo.
)
"%project_pwsh%" -NoProfile -ExecutionPolicy Bypass -File "%~dp0CreateProject.ps1" %*
set "project_exit=%errorlevel%"
if "%~1"=="" pause
exit /b %project_exit%
