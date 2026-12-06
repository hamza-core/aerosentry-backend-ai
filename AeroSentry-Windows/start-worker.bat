@echo off
rem The camera worker: sends the pictures of every wall that is switched on. Start the backend and the model first.
call "%~dp0_cvenv.bat" || goto :end
cd /d "%~dp0camera-worker"
set PYTHONDONTWRITEBYTECODE=1
python -u worker.py
:end
pause
