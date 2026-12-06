@echo off
rem Run ONCE on a new Windows laptop. Needs internet. Needs: the conda environment cv_env, the .NET 8 SDK, SQL Server (Express is fine).
call "%~dp0_cvenv.bat" || goto :end
echo [1/3] Python packages that cv_env does not have yet
python "%~dp0install_python_packages.py" || goto :failed
echo [2/3] Face recognition model (copied from this folder, nothing is downloaded)
if not exist "%USERPROFILE%\.insightface\models\buffalo_l" mkdir "%USERPROFILE%\.insightface\models\buffalo_l"
if not exist "%~dp0face-model\det_10g.onnx" (echo The face model files are missing. Read face-model\README.txt, then run setup.bat again. & goto :failed)
copy /y "%~dp0face-model\*.onnx" "%USERPROFILE%\.insightface\models\buffalo_l\" >nul || goto :failed
echo [3/3] Backend packages
cd /d "%~dp0backend\AeroSentry.Api"
dotnet restore || goto :failed
dotnet build --no-restore || goto :failed
echo.
echo Setup finished. Check the DefaultConnection line in backend\AeroSentry.Api\appsettings.json (see README.md), then run start-all.bat
goto :end
:failed
echo STOPPED: the step above failed. Read its messages.
:end
pause
