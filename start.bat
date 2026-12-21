@echo off
setlocal
cd /d "%~dp0"
set "VENV=%~dp0system\.venv"
if not exist "%VENV%\Scripts\python.exe" goto setup
if not exist "%VENV%\Scripts\pythonw.exe" goto setup
"%VENV%\Scripts\python.exe" -c "import sys, tkinter, PIL.Image, cv2; assert sys.version_info >= (3,11)" >nul 2>&1
if errorlevel 1 goto setup
rem Reinstall libraries when requirements.txt changed (for example after an in-app update).
fc /b "%~dp0system\requirements.txt" "%VENV%\ums_requirements.txt" >nul 2>&1
if errorlevel 1 goto setup
goto launch
:setup
call "%~dp0system\setup.bat"
if errorlevel 1 exit /b 1
:launch
cd /d "%~dp0"
start "" "%VENV%\Scripts\pythonw.exe" "%~dp0system\launch.pyw"
if errorlevel 1 goto fail
exit /b 0
:fail
echo Could not start Universal Macro Studio.
pause
exit /b 1
