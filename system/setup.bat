@echo off
setlocal
cd /d "%~dp0"
set "VENV=%~dp0.venv"
echo Preparing Universal Macro Studio...
if not exist "%VENV%\Scripts\python.exe" goto create
"%VENV%\Scripts\python.exe" -c "import sys; assert sys.version_info >= (3,11)" >nul 2>&1
if errorlevel 1 goto create
if not exist "%VENV%\Scripts\pythonw.exe" goto create
goto install
:create
py -3 -c "import sys; assert sys.version_info >= (3,11)" >nul 2>&1
if errorlevel 1 goto fallback
py -3 -m venv "%VENV%"
if errorlevel 1 goto fail
goto install
:fallback
python -c "import sys; assert sys.version_info >= (3,11)" >nul 2>&1
if errorlevel 1 goto fail
python -m venv "%VENV%"
if errorlevel 1 goto fail
:install
"%VENV%\Scripts\python.exe" -m pip install -r "%~dp0requirements.txt"
if errorlevel 1 goto fail
"%VENV%\Scripts\python.exe" -c "import sys, tkinter, PIL.Image, cv2; assert sys.version_info >= (3,11)"
if errorlevel 1 goto fail
if not exist "%VENV%\Scripts\pythonw.exe" goto fail
copy /y "%~dp0requirements.txt" "%VENV%\ums_requirements.txt" >nul
exit /b 0
:fail
echo Setup failed. Check Python 3.11 or newer, internet access and the error above.
echo If the virtual environment is broken, close the program and remove only system\.venv before trying again.
pause
exit /b 1
