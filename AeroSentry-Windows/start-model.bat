@echo off
rem The wall model (YOLO + BiLSTM), port 8011. It is used exactly as it is.
call "%~dp0_cvenv.bat" || goto :end
cd /d "%~dp0model\backend"
set PYTHONDONTWRITEBYTECODE=1
rem never go to the internet
set YOLO_OFFLINE=True
set YOLO_AUTOINSTALL=False
python -m uvicorn app.main:app --host 127.0.0.1 --port 8011
:end
pause
