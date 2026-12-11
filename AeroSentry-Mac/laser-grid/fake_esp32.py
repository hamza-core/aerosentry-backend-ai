"""
Fake laser ESP32: sends the same UDP messages as the real board, so you can test the backend and the apps
before the lasers are built. Uses only Python's standard library (no pip install).

    python fake_esp32.py                      # grid-1, broadcast, then type beams to cut
    python fake_esp32.py --device grid-1 --to 192.168.0.111

Type which beams are cut (hardware numbers, X1..X4 and Y1..Y4), for example:
    x2 y3        -> X beam 2 and Y beam 3 are cut (someone stands where they cross)
    x2           -> only X beam 2 is cut
    clear        -> every beam is fine again
    quit
"""

import argparse
import socket
import threading
import time

parser = argparse.ArgumentParser()
parser.add_argument("--device", default="grid-1", help="the DEVICE_ID (the same as in the laser grid in the app)")
parser.add_argument("--to", default="255.255.255.255", help="the backend's address, or 255.255.255.255 to broadcast")
parser.add_argument("--port", type=int, default=4210)
parser.add_argument("--beams", type=int, default=4, help="beams per direction")
args = parser.parse_args()

sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
sock.setsockopt(socket.SOL_SOCKET, socket.SO_BROADCAST, 1)

cut_x, cut_y = set(), set()
lock = threading.Lock()


def bits(cut):
    # '1' = the laser reaches the receiver, '0' = cut. Beam 1 is the first character.
    return "".join("0" if (i + 1) in cut else "1" for i in range(args.beams))


def send():
    with lock:
        message = f"AEROLASER,{args.device},{bits(cut_x)},{bits(cut_y)}"
    sock.sendto(message.encode("ascii"), (args.to, args.port))
    return message


def heartbeat():
    # Like the real board: every 200 ms, so the backend knows we are alive.
    while True:
        send()
        time.sleep(0.2)


threading.Thread(target=heartbeat, daemon=True).start()
print(f"Sending as '{args.device}' to {args.to}:{args.port}. Type: x2 y3 | x1 | clear | quit")

while True:
    try:
        line = input("> ").strip().lower()
    except (EOFError, KeyboardInterrupt):
        break
    if line in ("quit", "exit"):
        break
    with lock:
        cut_x.clear()
        cut_y.clear()
        for word in line.split():
            if len(word) >= 2 and word[0] in "xy" and word[1:].isdigit():
                n = int(word[1:])
                if 1 <= n <= args.beams:
                    (cut_x if word[0] == "x" else cut_y).add(n)
    print("sent:", send())
