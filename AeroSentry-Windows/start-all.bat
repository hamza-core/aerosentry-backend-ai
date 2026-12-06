@echo off
rem ONE file: opens each service in its own window, in the right order. SQL Server must already be running.
start "AeroSentry model"   "%~dp0start-model.bat"
timeout /t 30 /nobreak
start "AeroSentry faces"   "%~dp0start-faces.bat"
start "AeroSentry backend" "%~dp0start-backend.bat"
timeout /t 40 /nobreak
start "AeroSentry video"   "%~dp0start-video.bat"
timeout /t 10 /nobreak
start "AeroSentry worker"  "%~dp0start-worker.bat"
