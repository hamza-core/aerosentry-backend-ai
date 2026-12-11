"""
AeroSentry camera worker

WHAT IT DOES (in plain words)
    1. Every 5 seconds it asks the backend: "which walls must I watch?"   (GET  /api/v1/worker/get-jobs)
    2. For each wall it opens the camera video and starts one "watcher" (a thread).
    3. The watcher reads the video, keeps only some frames, and sends each kept frame to the backend
                                                                          (POST /api/v1/worker/send-frame)
       The backend asks the wall model, finds the wall cell and saves an alarm. This program never talks to the model.
    4. It also sends a small "preview" picture (the camera picture with a box round each person) so the apps can show it
                                                                          (POST /api/v1/worker/post-preview)

WHICH FRAMES ARE KEPT
    The model was trained on every 5th frame of videos that ran at about 25 frames per second, which is about 5 frames
    every second. So:
      - a phone camera ("IP Webcam", an http address) has no fixed frame rate: we keep 5 frames every SECOND;
      - every other camera (rtsp) keeps every 5th frame (frames 0, 5, 10, ...).
    If the backend and the model need longer than that for one frame, the gap between kept frames is made bigger by itself,
    so frames never pile up (the model then sees frames further apart than in training: a warning is printed once).

WHEN THE CAMERA MOVES
    If the camera is knocked or moved quickly, the whole picture changes. The wall model can then "see" a person who is not
    there and raise a false alarm that stays on for many seconds. So when most of the picture changes between two frames, the
    worker sends NOTHING until the picture has been steady for a moment, and then carries on.

RUN (in the environment that has opencv and requests):
    python worker.py
    python worker.py --backend http://192.168.1.10:5078 --key my-key        (only if the backend is somewhere else)
"""

import argparse
import logging
import math
import os
import sys
import threading
import time

# Read RTSP over TCP (the default, UDP, loses pieces of the picture on Wi-Fi) and give up on a dead camera after 10 seconds.
# This must be set BEFORE opencv is imported.
os.environ.setdefault("OPENCV_FFMPEG_CAPTURE_OPTIONS", "rtsp_transport;tcp|stimeout;10000000")

import cv2
import requests

log = logging.getLogger("worker")

# ------------------------------------------------------------------------------------------------
# Settings
# ------------------------------------------------------------------------------------------------
# The same key as Worker:ApiKey in the backend's appsettings.Development.json.
DEFAULT_KEY = "aerosentry-worker-key"

EVERY_NTH_FRAME = 5           # rtsp cameras: keep frame 0, 5, 10, ...
PHONE_FRAMES_PER_SECOND = 5   # phone cameras (http): keep this many frames every second
PACE_MARGIN = 1.25            # keep frames this much further apart than one frame takes (backend + model)
JOB_CHECK_SECONDS = 5         # how often to ask the backend for the list of walls
REPORT_SECONDS = 30           # how often to print a short report

# Camera moved? Look at a tiny grey copy of the picture (64 x 36). If more than MOVE_FRACTION of its dots changed by more
# than MOVE_LEVEL (out of 255) compared with two frames earlier, the camera has moved. Measured: normal video never
# changes more than 12 %, a camera shaken by hand changes 28 to 47 %, so 20 % separates them.
MOVE_LEVEL = 25
MOVE_FRACTION = 0.20
MOVE_STEADY_SECONDS = 1.5     # the picture must stay steady this long before frames are sent again


# ------------------------------------------------------------------------------------------------
# Which frames to keep
# ------------------------------------------------------------------------------------------------
class FrameSampler:
    """Answers one question for every frame of a stream: keep this frame or not?"""

    def __init__(self, is_phone):
        self.is_phone = is_phone
        self.next_index = 0          # rtsp: the number of the next frame to keep
        self.next_time = None        # phone: the second at which the next frame is to be kept

    def gap_in_frames(self, camera_fps, seconds_per_frame):
        """rtsp: how many frames lie between two kept frames right now (5, or more when the analysis is slow)."""
        gap = EVERY_NTH_FRAME
        if seconds_per_frame and camera_fps:
            slow_gap = math.ceil(PACE_MARGIN * seconds_per_frame * camera_fps)
            if slow_gap > gap:
                gap = slow_gap
        return gap

    def keep(self, frame_index, seconds_since_start, camera_fps, seconds_per_frame):
        """frame_index: 0 for the first frame of the stream. seconds_per_frame: how long the last frames took to analyse."""
        if self.is_phone:
            if self.next_time is None:
                self.next_time = seconds_since_start
            if seconds_since_start < self.next_time:
                return False
            interval = 1.0 / PHONE_FRAMES_PER_SECOND
            if seconds_per_frame and PACE_MARGIN * seconds_per_frame > interval:
                interval = PACE_MARGIN * seconds_per_frame
            self.next_time += interval
            if seconds_since_start - self.next_time > 2 * interval:
                self.next_time = seconds_since_start + interval      # the stream stalled: do not rush to catch up
            return True

        if frame_index < self.next_index:
            return False
        self.next_index = frame_index + self.gap_in_frames(camera_fps, seconds_per_frame)
        return True


# ------------------------------------------------------------------------------------------------
# Has the camera moved?
# ------------------------------------------------------------------------------------------------
def tiny_copy(frame):
    """A small grey, slightly blurred copy of the picture (64 x 36), enough to see that everything moved."""
    grey = cv2.cvtColor(frame, cv2.COLOR_BGR2GRAY)
    small = cv2.resize(grey, (64, 36), interpolation=cv2.INTER_AREA)
    return cv2.GaussianBlur(small, (3, 3), 0)


def picture_jumped(older_copy, newer_copy):
    """True when a large part of the picture changed at once (the camera moved), not just a person walking in it."""
    difference = cv2.absdiff(older_copy, newer_copy)
    changed_part = float((difference > MOVE_LEVEL).mean())
    return changed_part > MOVE_FRACTION


# ------------------------------------------------------------------------------------------------
# The preview picture
# ------------------------------------------------------------------------------------------------
def draw_preview(frame, result):
    """The camera picture, about 640 pixels wide, with a box round every person: orange, or RED while the alarm is on.
    Each box says "Person 87% - A2" (the model's confidence and the wall cell). Returns the JPEG bytes."""
    height, width = frame.shape[:2]
    if width > 640:
        scale = 640.0 / width
        picture = cv2.resize(frame, (int(width * scale), int(height * scale)))
    else:
        picture = frame.copy()
    small_height, small_width = picture.shape[:2]

    alarm_on = bool(result.get("alarmActive"))
    colour = (0, 165, 255)                      # orange (the colours are blue, green, red)
    if alarm_on:
        colour = (0, 0, 255)                    # red

    people = result.get("people")
    if people is None:
        people = []
    for person in people:
        if person.get("isRealPerson") is False:
            continue                            # only a hand / an arm (the backend checked the body): not a person
        box = person.get("box")                 # [left, top, right, bottom] as fractions of the picture
        if box is None or len(box) != 4 or box[0] >= box[2] or box[1] >= box[3]:
            continue                            # a broken box (left past right): do not draw it
        x1 = int(box[0] * small_width)
        y1 = int(box[1] * small_height)
        x2 = int(box[2] * small_width)
        y2 = int(box[3] * small_height)
        thickness = 2
        if alarm_on:
            thickness = 3
        cv2.rectangle(picture, (x1, y1), (x2, y2), colour, thickness)

        confidence = person.get("confidence")
        if confidence is None:
            confidence = 0
        label = "Person %d%%" % round(confidence * 100)
        cell = person.get("cellLabel")
        if cell:
            label = label + " - " + cell
        (text_width, text_height), _ = cv2.getTextSize(label, cv2.FONT_HERSHEY_SIMPLEX, 0.5, 1)
        label_top = max(y1 - text_height - 8, 0)
        cv2.rectangle(picture, (x1, label_top), (x1 + text_width + 8, label_top + text_height + 8), colour, -1)
        cv2.putText(picture, label, (x1 + 4, label_top + text_height + 2), cv2.FONT_HERSHEY_SIMPLEX, 0.5,
                    (255, 255, 255), 1, cv2.LINE_AA)

        # The foot point: the spot the backend uses to decide which wall cell the person is in.
        foot_x = int(person.get("footX", 0) * small_width)
        foot_y = int(person.get("footY", 0) * small_height)
        cv2.circle(picture, (foot_x, foot_y), 4, colour, -1)

    if alarm_on:
        (text_width, text_height), _ = cv2.getTextSize("ALARM", cv2.FONT_HERSHEY_SIMPLEX, 0.7, 2)
        cv2.rectangle(picture, (0, 0), (text_width + 20, text_height + 18), (0, 0, 255), -1)
        cv2.putText(picture, "ALARM", (10, text_height + 8), cv2.FONT_HERSHEY_SIMPLEX, 0.7, (255, 255, 255), 2, cv2.LINE_AA)

    worked, jpeg = cv2.imencode(".jpg", picture, [cv2.IMWRITE_JPEG_QUALITY, 70])
    return jpeg.tobytes()


# ------------------------------------------------------------------------------------------------
# One watcher (one thread) for each wall
# ------------------------------------------------------------------------------------------------
class StreamWatcher(threading.Thread):
    def __init__(self, job, source, backend, key):
        threading.Thread.__init__(self, daemon=True, name="wall-" + job["wallName"])
        self.job = job                       # what the backend told us about the wall
        self.wall_name = job["wallName"]
        self.source = source                 # the camera address to read
        self.backend = backend
        self.key = key
        self.stop_event = threading.Event()
        self.sending = threading.Lock()      # held while one frame is being sent (we never send two at once)
        self.sending_preview = threading.Lock()
        self.preview_error_time = 0.0        # when a failed preview was last reported
        self.sent = 0
        self.skipped = 0                     # frames not sent because the previous one was still being analysed
        self.alarms = 0
        self.seconds_per_frame = None        # how long one frame takes (backend + model), smoothed
        self.first_reply = True              # the first answer of a stream is slow (the model warms up): not counted

    def stop(self):
        self.stop_event.set()

    def run(self):
        wait_seconds = 2
        while not self.stop_event.is_set():
            capture = cv2.VideoCapture(self.source)
            if not capture.isOpened():
                log.warning("[%s] cannot open the camera, trying again in %d s", self.wall_name, wait_seconds)
                self.stop_event.wait(wait_seconds)
                wait_seconds = min(wait_seconds * 2, 30)
                continue
            wait_seconds = 2
            self.watch(capture)
            capture.release()
            if not self.stop_event.is_set():
                log.warning("[%s] the video stopped, reconnecting", self.wall_name)
                self.stop_event.wait(2)

    def watch(self, capture):
        """Reads frames from one open camera until it stops (or we are told to stop)."""
        is_phone = self.source.lower().startswith("http")
        sampler = FrameSampler(is_phone)
        self.first_reply = True              # a new stream: the model opens a new session on its first frame
        if is_phone:
            log.info("[%s] watching a phone camera, keeping %d frames every second", self.wall_name, PHONE_FRAMES_PER_SECOND)
        else:
            log.info("[%s] watching a camera, keeping every %dth frame", self.wall_name, EVERY_NTH_FRAME)

        started = time.monotonic()
        frame_number = 0
        camera_fps = None                    # measured below, about once a second
        fps_start = time.monotonic()
        fps_frames = 0
        report_start = time.monotonic()
        report_frames = 0
        report_sent = self.sent
        report_skipped = self.skipped
        shape_checked = False
        warned_slow = False
        recent_copies = []                   # tiny copies of the last 3 frames, to notice a moving camera
        steady_after = 0.0                   # no frames are sent before this time (the camera moved shortly before)
        camera_was_moving = False
        paused_frames = 0

        while not self.stop_event.is_set():
            worked, frame = capture.read()      # waits for the next frame of the camera
            if not worked:
                return
            frame_number += 1
            report_frames += 1
            seconds = time.monotonic() - started

            if not shape_checked:
                shape_checked = True
                self.check_picture_shape(frame)

            # Measure the camera's real frame rate (needed to know how long a gap of N frames is).
            fps_frames += 1
            elapsed = time.monotonic() - fps_start
            if elapsed >= 1.0:
                measured = fps_frames / elapsed
                if camera_fps is None:
                    camera_fps = measured
                else:
                    camera_fps = 0.5 * camera_fps + 0.5 * measured
                fps_start = time.monotonic()
                fps_frames = 0

            # Did the camera just move? Then send nothing until the picture is steady again.
            recent_copies.append(tiny_copy(frame))
            if len(recent_copies) > 3:
                recent_copies.pop(0)
            if len(recent_copies) == 3 and picture_jumped(recent_copies[0], recent_copies[2]):
                steady_after = time.monotonic() + MOVE_STEADY_SECONDS
            camera_is_moving = time.monotonic() < steady_after
            if camera_is_moving and not camera_was_moving:
                log.warning("[%s] the camera moved: no pictures are sent until it is steady again", self.wall_name)
            if camera_was_moving and not camera_is_moving:
                log.info("[%s] the camera is steady again: detection continues (%d pictures were held back)",
                         self.wall_name, paused_frames)
                paused_frames = 0
            camera_was_moving = camera_is_moving

            frame_index = frame_number - 1      # 0 for the first frame, like the numbering of the training videos
            if camera_is_moving:
                paused_frames += 1
            elif sampler.keep(frame_index, seconds, camera_fps, self.seconds_per_frame):
                if not is_phone and not warned_slow and self.seconds_per_frame:
                    if sampler.gap_in_frames(camera_fps, self.seconds_per_frame) > EVERY_NTH_FRAME:
                        log.warning("[%s] one frame takes %.0f ms to analyse, so frames are kept further apart than the %d "
                                    "the model was trained on. Detection works. A faster computer for the model removes this.",
                                    self.wall_name, self.seconds_per_frame * 1000, EVERY_NTH_FRAME)
                        warned_slow = True

                # Never let a slow answer pile frames up: when the last frame is still being sent, skip this one.
                if self.sending.acquire(blocking=False):
                    jpeg = cv2.imencode(".jpg", frame)[1].tobytes()
                    threading.Thread(target=self.send_frame, args=(jpeg, frame_index, seconds, frame), daemon=True).start()
                else:
                    self.skipped += 1

            now = time.monotonic()
            if now - report_start >= REPORT_SECONDS:
                span = now - report_start
                sent_now = self.sent - report_sent
                skipped_now = self.skipped - report_skipped
                analysis_ms = 0
                if self.seconds_per_frame:
                    analysis_ms = self.seconds_per_frame * 1000
                log.info("[%s] camera %.1f fps | sent %.1f/s | skipped %d | analysis %.0f ms/frame | alarms so far %d",
                         self.wall_name, report_frames / span, sent_now / span, skipped_now, analysis_ms, self.alarms)
                if skipped_now > 0.2 * (sent_now + skipped_now) and sent_now + skipped_now > 5:
                    log.warning("[%s] %d of %d frames were skipped: the backend or the model is too slow",
                                self.wall_name, skipped_now, sent_now + skipped_now)
                report_start = now
                report_frames = 0
                report_sent = self.sent
                report_skipped = self.skipped

    def check_picture_shape(self, frame):
        """The wall lines were drawn on a picture of a certain shape. The camera must send the same shape."""
        height, width = frame.shape[:2]
        drawn_width = self.job.get("frameWidth") or 0
        drawn_height = self.job.get("frameHeight") or 0
        if drawn_width and drawn_height:
            camera_shape = width / height
            drawn_shape = drawn_width / drawn_height
            if abs(camera_shape - drawn_shape) / drawn_shape > 0.02:
                log.warning("[%s] the camera sends %dx%d but the wall was drawn on %dx%d: the wall lines will not line up. "
                            "Draw the wall again on this camera's picture.", self.wall_name, width, height, drawn_width, drawn_height)

    def send_frame(self, jpeg, frame_index, seconds, frame):
        """Sends one frame to the backend and handles the answer. Runs in its own thread."""
        began = time.monotonic()
        try:
            response = requests.post(
                self.backend + "/api/v1/worker/send-frame",
                params={"wallId": self.job["wallId"]},
                data={"frameIndex": frame_index, "timestampSeconds": round(seconds, 3)},
                files={"frame": ("frame.jpg", jpeg, "image/jpeg")},
                headers={"X-Worker-Key": self.key},
                timeout=30,
            )
            took = time.monotonic() - began
            if self.first_reply:
                self.first_reply = False         # the first frame also loads the model: not a normal speed
            elif self.seconds_per_frame is None:
                self.seconds_per_frame = took
            else:
                self.seconds_per_frame = 0.7 * self.seconds_per_frame + 0.3 * took

            if response.status_code == 200:
                self.sent += 1
                result = response.json()
                # Draw and upload the preview in another thread, so it never slows the analysis down.
                threading.Thread(target=self.send_preview, args=(frame, result), daemon=True).start()
                if result.get("alarmRaised"):
                    self.alarms += 1
                    cell = result.get("cellLabel")
                    if not cell:
                        cell = "outside every cell"
                    log.warning("[%s] ALARM  probability=%.2f  cell=%s  %s", self.wall_name, result["probability"],
                                cell, result.get("incidentCode") or "")
            elif response.status_code == 409:
                log.info("[%s] the wall was switched off", self.wall_name)
            else:
                log.error("[%s] backend answered %d: %s", self.wall_name, response.status_code, response.text[:200])
        except requests.RequestException as error:
            log.error("[%s] backend not reachable: %s", self.wall_name, error)
        finally:
            self.sending.release()

    def send_preview(self, frame, result):
        """Draws the preview and uploads it. When the last upload is still going, this picture is simply skipped."""
        if not self.sending_preview.acquire(blocking=False):
            return
        try:
            requests.post(
                self.backend + "/api/v1/worker/post-preview",
                params={"wallId": self.job["wallId"]},
                files={"frame": ("preview.jpg", draw_preview(frame, result), "image/jpeg")},
                headers={"X-Worker-Key": self.key},
                timeout=3,
            ).raise_for_status()
        except requests.RequestException as error:
            now = time.monotonic()
            if now - self.preview_error_time > 60:       # report this at most once a minute
                self.preview_error_time = now
                log.warning("[%s] the preview could not be sent: %s (detection itself is not affected)", self.wall_name, error)
        finally:
            self.sending_preview.release()


# ------------------------------------------------------------------------------------------------
# The main loop: one watcher for every wall the backend wants watched
# ------------------------------------------------------------------------------------------------
def get_jobs(backend, key):
    """Asks the backend which walls to watch. Returns a list of jobs (dictionaries)."""
    response = requests.get(backend + "/api/v1/worker/get-jobs", headers={"X-Worker-Key": key}, timeout=10)
    if response.status_code == 401:
        log.error("The backend refused the worker key (it must be the same as Worker:ApiKey in the backend settings)")
        sys.exit(1)
    response.raise_for_status()
    return response.json()


def choose_source(job):
    """Which address to read. A phone camera (an http address) is read directly, because the video server cannot read
    that kind of stream. Every rtsp camera is read through the video server (MediaMTX)."""
    if job["cameraSourceUrl"].lower().startswith("http"):
        return job["cameraSourceUrl"]
    return job["mediaSourceUrl"]


def main():
    parser = argparse.ArgumentParser(description="AeroSentry camera worker")
    parser.add_argument("--backend", default=os.environ.get("BACKEND_URL", "http://localhost:5078"), help="the backend address")
    default_key = os.environ.get("WORKER_KEY")
    if not default_key:
        default_key = DEFAULT_KEY
    parser.add_argument("--key", default=default_key, help="only needed when Worker:ApiKey was changed in the backend")
    args = parser.parse_args()

    logging.basicConfig(level=logging.INFO, format="%(asctime)s  %(levelname)-7s %(message)s", datefmt="%H:%M:%S")
    log.info("Camera worker started. Backend: %s", args.backend)

    watchers = {}                            # wall id -> its StreamWatcher
    try:
        while True:
            jobs = None
            try:
                jobs = {}
                for job in get_jobs(args.backend, args.key):
                    jobs[job["wallId"]] = job
            except requests.RequestException as error:
                log.error("Cannot get the list of walls from the backend: %s", error)
                jobs = None

            if jobs is not None:
                # Stop watching walls that were switched off.
                for wall_id in list(watchers):
                    if wall_id not in jobs:
                        log.info("Stop watching %s", watchers[wall_id].wall_name)
                        watchers.pop(wall_id).stop()

                # Start watching walls that must be watched (and restart a watcher that has died).
                for wall_id in jobs:
                    watcher = watchers.get(wall_id)
                    if watcher is not None and watcher.is_alive():
                        continue
                    job = jobs[wall_id]
                    source = choose_source(job)
                    log.info("Start watching %s from %s", job["wallName"], source.split("@")[-1])   # never print a password
                    watchers[wall_id] = StreamWatcher(job, source, args.backend, args.key)
                    watchers[wall_id].start()

            time.sleep(JOB_CHECK_SECONDS)
    except KeyboardInterrupt:
        pass
    finally:
        for watcher in watchers.values():
            watcher.stop()
        log.info("Camera worker stopped")


if __name__ == "__main__":
    main()
