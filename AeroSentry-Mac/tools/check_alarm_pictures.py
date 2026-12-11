"""
Checks your real alarm pictures against the "real person" rule (Detection section in appsettings.json).

For each stored alert it downloads the alarm picture (through the backend API), asks the wall model service
which people it finds in it (box + 17 body joints), and prints whether each box looks like a REAL PERSON
or only a hand / an arm. Nothing is changed: it only reads.

Run on the GPU PC (in aero_env), with the backend and the model service running:
    python check_alarm_pictures.py --email you@example.com --password YourPassword
    python check_alarm_pictures.py --email ... --password ... --api http://localhost:5078 --ml http://localhost:8011 --count 30
Pictures are also saved in the folder alarm_pictures\\ so you can look at them.
"""

import argparse
import json
import os

import requests

parser = argparse.ArgumentParser()
parser.add_argument("--email", required=True)
parser.add_argument("--password", required=True)
parser.add_argument("--api", default="http://localhost:5078")
parser.add_argument("--ml", default="http://localhost:8011")
parser.add_argument("--count", type=int, default=30, help="how many of the newest alerts")
# the same values as the backend's "Detection" settings
parser.add_argument("--min-person-confidence", type=float, default=0.25)
parser.add_argument("--min-joint-confidence", type=float, default=0.5)
parser.add_argument("--min-visible-joints", type=int, default=7)
args = parser.parse_args()

JOINTS = ["nose", "eyeL", "eyeR", "earL", "earR", "shoulderL", "shoulderR", "elbowL", "elbowR",
          "wristL", "wristR", "hipL", "hipR", "kneeL", "kneeR", "ankleL", "ankleR"]


def looks_like_real_person(person):
    """The same rule as DetectionService.LooksLikeRealPerson in the backend."""
    visible = []
    for index, joint in enumerate(person["keypoints"]):
        if joint[2] >= args.min_joint_confidence:
            visible.append(index)
    head = any(i <= 4 for i in visible)
    shoulder = 5 in visible or 6 in visible
    if person["confidence"] < args.min_person_confidence:
        return False, visible, "person score too low"
    if not head and not shoulder:
        return False, visible, "no head and no shoulder"
    if len(visible) < args.min_visible_joints:
        return False, visible, "too few clear joints"
    return True, visible, "real person"


login = requests.post(args.api + "/api/v1/auth/login", json={"email": args.email, "password": args.password})
login.raise_for_status()
token = login.json().get("token") or login.json().get("accessToken")
headers = {"Authorization": "Bearer " + token}

alerts = requests.get(args.api + "/api/v1/alerts/list", params={"page": 1, "pageSize": args.count}, headers=headers).json()["items"]
os.makedirs("alarm_pictures", exist_ok=True)

# Any wall lines will do: only the people (boxes and joints) are read, not the alarm.
bounds = {"wall_top_points": [{"x": 0, "y": 0.4}, {"x": 1, "y": 0.4}],
          "wall_bottom_points": [{"x": 0, "y": 0.6}, {"x": 1, "y": 0.6}], "frame_width": 1, "frame_height": 1}

blocked = 0
for alert in alerts:
    picture = requests.get(args.api + "/api/v1/alerts/get-snapshot", params={"alertId": alert["id"]}, headers=headers)
    if picture.status_code != 200:
        continue
    name = os.path.join("alarm_pictures", alert["incidentCode"] + ".jpg")
    with open(name, "wb") as f:
        f.write(picture.content)

    session = requests.post(args.ml + "/api/live/start", data={"boundaries": json.dumps(bounds), "threshold": 0.5}).json()["session_id"]
    answer = requests.post(args.ml + "/api/live/frame", data={"session_id": session, "frame_index": 0},
                           files={"frame": ("f.jpg", picture.content, "image/jpeg")}).json()
    requests.post(args.ml + "/api/live/stop", data={"session_id": session})

    any_real = False
    lines = []
    for person in answer.get("people", []):
        real, visible, why = looks_like_real_person(person)
        any_real = any_real or real
        lines.append("    box %d%%  %-7s %s  (clear joints: %s)" % (
            round(person["confidence"] * 100), "PERSON" if real else "IGNORED", why,
            ", ".join(JOINTS[i] for i in visible) or "none"))
    if not any_real:
        blocked += 1
    print("%s  %s  %s" % (alert["incidentCode"], alert["wallName"],
                          "real person in picture" if any_real else "NO real person -> this alert would be blocked"))
    for line in lines:
        print(line)

print("\n%d of %d alarm pictures have no real person in them (only a hand / arm / nothing)." % (blocked, len(alerts)))
print("Note: the backend looks at the last ~2 seconds, not only this picture, so a climber hidden by the wall")
print("in the alarm picture is still alerted if he was seen a moment before.")
