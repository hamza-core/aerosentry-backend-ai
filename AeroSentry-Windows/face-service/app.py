"""
AeroSentry face service  (port 8020)

WHAT IT DOES
    It finds faces in pictures and videos and gives each face a "fingerprint" (an embedding: 512 numbers).
    It stores nothing and knows nobody. The ASP.NET backend keeps the people in its database and decides who
    matches whom. It runs fully offline: the model files are read from ~/.insightface/models/buffalo_l.

THE ENDPOINTS (the backend's FaceClient.cs calls these)
    GET  /api/health                     is the service ready?
    POST /api/faces/analyze              one picture  ->  every face in it (box + fingerprint)
    POST /api/faces/enrollment-check     one camera picture  ->  is it a good picture for enrolling a person?
    POST /api/faces/enrollment-images    several pictures of ONE person  ->  the best 30 and the average fingerprint
    POST /api/faces/enrollment-frames    a video of ONE person facing the camera  ->  the same answer
    POST /api/faces/analyze-video        a video of a person turning the head  ->  the best picture of each pose

Run:  python -m uvicorn app:app --port 8020     (in the environment that has insightface, opencv, onnxruntime)
"""

import base64
import logging
import os
import tempfile
import threading
from contextlib import asynccontextmanager
from typing import List

import cv2
import numpy as np
from fastapi import FastAPI, File, Form, HTTPException, UploadFile
from insightface.app import FaceAnalysis
from insightface.model_zoo import get_model

logging.basicConfig(level=logging.INFO, format="%(asctime)s  %(levelname)-7s %(message)s", datefmt="%H:%M:%S")
log = logging.getLogger("face-service")


# ------------------------------------------------------------------------------------------------
# Settings
# ------------------------------------------------------------------------------------------------
MODEL_NAME = os.environ.get("FACE_MODEL", "buffalo_l")
DEFAULT_DET_SIZE = 640                 # the face finder looks at the picture at this size. Bigger finds smaller faces, slower
MAX_IMAGE_BYTES = 15 * 1024 * 1024
MAX_VIDEO_BYTES = 120 * 1024 * 1024
VIDEO_SAMPLES = 60                     # how many frames of a head-turn video are looked at

ENROLL_FRAMES = 30                     # the best 30 frames are kept for one person
ENROLL_CANDIDATES = 45                 # at most 45 good frames are collected, then the 30 sharpest are kept
ENROLL_EVERY_SECONDS = 0.4             # one frame every 0.4 seconds of a video
ENROLL_MIN_FACE_WIDTH = 100            # the face must be wider than this ...
ENROLL_PICTURE_WIDTH = 640             # ... when the picture is made 640 pixels wide


# ------------------------------------------------------------------------------------------------
# The models. They are loaded once, when the service starts.
# ------------------------------------------------------------------------------------------------
face_app = None                        # finds faces and makes fingerprints
pose_model = None                      # measures how far the head is turned (used for videos only)
current_det_size = DEFAULT_DET_SIZE
lock = threading.Lock()                # the face finder is used by one request at a time (about 70 ms each)


@asynccontextmanager
async def lifespan(_: FastAPI):
    global face_app, pose_model
    log.info("Loading %s (CPU, offline)...", MODEL_NAME)
    face_app = FaceAnalysis(name=MODEL_NAME, providers=["CPUExecutionProvider"], allowed_modules=["detection", "recognition"])
    face_app.prepare(ctx_id=-1, det_size=(DEFAULT_DET_SIZE, DEFAULT_DET_SIZE))

    pose_path = os.path.join(os.path.expanduser("~"), ".insightface", "models", MODEL_NAME, "1k3d68.onnx")
    if os.path.exists(pose_path):
        pose_model = get_model(pose_path, providers=["CPUExecutionProvider"])
        pose_model.prepare(ctx_id=-1)
    else:
        log.warning("%s not found: video analysis is switched off", pose_path)
    log.info("Face service ready.")
    yield


app = FastAPI(title="AeroSentry face service", version="0.1.0", lifespan=lifespan)


# ------------------------------------------------------------------------------------------------
# Small helpers
# ------------------------------------------------------------------------------------------------
def check_model_is_loaded():
    if face_app is None:
        raise HTTPException(503, "The face model is still loading")


def read_picture(upload):
    """The uploaded file as a picture (BGR numbers), or None when it is empty, too big or not a picture."""
    data = upload.file.read(MAX_IMAGE_BYTES + 1)
    if len(data) == 0 or len(data) > MAX_IMAGE_BYTES:
        return None
    return cv2.imdecode(np.frombuffer(data, dtype=np.uint8), cv2.IMREAD_COLOR)


def save_video_to_temp_file(upload, suffix):
    """Writes the uploaded video to a temporary file (OpenCV reads videos from files). Returns the file's path."""
    data = upload.file.read(MAX_VIDEO_BYTES + 1)
    if len(data) > MAX_VIDEO_BYTES:
        raise HTTPException(422, "The video is larger than 120 MB")
    temp = tempfile.NamedTemporaryFile(suffix=suffix, delete=False)
    temp.write(data)
    temp.close()
    return temp.name


def unit_length(vector):
    """The vector scaled to length 1 (so two fingerprints can be compared with a simple dot product)."""
    return vector / np.linalg.norm(vector)


def face_size(face):
    """Width times height of a face's box (used to put the biggest face first)."""
    return (face.bbox[2] - face.bbox[0]) * (face.bbox[3] - face.bbox[1])


def sharpness_of(frame, box):
    """How sharp a face is: the face is cut out, made 112 x 112 and grey, and the variance of its Laplacian is taken.
    A blurred or out-of-focus face gives a low number. Does not depend on the picture size."""
    height, width = frame.shape[:2]
    x1 = max(int(box[0]), 0)
    y1 = max(int(box[1]), 0)
    x2 = min(int(box[2]), width)
    y2 = min(int(box[3]), height)
    if x2 - x1 < 8 or y2 - y1 < 8:
        return 0.0
    crop = cv2.resize(frame[y1:y2, x1:x2], (112, 112))
    grey = cv2.cvtColor(crop, cv2.COLOR_BGR2GRAY)
    return float(cv2.Laplacian(grey, cv2.CV_64F).var())


# ------------------------------------------------------------------------------------------------
# GET /api/health
# ------------------------------------------------------------------------------------------------
@app.get("/api/health")
def health():
    status = "loading"
    if face_app is not None:
        status = "healthy"
    return {"status": status, "model": MODEL_NAME, "default_det_size": DEFAULT_DET_SIZE, "provider": "CPUExecutionProvider"}


# ------------------------------------------------------------------------------------------------
# POST /api/faces/analyze   one picture -> every face
# ------------------------------------------------------------------------------------------------
@app.post("/api/faces/analyze")
def analyze(image: UploadFile = File(..., description="A picture (JPEG or PNG)"),
            det_size: int = Form(DEFAULT_DET_SIZE, description="Face finder size, 320 to 1920. Bigger finds smaller faces, slower.")):
    global current_det_size
    check_model_is_loaded()
    if det_size < 320 or det_size > 1920:
        raise HTTPException(422, "det_size must be between 320 and 1920")

    data = image.file.read(MAX_IMAGE_BYTES + 1)
    if len(data) > MAX_IMAGE_BYTES:
        raise HTTPException(422, "The picture is larger than 15 MB")
    frame = cv2.imdecode(np.frombuffer(data, dtype=np.uint8), cv2.IMREAD_COLOR)
    if frame is None:
        raise HTTPException(422, "The upload is not a picture the service can read")

    with lock:
        if det_size != current_det_size:
            face_app.det_model.input_size = (det_size, det_size)
            current_det_size = det_size
        faces = face_app.get(frame)

    height, width = frame.shape[:2]
    result = []
    for face in sorted(faces, key=face_size, reverse=True):          # the biggest face first
        embedding = unit_length(face.embedding)
        item = {}
        item["box"] = [int(v) for v in face.bbox]                    # [left, top, right, bottom] in pixels
        item["det_score"] = round(float(face.det_score), 4)          # how sure the finder is that it is a face (0 to 1)
        item["embedding"] = [round(float(v), 6) for v in embedding]  # 512 numbers, length 1
        result.append(item)
    return {"image_width": width, "image_height": height, "faces": result}


# ------------------------------------------------------------------------------------------------
# Enrolling a person: judge one picture, collect the best ones, average their fingerprints
# ------------------------------------------------------------------------------------------------
def judge_picture(frame):
    """Looks at one picture: is there exactly one face, and is it wide enough?
    Returns (answer, resized picture, the face or None)."""
    height, width = frame.shape[:2]
    if width != ENROLL_PICTURE_WIDTH:
        new_height = max(1, round(height * ENROLL_PICTURE_WIDTH / width))
        frame = cv2.resize(frame, (ENROLL_PICTURE_WIDTH, new_height))
    with lock:
        faces = face_app.get(frame)
    height, width = frame.shape[:2]

    answer = {"faces": len(faces), "ok": False, "message": "Position your face in the center",
              "box": None, "face_width": 0, "sharpness": 0.0}
    if len(faces) > 1:
        answer["message"] = "Only 1 person allowed during enrollment!"
    if len(faces) != 1:
        return answer, frame, None

    face = faces[0]
    x1 = float(face.bbox[0])
    y1 = float(face.bbox[1])
    x2 = float(face.bbox[2])
    y2 = float(face.bbox[3])
    answer["box"] = [max(x1 / width, 0.0), max(y1 / height, 0.0), min(x2 / width, 1.0), min(y2 / height, 1.0)]
    answer["face_width"] = int(x2 - x1)
    answer["sharpness"] = round(sharpness_of(frame, [x1, y1, x2, y2]), 1)
    if answer["face_width"] <= ENROLL_MIN_FACE_WIDTH:
        answer["message"] = "Please step closer"
        return answer, frame, None

    answer["ok"] = True
    answer["message"] = "Good frame"
    return answer, frame, face


def make_candidate(answer, frame, face, seconds):
    """A good frame, ready to be sent back: its numbers, its fingerprint and the picture itself (JPEG, base64)."""
    worked, jpeg = cv2.imencode(".jpg", frame, [cv2.IMWRITE_JPEG_QUALITY, 90])
    if not worked:
        return None
    candidate = {}
    candidate["time_seconds"] = round(seconds, 2)
    candidate["face_width"] = answer["face_width"]
    candidate["sharpness"] = answer["sharpness"]
    candidate["raw"] = face.embedding                          # only used for the average; not sent back
    candidate["embedding"] = unit_length(face.embedding).tolist()
    candidate["jpeg_base64"] = base64.b64encode(jpeg.tobytes()).decode("ascii")
    return candidate


def count_rejected(counts, answer):
    """Remembers why a picture was not usable."""
    if answer["faces"] > 1:
        counts["many_faces"] += 1
    elif answer["faces"] == 1:
        counts["too_small"] += 1
    else:
        counts["no_face"] += 1


def by_sharpness(candidate):
    return candidate["sharpness"]


def by_time(candidate):
    return candidate["time_seconds"]


def make_enrollment_answer(candidates, counts, seconds):
    """Keeps the 30 sharpest candidates (in the order they were taken) and averages their fingerprints."""
    sharpest = sorted(candidates, key=by_sharpness, reverse=True)[:ENROLL_FRAMES]
    kept = sorted(sharpest, key=by_time)

    mean_embedding = []
    if len(kept) > 0:
        average = np.mean([c["raw"] for c in kept], axis=0)       # average the fingerprints ...
        mean_embedding = unit_length(average).tolist()            # ... and scale the result back to length 1

    frames = []
    for c in kept:
        frame_info = {}
        for key in c:
            if key != "raw":
                frame_info[key] = c[key]
        frames.append(frame_info)

    answer = {"wanted": ENROLL_FRAMES, "frames": frames, "mean_embedding": mean_embedding,
              "good": len(candidates), "seconds_used": round(seconds, 1)}
    answer.update(counts)
    return answer


@app.post("/api/faces/enrollment-check")
def enrollment_check(image: UploadFile = File(..., description="One camera picture, while a person is being enrolled")):
    """For the live capture screen: where is the face, is the picture good enough, how sharp is it? Stores nothing."""
    check_model_is_loaded()
    frame = read_picture(image)
    if frame is None:
        raise HTTPException(422, "The upload is not a picture the service can read")
    answer, _, _ = judge_picture(frame)
    return answer


@app.post("/api/faces/enrollment-images")
def enrollment_images(images: List[UploadFile] = File(..., description="The captured pictures of ONE person (up to 60)")):
    """The pictures chosen on the capture screen. Each one is judged again here: what the app said is not trusted."""
    check_model_is_loaded()
    if len(images) > 60:
        raise HTTPException(422, "At most 60 pictures")

    candidates = []
    counts = {"sampled": 0, "no_face": 0, "many_faces": 0, "too_small": 0}
    number = 0
    for upload in images:
        frame = read_picture(upload)
        if frame is None:
            raise HTTPException(422, "Picture %d cannot be read" % (number + 1))
        counts["sampled"] += 1
        answer, frame, face = judge_picture(frame)
        if face is None:
            count_rejected(counts, answer)
        else:
            candidate = make_candidate(answer, frame, face, float(number))
            if candidate is not None:
                candidates.append(candidate)
        number += 1
    return make_enrollment_answer(candidates, counts, 0.0)


@app.post("/api/faces/enrollment-frames")
def enrollment_frames(video: UploadFile = File(..., description="A video of about 20 seconds of ONE person facing the camera")):
    """One frame about every 0.4 s. Of up to 45 good frames (exactly one face, wider than 100 px) the 30 sharpest are kept,
    and the person's fingerprint is the average of those 30."""
    check_model_is_loaded()
    path = save_video_to_temp_file(video, ".video")

    candidates = []
    counts = {"sampled": 0, "no_face": 0, "many_faces": 0, "too_small": 0}
    frames_read = 0
    seconds = 0.0
    try:
        capture = cv2.VideoCapture(path)
        if not capture.isOpened():
            raise HTTPException(422, "The upload is not a video the service can read")
        fps = capture.get(cv2.CAP_PROP_FPS) or 0.0
        if fps < 1.0 or fps > 120.0:        # a browser recording may not say its frame rate (it can claim 1000)
            fps = 30.0

        next_time = 0.0
        while len(candidates) < ENROLL_CANDIDATES:
            worked, frame = capture.read()
            if not worked:
                break
            # The frame's own time in the video; when the file does not say, count the frames.
            stamp = (capture.get(cv2.CAP_PROP_POS_MSEC) or 0.0) / 1000.0
            if stamp > 0:
                seconds = stamp
            else:
                seconds = frames_read / fps
            frames_read += 1

            if seconds + 1e-6 < next_time:
                continue                    # not yet time for the next frame
            next_time = seconds + ENROLL_EVERY_SECONDS

            counts["sampled"] += 1
            answer, frame, face = judge_picture(frame)
            if face is None:
                count_rejected(counts, answer)
            else:
                candidate = make_candidate(answer, frame, face, seconds)
                if candidate is not None:
                    candidates.append(candidate)
        capture.release()
    finally:
        os.unlink(path)
    return make_enrollment_answer(candidates, counts, seconds)


# ------------------------------------------------------------------------------------------------
# POST /api/faces/analyze-video   a person turns the head -> the best picture of each pose
# ------------------------------------------------------------------------------------------------
# The person is asked to look straight, turn left, turn right, tilt up and tilt down. We do not depend on timing: every
# frame we look at gets its head angles (degrees), its sharpness and its fingerprint, then the sharpest frame of each
# pose wins. Whether a positive angle means "left" or "up" depends on the camera (mirroring), so a pose is named by ORDER:
# the side the person turned to FIRST is "left", the tilt they made FIRST is "up".

ALL_POSES = ["front", "left", "right", "up", "down"]
FRONT_YAW = 8.6                  # degrees: below this the head looks straight
FRONT_PITCH = 6.9
TURN_FROM = 14.3                 # a turn counts from this angle ...
TURN_TO = 37.2                   # ... up to this one (more than that is a side view the model cannot match)
TILT_FROM = 8.6
TILT_TO = 31.5
SIDE_PITCH_TOLERANCE = 14.3      # while turned sideways, the up/down angle may differ this much
TILT_YAW_TOLERANCE = 17.2        # while tilted, the face must still look roughly forward


def sharpness_and_width(shot):
    return (shot["sharp"], shot["width"])


def best_shot(shots):
    """The sharpest shot (when equally sharp, the widest face). None when the list is empty."""
    best = None
    for shot in shots:
        if best is None or sharpness_and_width(shot) > sharpness_and_width(best):
            best = shot
    return best


def straightest_shot(shots):
    """The shot whose head is closest to looking straight at the camera."""
    best = None
    for shot in shots:
        if best is None or abs(shot["yaw"]) + abs(shot["delta"]) < abs(best["yaw"]) + abs(best["delta"]):
            best = shot
    return best


def pick_two_sides(shots, angle, other_angle, from_degrees, to_degrees, other_tolerance, fallback_from, names):
    """Finds one shot for each side of a movement (turn left/right, or tilt up/down).
    angle / other_angle are "yaw" or "delta". The side visited first gets names[0]. Returns {name: shot} or None."""
    sides = []
    for sign in (1, -1):
        # Every shot where the head went at least `from_degrees` towards this side.
        reaches = []
        for shot in shots:
            if shot[angle] * sign > from_degrees:
                reaches.append(shot)
        if len(reaches) == 0:
            return None

        first_seen = reaches[0]["index"]
        for shot in reaches:
            if shot["index"] < first_seen:
                first_seen = shot["index"]

        # The good ones: the angle is in the wanted range and the other angle is not too far off.
        good = []
        for shot in reaches:
            amount = shot[angle] * sign
            if from_degrees <= amount <= to_degrees and abs(shot[other_angle]) < other_tolerance:
                good.append(shot)

        pick = best_shot(good)
        if pick is None:
            # None is good enough: take the one that went furthest (but at least `fallback_from`).
            furthest = None
            for shot in reaches:
                if shot[angle] * sign > fallback_from:
                    if furthest is None or shot[angle] * sign > furthest[angle] * sign:
                        furthest = shot
            pick = furthest
        if pick is None:
            return None
        sides.append((first_seen, pick))

    # The side visited first is names[0].
    if sides[1][0] < sides[0][0]:
        sides.reverse()
    return {names[0]: sides[0][1], names[1]: sides[1][1]}


def choose_poses(shots):
    """shots: one dictionary per usable frame (index, yaw, pitch, width, sharp).
    Returns ({pose: shot}, [poses that were not found])."""
    if len(shots) == 0:
        return {}, list(ALL_POSES)

    # The person's own "straight up/down" angle: the middle pitch of the frames that look forward.
    forward_pitches = []
    for shot in shots:
        if abs(shot["yaw"]) < 12:
            forward_pitches.append(shot["pitch"])
    if len(forward_pitches) == 0:
        for shot in shots:
            forward_pitches.append(shot["pitch"])
    forward_pitches.sort()
    baseline = forward_pitches[len(forward_pitches) // 2]
    for shot in shots:
        shot["delta"] = shot["pitch"] - baseline          # how far up or down from the person's own straight

    chosen = {}
    missing = []

    # front: the sharpest frame that looks straight (or, if none does, the frame closest to straight)
    straight = []
    for shot in shots:
        if abs(shot["yaw"]) < FRONT_YAW and abs(shot["delta"]) < FRONT_PITCH:
            straight.append(shot)
    chosen["front"] = best_shot(straight)
    if chosen["front"] is None:
        chosen["front"] = straightest_shot(shots)

    turns = pick_two_sides(shots, "yaw", "delta", TURN_FROM, TURN_TO, SIDE_PITCH_TOLERANCE, 8.6, ("left", "right"))
    tilts = pick_two_sides(shots, "delta", "yaw", TILT_FROM, TILT_TO, TILT_YAW_TOLERANCE, 5.7, ("up", "down"))

    for pose in ["left", "right"]:
        if turns is not None and pose in turns:
            chosen[pose] = turns[pose]
        else:
            missing.append(pose)
    for pose in ["up", "down"]:
        if tilts is not None and pose in tilts:
            chosen[pose] = tilts[pose]
        else:
            missing.append(pose)
    return chosen, missing


@app.post("/api/faces/analyze-video")
def analyze_video(video: UploadFile = File(..., description="A short video (about 10 to 20 seconds) of one person turning their head"),
                  samples: int = Form(VIDEO_SAMPLES, description="How many frames to look at (20 to 120)")):
    check_model_is_loaded()
    if pose_model is None:
        raise HTTPException(503, "Video analysis is not available: the head-pose model (1k3d68.onnx) is missing")
    samples = max(20, min(int(samples), 120))
    path = save_video_to_temp_file(video, ".mp4")

    shots = []
    jpegs = {}              # frame number -> JPEG picture
    fingerprints = {}       # frame number -> fingerprint
    frames_read = 0
    frames_looked_at = 0
    frames_with_one_face = 0
    try:
        capture = cv2.VideoCapture(path)
        if not capture.isOpened():
            raise HTTPException(422, "The upload is not a video the service can read")
        total = int(capture.get(cv2.CAP_PROP_FRAME_COUNT) or 0)
        fps = capture.get(cv2.CAP_PROP_FPS) or 25.0

        # Look at about `samples` frames, spread over the whole video.
        if total > 0:
            step = max(1, round(total / samples))
        else:
            step = max(1, round(fps / 4))

        index = -1
        while True:
            worked, frame = capture.read()
            if not worked:
                break
            index += 1
            frames_read += 1
            if index % step != 0:
                continue
            frames_looked_at += 1

            with lock:
                faces = face_app.get(frame)
                if len(faces) != 1:                 # nobody, or two people: not usable
                    continue
                face = faces[0]
                pose_model.get(frame, face)         # fills in face.pose (the head angles)
            frames_with_one_face += 1

            pitch = float(face.pose[0])
            yaw = float(face.pose[1])
            box = [float(v) for v in face.bbox]
            shot = {"index": index, "time": round(index / fps, 2), "yaw": yaw, "pitch": pitch,
                    "width": int(box[2] - box[0]), "sharp": sharpness_of(frame, box), "det_score": float(face.det_score)}
            shots.append(shot)

            worked, jpeg = cv2.imencode(".jpg", frame, [cv2.IMWRITE_JPEG_QUALITY, 92])
            if worked:
                jpegs[index] = jpeg.tobytes()
                fingerprints[index] = unit_length(face.embedding)
        capture.release()
        duration = 0.0
        if fps:
            duration = frames_read / fps
    finally:
        os.unlink(path)

    log.info("video: %d frames read, %d looked at, %d with exactly one face", frames_read, frames_looked_at, frames_with_one_face)

    usable_shots = []
    for shot in shots:
        if shot["index"] in jpegs:
            usable_shots.append(shot)
    chosen, missing = choose_poses(usable_shots)

    poses = []
    for pose in ALL_POSES:
        shot = chosen.get(pose)
        if shot is None:
            continue
        item = {}
        item["pose"] = pose
        item["frame_index"] = shot["index"]
        item["time_seconds"] = shot["time"]
        item["yaw"] = round(shot["yaw"], 1)
        item["pitch"] = round(shot["pitch"], 1)
        item["face_width"] = shot["width"]
        item["sharpness"] = round(shot["sharp"], 1)
        item["det_score"] = round(shot["det_score"], 4)
        item["embedding"] = [round(float(v), 6) for v in fingerprints[shot["index"]]]
        item["jpeg_base64"] = base64.b64encode(jpegs[shot["index"]]).decode("ascii")
        poses.append(item)

    return {"frames_read": frames_read, "frames_analyzed": frames_looked_at, "frames_with_one_face": frames_with_one_face,
            "duration_seconds": round(duration, 1), "poses": poses, "missing": missing}
