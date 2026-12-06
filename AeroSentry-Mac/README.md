# AeroSentry backend + AI (Mac)

The ASP.NET backend and the AI services of AeroSentry. The apps (web, iOS, Flutter, React Native) are separate projects and
talk to this backend at `http://127.0.0.1:5078`.

## What is in the folder
| Folder | What it is |
|---|---|
| `backend/AeroSentry.Api` | the ASP.NET Core API (.NET 8, SQL Server). Start reading in `Controllers/`, then `Services/` |
| `model/` | the wall-crossing model (YOLO11n-pose + BiLSTM). Approved and frozen: do not edit |
| `face-service/` | finds faces for the authorized people (InsightFace) |
| `camera-worker/` | reads the camera video and sends frames to the backend |
| `video-server/` | MediaMTX: shows the cameras to the apps. The backend writes its camera list |
| `docs/` | how it works, the API, the database |

## Run everything with ONE command
Open Docker first (the database `aerosentry-sql` runs in it), then:
```bash
./start-all.sh
```
It starts the database, model, face service, backend, video server and camera worker, and prints when they are ready.
API page: <http://localhost:5078/swagger>. Messages of each service are in `logs/`. Stop everything: `./stop-all.sh`.

## Run one by one (each in its own Terminal tab, in this order)
```bash
docker start aerosentry-sql   # 1 database
./start-model.sh              # 2 wall model        (port 8011, takes about a minute)
./start-faces.sh              # 3 face service      (port 8020)
./start-backend.sh            # 4 backend           (port 5078; the first start creates the tables)
./start-video.sh              # 5 video server      (after the backend)
./start-worker.sh             # 6 camera worker     (last)
```

## Settings
All settings are in `backend/AeroSentry.Api/appsettings.json`. This Mac also has `appsettings.Local.json` next to it, with
the private database connection: it overrides the first file. Do not share or commit it.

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
