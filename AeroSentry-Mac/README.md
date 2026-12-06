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
