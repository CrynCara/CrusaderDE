@echo off
rem Builds the Stronghold graphics from your own game files. Double click, or call with the options of convert.py.
setlocal
cd /d "%~dp0"
set "PY=py -3"
%PY% --version >nul 2>nul
if errorlevel 1 set "PY=python"
%PY% --version >nul 2>nul
if errorlevel 1 goto nopython
%PY% -B -c "import UnityPy, PIL, numpy" >nul 2>nul
if not errorlevel 1 goto run
echo The Python packages UnityPy, Pillow and numpy are needed (see requirements.txt).
echo Die Python-Pakete UnityPy, Pillow und numpy werden gebraucht (siehe requirements.txt).
choice /c YN /m "Install them now with pip / Jetzt mit pip installieren"
if errorlevel 2 goto end
%PY% -m pip install --user -r requirements.txt
if errorlevel 1 goto end
:run
%PY% -B convert.py %*
goto end
:nopython
echo Python was not found. Install Python 3.11 or newer from https://www.python.org/downloads/ and start this file again.
echo Python wurde nicht gefunden. Python 3.11 oder neuer von https://www.python.org/downloads/ installieren und neu starten.
:end
echo.
pause
