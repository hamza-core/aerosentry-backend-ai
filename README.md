# AeroSentry backend + AI

The ASP.NET Core backend (.NET 8) and the AI services of the AeroSentry house-wall monitoring project.
The apps (web, iOS, Flutter, React Native) are in their own repositories and talk to this backend at `http://127.0.0.1:5078`.

Two folders, the same code, different start scripts. **Use the one for your computer:**

| Folder | For | Start |
|---|---|---|
| [`AeroSentry-Windows`](AeroSentry-Windows) | Windows laptops (the team) | `setup.bat` once, then `start-all.bat` |
| [`AeroSentry-Mac`](AeroSentry-Mac) | Mac | `./start-all.sh` |

Each folder has its own `README.md` with the steps.

## What is inside each folder
`backend/` the ASP.NET API, `model/` the frozen wall-crossing model (YOLO11n-pose + BiLSTM, do not edit),
`face-service/` face recognition for authorized people, `camera-worker/` reads the cameras, `video-server/` MediaMTX.

## Notes
- All backend settings are in one file: `backend/AeroSentry.Api/appsettings.json`.
- The face-model files (`.onnx`, about 335 MB) are not in git. Download `face-model.zip` from this repository's **Releases**
  and unzip it into `AeroSentry-Windows/face-model/`. (Mac uses the copy in `~/.insightface`.)
- The face model is for non-commercial research use only. Keep this repository private.
