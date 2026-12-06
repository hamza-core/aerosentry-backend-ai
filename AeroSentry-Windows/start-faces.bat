@echo off
rem The face service for the authorized people, port 8020.
call "%~dp0_cvenv.bat" || goto :end
cd /d "%~dp0face-service"
set PYTHONDONTWRITEBYTECODE=1
python -m uvicorn app:app --host 127.0.0.1 --port 8020
:end
pause
