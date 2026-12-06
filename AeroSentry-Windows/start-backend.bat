@echo off
rem The ASP.NET backend, port 5078 (API page: http://localhost:5078/swagger). The first start creates the database tables.
cd /d "%~dp0backend\AeroSentry.Api"
dotnet run
pause
