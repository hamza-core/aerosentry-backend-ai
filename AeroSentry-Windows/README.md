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

## Changes to the wall model since it was approved (Dec 2026)
The weights (`yolo11n-pose.pt`, the BiLSTM `.pth`) and the three `extract_*` / `train_*` files are **unchanged**.
Only the live path of the model service was changed, in two files:

- `model/backend/app/services/live_service.py`: after the normal person finder, a **second, zoomed look** at the wall area adds
  people the first pass missed (a person far from the camera or partly hidden, only 15 to 20 pixels wide after the picture is
  shrunk to 640). People the normal pass already finds are never changed. A person found only by the zoomed look must look like
  a body (upright, at least 8 sure joints, confidence 0.45), because zooming in also makes trees look like people.
  It costs about 65 ms a frame for a short wall and 150 ms for a long one.
- `model/backend/app/config.py`: the settings `rescue_small_people` (default on), `rescue_min_conf`, `rescue_image_size`,
  `rescue_min_joints` and `rescue_min_aspect`.

Checked on 39 of the test clips (21 climbing, 18 normal): the same alarm decision on every clip, 0 new false alarms.
Switch it off with the environment variable `RESCUE_SMALL_PEOPLE=false` (the model then behaves exactly as approved).
