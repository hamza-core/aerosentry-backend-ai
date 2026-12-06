@echo off
rem The video server. Start the backend FIRST: it writes the server's camera list (video-server\mediamtx.yml).
cd /d "%~dp0video-server"
rem Without the settings lines MediaMTX would let other computers open the video, so do not start without them.
findstr /b /c:"rtspAddress: 127.0.0.1" mediamtx.yml >nul 2>&1 || (echo Start the backend first: mediamtx.yml is not ready yet. & goto :end)
mediamtx.exe mediamtx.yml
:end
pause
