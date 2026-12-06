# AeroSentry backend + AI (Windows)

The ASP.NET backend and the AI services. The apps (web, iOS, Flutter, React Native) are separate projects; they talk to
this backend at `http://127.0.0.1:5078`.

Keep this folder in a short path without spaces, for example `C:\AeroSentry`.

## Install first
- conda with the environment `cv_env` (torch, ultralytics, opencv)
- .NET 8 SDK
- SQL Server (Express is fine) and it must be running

## Once (needs internet)
0. **If you got this folder from GitHub:** the face-model files are not in it (too big). Download `face-model.zip` from this
   repository's *Releases* page and unzip it into the `face-model` folder (see `face-model\README.txt`).
1. Double-click `setup.bat`. If it says conda was not found, run it from Anaconda Prompt.
2. If your SQL Server is not `localhost\SQLEXPRESS` with Windows sign-in, change ONLY the `DefaultConnection` line in
   `backend\AeroSentry.Api\appsettings.json`. That is the only settings file; leave the rest of it as it is.

The database and its tables are created by the backend on its first start.

## Every time
Double-click `start-all.bat` (one window per service), or start them one by one, in this order:

| Order | File | Service |
|---|---|---|
| 1 | `start-model.bat` | wall model, port 8011 |
| 2 | `start-faces.bat` | face service, port 8020 |
| 3 | `start-backend.bat` | backend, port 5078. API page: http://localhost:5078/swagger |
| 4 | `start-video.bat` | video server (after the backend) |
| 5 | `start-worker.bat` | camera worker (last) |

Stop a service with Ctrl+C in its window.

The face model files are for non-commercial research use only. Do not share this folder publicly.
