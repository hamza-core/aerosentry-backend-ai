# AeroSentry laser grid: full setup guide (laser demo)

**What the lasers are for.** The drone has no GPS. It flies THROUGH the laser grid, and every beam it crosses (cuts) is
reported by the lasers. The backend counts those crossings to know which cell the drone is in, and the apps move the drone's
marker, within a fraction of a second. (While you test without a real drone, your hand or an object cutting the beams stands
in for it.) The cameras are a separate part: when a camera sees someone climb a wall section (A1, A2 ...), the backend sends
the drone to the grid cells mapped to that section.

```
 8 lasers ──light──▶ 8 receivers ──wires──▶ ESP32 ──Wi-Fi (UDP 4210)──▶ laptop: backend ──▶ web app + iOS app
```

**The GPU PC isn't needed for this demo.** The laser path doesn't use the AI models. You need:
one laptop running the backend (and SQL Server), one Wi-Fi network (a phone hotspot is fine),
the ESP32 with the lasers, and the apps.

Do the parts in this order. Each part ends with a check. Don't start the next part until the check passes.

| Part | What | Time |
|---|---|---|
| A | Parts list | – |
| B | Build the frame | 1–2 h |
| C | Lasers and power | 30 min |
| D | Test one receiver | 15 min |
| E | Wire all receivers to the ESP32 | 1 h |
| F | Upload the ESP32 code | 15 min |
| G | Network (one Wi-Fi) | 15 min |
| H | Backend on the laptop | 10 min |
| I | Set up the grid in the app | 5 min |
| J | Test with the fake ESP32, then the real one | 15 min |
| K | Demo day checklist | – |

---

## A. Parts list

| Part | How many | Note |
|---|---|---|
| KY-008 laser module (transmitter) | 8 (+2 spare) | 5 V, about 30 mA each |
| Laser receiver module (the sensor that pairs with KY-008) | 8 (+2 spare) | VCC, GND, OUT pins. Runs on 3.3 V |
| ESP32 dev board | 1 (+1 spare) | You have about 10 |
| 5 V 2 A adapter (or phone charger with a cable you can cut) | 1 | Lasers only |
| USB phone charger + USB cable | 1 | ESP32 only |
| 0.75 mm² red/black 2-core cable | enough for 2 edges | Laser power |
| Thin wire (jumper wire or network cable) | 3 wires per receiver | Receiver signal + 3V3 + GND |
| Lever connectors (Wago 221) or a breadboard | about 20 | Joining wires without soldering |
| Female jumper wires | about 30 | To plug onto module pins |
| Black straws / short black tubes | 8 | Shade each receiver from room light |
| Wood strips / PVC pipe / cardboard + hot glue | 4 sides | The frame |
| Multimeter | 1 | Checking 5 V and 3.3 V |

You **don't need** the Arduinos.

---

## B. Build the frame

Make a square frame with **4 sides**. The 4 X beams and 4 Y beams cut the ground into **5 × 5 equal cells**, so
the beams sit 1, 2, 3 and 4 spacings from the drone's corner, and the frame is 5 spacings wide. Pick the size first:

| Demo | Beam spacing | Frame size (inside) | "Square size" in the app |
|---|---|---|---|
| Tabletop model | 15 cm | 75 × 75 cm | 0.15 |
| Floor model | 50 cm | 2.5 × 2.5 m | 0.5 |
| Full size | 3 m | 15 × 15 m | 3 |

For 15 cm spacing, the beams sit at 15, 30, 45 and 60 cm from the corner. The drone always flies in the **middle of a
cell** and knows which cell it is in by **counting the beams it crosses** (it cuts each beam briefly as it passes).

```
              TOP edge:   L1      L2      L3      L4          lasers, shining DOWN    (X beams)
                          │       │       │       │
   LEFT edge:  L5 ────────┼───────┼───────┼───────┼──────▶ R5     RIGHT edge:
   lasers,     L6 ────────┼───────┼───────┼───────┼──────▶ R6     receivers
   shining     L7 ────────┼───────┼───────┼───────┼──────▶ R7     (Y beams)
   RIGHT       L8 ────────┼───────┼───────┼───────┼──────▶ R8
   (Y beams)              ▼       ▼       ▼       ▼
              BOTTOM:     R1      R2      R3      R4   [ESP32]   receivers (X beams); ESP32 in this corner
```

- **Lasers** go on the **top** and **left** sides. **Receivers** go on the **bottom** and **right** sides, exactly opposite.
- Number them as shown: **X1 = the left-most laser on the top**, **Y1 = the top-most laser on the left**.
  Write the names on tape next to each module. The software depends on this order.
- Mount everything at the **same height**, so each beam lands in the middle of its receiver.
- Glue a 2–3 cm black straw in front of each receiver. Then only its own laser reaches it, not room light.

**Check B:** with a ruler, each laser lines up exactly with its receiver on the opposite side.

---

## C. Lasers and power (5 V adapter)

```
 5V adapter (+) ── red ───┬─────────┬─────────┬──── ... (all 8 lasers)
 5V adapter (−) ── black ─┼──┬──────┼──┬──────┼──┬─ ...
                          S  −      S  −      S  −
                         [L1]      [L2]      [L3]
```

- Every laser connects to the **same two wires** (in parallel). **Never** chain them one after another.
- On each module: **S (or +) → red**, **− → black**. The middle pin stays empty.
- Use one lever connector per wire per laser: the incoming wire, the outgoing wire and the short wire to the laser.
- 8 lasers × 30 mA ≈ 0.25 A, so a 2 A adapter is plenty.
- Don't connect this 5 V to the ESP32 or the receivers. The laser side and the receiver side share no wires.

**Check C:** plug in the adapter and all 8 lasers light up. With the multimeter, the farthest laser reads more
than 4.5 V. Aim each dot onto the middle of its receiver.

⚠️ Keep the beams below eye level and never look into a laser.

---

## D. Test ONE receiver first

1. Install the **Arduino IDE**. Go to **Tools → Board → Boards Manager**, search **esp32 by Espressif**, and install it
   (this needs internet once).
2. Connect one receiver: **VCC → 3V3**, **GND → GND**, **OUT → GPIO 32** on the ESP32.
3. Open `~/Downloads/one_pair_test.ino`, choose **Board: ESP32 Dev Module** and the port, and upload.
4. Open **Tools → Serial Monitor** at **115200**.

**Check D:** with the laser on the receiver it prints `1`; when you block it with your hand it prints `0`.
- It prints the opposite (0 when lit): in step F set `RECEIVER_INVERTED = true`.
- It always prints 0: the laser isn't hitting the sensor, or VCC/GND is wrong.
- It flickers: add the black straw.

---

## E. Wire all 8 receivers to the ESP32

The ESP32 sits at the **bottom-right corner**, where the two receiver sides meet.

```
  receiver R1..R8                       ESP32
  ┌──────────┐
  │ VCC ─────┼── 3V3 wire (shared) ───▶ 3V3
  │ GND ─────┼── GND wire (shared) ───▶ GND
  │ OUT ─────┼── its own wire ────────▶ GPIO (table)
  └──────────┘
```

| Receiver | Side | Beam | ESP32 pin |
|---|---|---|---|
| R1 | bottom, left-most | X1 | GPIO 32 |
| R2 | bottom | X2 | GPIO 33 |
| R3 | bottom | X3 | GPIO 25 |
| R4 | bottom, right-most | X4 | GPIO 26 |
| R5 | right, top-most | Y1 | GPIO 27 |
| R6 | right | Y2 | GPIO 14 |
| R7 | right | Y3 | GPIO 13 |
| R8 | right, bottom-most | Y4 | GPIO 23 |

- Run one **3V3 wire** and one **GND wire** along each receiver side. Every receiver's VCC and GND joins them
  (with lever connectors or a breadboard rail).
- Each receiver's **OUT** gets its **own** wire to its GPIO pin.
- **Never 5 V on the receivers.** OUT goes straight into the ESP32, and 5 V can damage it.
- Unplug the ESP32 while you wire.

**Two ESP32s?** Only if a full-size grid's long wires cause flicker: one board on the bottom side (R1–R4) and one
on the right side (R5–R8, on pins 32, 33, 25, 26). See the settings in the code. For a model, one ESP32 is right.

**Check E:** done in step F (the Serial Monitor shows each beam).

---

## F. Upload the ESP32 code

Open `~/laser-grid/aerosentry_laser_node/aerosentry_laser_node.ino` and fill in the settings at the top:

```cpp
const char* WIFI_NAME     = "AeroSentry-Demo";   // the demo Wi-Fi from part G (2.4 GHz!)
const char* WIFI_PASSWORD = "your-password";
const char* DEVICE_ID     = "grid-1";            // you type the same text in the app (part I)
const char* SERVER_IP     = "";                  // leave "" (broadcast). See part G if it doesn't arrive.
```

Choose **Board: ESP32 Dev Module** and upload. Open the Serial Monitor (115200).

**Check F:** you see
```
Connected. My address: 172.20.10.4
Sending to: 172.20.10.15
```
Block each beam in turn and each prints its own name, for example `X3 CUT`, then `X3 ok` when you unblock it.
If the wrong name appears, swap those two OUT wires (or the tape labels), not the code.

---

## G. Network: ONE Wi-Fi for everything

The ESP32, the laptop running the backend, and every phone or laptop showing the apps join **the same Wi-Fi**.
It doesn't need internet.

**Easiest: a phone hotspot.**
- **iPhone:** Settings → Personal Hotspot → turn on **Maximize Compatibility** (that makes it 2.4 GHz, which the ESP32 needs).
- **Android:** Hotspot → Band / AP band → **2.4 GHz**.
- Give it a simple name and password with no special characters, for example `AeroSentry-Demo`.

Rules for any Wi-Fi:
- **2.4 GHz** (the ESP32 can't see 5 GHz).
- A normal password: **not** university Wi-Fi with a login page or username.
- Devices must be allowed to talk to each other.

Find the laptop's address on that Wi-Fi:
- **Mac:** System Settings → Wi-Fi → Details → IP address (or run `ipconfig getifaddr en0` in Terminal).
- **Windows:** `ipconfig` → IPv4 Address under the Wi-Fi adapter.

**If the ESP32 connects but the app stays "offline"** (some networks block broadcasts): put the laptop's address
in `SERVER_IP`, for example `"172.20.10.15"`, and upload again. On a hotspot the address can change when you
reconnect, so check it each time.

**Check G:** the laptop and the ESP32 are on the same Wi-Fi, and the ESP32 says `Connected`.

---

## H. Backend on the laptop

**Mac (your machine):**
1. Start **Docker Desktop**. The `aerosentry-sql` container must be running: `docker start aerosentry-sql`.
2. Start the backend:
   ```
   cd ~/AeroSentry-Verified/02-backend/backend/AeroSentry.Api
   dotnet run
   ```
3. If macOS asks *"Do you want the application to accept incoming network connections?"*, click **Allow**.
   (If the Mac firewall is on, check System Settings → Network → Firewall → Options: the backend must be allowed.)

**Windows laptop:** run the backend the same way, then once, in an **Administrator** Command Prompt:
```
netsh advfirewall firewall add rule name="AeroSentry Laser UDP 4210" dir=in action=allow protocol=UDP localport=4210 profile=any
netsh advfirewall firewall add rule name="AeroSentry API 5078" dir=in action=allow protocol=TCP localport=5078 profile=any
```

**Check H:** the backend console shows
```
Laser listener is waiting for the ESP32 on UDP port 4210
```
With the ESP32 powered and no grid set up yet, it also shows once:
`Laser ESP32 'grid-1' at 172.20.10.4 is not linked to a laser grid.` That proves the messages arrive.

---

## I. Set up the grid in the app

**Web app on the same laptop:** `cd ~/AeroSentry-Verified/04-web-app/web-app && npx vite`, then open http://localhost:5173.
**From another device on the Wi-Fi:** create `web-app/.env.local` with `VITE_API_URL=http://<laptop-address>:5078`,
restart vite, open `http://<laptop-address>:5173`, and add that exact address to `Cors:Origins` in the backend's
`appsettings.json`. Then restart the backend.

1. Sign in as an admin. Open **Perimeter → Add laser grid** (or **Edit** an existing grid).
2. Fill in:
   - **Columns 4, Rows 4**
   - **Square size** = your beam spacing in metres (part B, for example `0.15`)
   - **Device ID** = `grid-1` (exactly the `DEVICE_ID` from the code)
   - **Drone starting corner** = the corner the drone takes off from. That corner becomes **(0,0)**.
     "Top" means the side with the X lasers, "left" means the side with the Y lasers.
3. Save. Open **Laser grid** in the menu.

**iOS app:** Overview → **Laser grid · live**. On a real iPhone, set `AeroSentryServerURL` in Info.plist to
`http://<laptop-address>:5078` and rebuild.

**Check I:** the Laser grid page shows **Lasers online** (green). The console message from part H stops.

---

## J. Test

**1. Without hardware**, to check the apps and the network. On the laptop:
```
cd ~/laser-grid
python3 fake_esp32.py --device grid-1          # (unplug the real ESP32 first, or use another device id)
> x2 y3
```
A red dot appears in the cell within a second. `clear` resets it; `quit` exits.

Automatic check of the web page: `node test_frontend_updates.mjs` (prints PASS/FAIL for 9 steps). It uses its own
"Laser Demo" property and "Demo grid" with device id `grid-1`.

**2. With the real lasers:**

| Do (hand = the drone) | The app must show |
|---|---|
| Block nothing | all beams green; the drone marker at home, cell (0,0) |
| Cut the first X beam (X1) | the beam turns red; the drone marker moves one cell: cell (1,0), "x0 crossed forward" |
| Cut X1 again | the drone is moving BACK: cell (0,0) |
| Cut X1, then X2, then Y1 | cells (1,0), (2,0), (2,1): the marker steps one cell per beam |
| Unplug the ESP32 | "Lasers offline" after about 3 s |

A drone must exist on the grid and be a **Real** drone (Drones page > Add drone > "Real drone"), or no marker follows the beams.
If the drone marker is **mirrored** (it appears on the opposite side), the drone corner in part I is wrong: edit the grid.

---

## K. Demo day checklist

- [ ] Hotspot on, set to 2.4 GHz (iPhone: Maximize Compatibility).
- [ ] Laptop on the hotspot. Note its address (`ipconfig getifaddr en0`).
- [ ] Docker running, then `dotnet run`. The console shows *Laser listener is waiting…*
- [ ] Web app running. Signed in. The Laser grid page is open.
- [ ] Lasers powered, all 8 dots on their receivers.
- [ ] ESP32 powered. The page shows **Lasers online**.
- [ ] Walk through the grid: the dot follows you.
- [ ] Backup plan: if the hardware fails, run `python3 ~/laser-grid/fake_esp32.py` on the Mac. It sends the same messages as the ESP32. (There is no simulate button in the apps any more: only real laser cuts, or this script, move the grid.)

---

## Troubleshooting

| What you see | Cause | Fix |
|---|---|---|
| Serial Monitor: `Wi-Fi failed` | 5 GHz, wrong password, or a login Wi-Fi | Use the 2.4 GHz hotspot; check the name and password |
| App: **Lasers offline**, ESP32 says Connected | Firewall, or broadcasts blocked, or a different Wi-Fi | Allow incoming connections (part H); set `SERVER_IP`; check that both are on the same Wi-Fi |
| Console: `not linked to a laser grid` | Device ID in the app ≠ `DEVICE_ID` | Make them exactly the same |
| One beam always **cut** | Laser not aimed, loose wire, receiver not powered | Re-aim; check 3V3, GND and OUT; test with `one_pair_test.ino` |
| A beam flickers | Room light or a loose connection | Black straw; firm connections; in the code raise `STABLE_MS` to 50 |
| Every beam reversed (cut when free) | The receiver gives LOW when lit | `RECEIVER_INVERTED = true` |
| Wrong beam name in the Serial Monitor | OUT wires swapped | Swap the two OUT wires |
| Dot on the mirrored side | Wrong drone corner | Edit the grid → Drone starting corner |
| Web page can't reach the server from another device | CORS or wrong address | `.env.local` + `Cors:Origins` (part I) |

---

## For teammates (Flutter, React Native): the API

All requests use the normal JWT; ids go in the query string.

| Method | Path | Body | Returns |
|---|---|---|---|
| GET | `/api/v1/laser-grids/live?propertyId=&gridId=` | – | `LaserState` |
| GET | `/api/v1/laser-grids/cuts?propertyId=&gridId=&take=30` | – | `[LaserCut]`, newest first |
| POST/PUT | `/api/v1/laser-grids/create` / `update` | optional `deviceId`, `originCorner` | grid |

On `update`, a missing `deviceId` or `originCorner` keeps the current value; `"deviceId": ""` removes the ESP32.

**SignalR** (hub `/hubs/alerts`, the same connection as alerts): event **`LaserState`** on every change:

```json
{
  "gridId": "…", "propertyId": "…", "gridName": "Demo grid",
  "columns": 4, "rows": 4, "squareSizeMeters": 0.15, "originCorner": "BottomLeft",
  "deviceId": "grid-1", "online": true, "lastSeenUtc": "2026-12-11T10:00:00Z",
  "cutX": [1], "cutY": [1],
  "droneX": 1, "droneY": 0, "droneXMeters": 0.23, "droneYMeters": 0.1,
  "lastMove": "x0 crossed forward: now in column 1",
  "simulated": false, "atUtc": "2026-12-11T10:00:00Z"
}
```

Coordinates count from `originCorner` = (0,0), the drone's home cell, before the first beam. `droneX` / `droneY` are the CELL
the drone is in, counted from the beams it crossed (null = none crossed yet on that axis, still cell 0). Crossing beam k moves it
from cell k to k + 1; the same beam again moves it back to k. Metres = (cell + 0.5) × squareSizeMeters: the middle of the cell,
from the drone's corner.

The ESP32 message (UDP port 4210): `AEROLASER,<deviceId>,<X beams>,<Y beams>`, for example `AEROLASER,grid-1,1011,1101`
(1 = light reaches the receiver, 0 = cut; X1 and Y1 first).


## How the drone's position is counted (crossings)

The backend remembers where the drone is. **Every time a beam goes from clear to cut, the drone crossed it:**

| The drone is in | It crosses beam k | Now in |
|---|---|---|
| cell k or before (near side of the beam) | beam k | cell k + 1 (forward) |
| cell k + 1 or beyond (far side of the beam) | beam k | cell k (back) |

So **the same beam again means the drone is moving backward**. A beam it was not seen to reach is handled by the same rule:
laser 2 cut first (laser 1 missed) -> it jumps to column 2; cutting laser 1 afterwards means it is beyond it, so it came back across it
-> column 0. Two beams cut in the same message are counted in the order they were crossed (low to high going forward, high to low
coming back).

- X and Y are counted separately. Cell 0 is the drone's home, before the first beam. The drone starts at cell (0,0).
- **Holding a beam cut** for seconds is ONE crossing. A flicker (the same beam cut again within 0.4 s,
  `Laser:CrossingDebounceMs`) is the same crossing.
- Beams that are already cut when the ESP32 first connects (or after it was off) are NOT crossings: its first message only sets
  the starting state.
- The web / app page shows "Last move", for example `x0 crossed back: now in column 0`.

## Real drone and simulated drone

- **Real drone** (Drones page > Add drone > tick "Real drone"): only the lasers move its marker. This is what a real drone (or
  your hand, while testing) does: it cuts beams and the backend counts them.
- **Simulated drone** (default): the server flies it by itself, counting the beams it crosses, for demos without hardware.
- A grid can have both; alerts prefer the real one.

## The camera -> drone part (no GPS)

1. Cameras watch the wall. The wall is marked into sections (A1, A2 ...), and each section is **mapped to grid squares**
   (Perimeter > wall > map cells: the section's laser route, in order).
2. When a camera detects someone climbing section A1, the alert is created and **the drone is sent to the first square of A1's
   route**, then to the next squares in order. (Alerts for authorized people do not send the drone.)
3. The drone flies through the laser grid. Each beam it cuts moves its marker; when its cell equals the target it is "Arrived",
   and the next square is sent.
4. Squares are drawn as seen from above (row 0 at the top, column 0 at the left). They are flipped to the drone's own cells using
   the grid's drone starting corner.
5. You can also send a drone to a cell by clicking it on the Drones page, or call it back home.

## 2 x 2 test (4 lasers: 2 across the top, 2 down the left)

- In the app, edit the laser grid: **Columns = 2, Rows = 2**, Device ID `grid-1`, and the drone's starting corner.
- Add a **Real drone** on that grid (Drones page).
- Wire only X1, X2 (GPIO 32, 33) and Y1, Y2 (GPIO 27, 14). The firmware still sends 4 bits per direction, but the backend ignores
  the beams past the grid's size, so the unwired pins X3, X4, Y3, Y4 do nothing.
- 2 beams across make **3 x 3 cells** (0, 1, 2 in each direction).
- Cut **X1** -> cell (1,0). Cut **X1 again** -> back to (0,0). Cut X1 then **X2** -> (2,0). Cut X2 again -> back to (1,0).
- Cut **Y1** as well -> (1,1), and so on. The drone marker steps one cell per beam.
