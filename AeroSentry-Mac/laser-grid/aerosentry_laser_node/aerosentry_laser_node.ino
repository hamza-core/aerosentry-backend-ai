// AeroSentry laser grid node (ESP32)
//
// Reads the laser receivers and tells the AeroSentry backend which beams are cut, over Wi-Fi (UDP).
// The backend works out the position (x,y) and shows it live in the web and iOS apps.
//
// WHAT IT SENDS (one short line of text):
//     AEROLASER,grid-1,1011,1111
//               ^id    ^X   ^Y      one character per beam: 1 = light reaches the receiver, 0 = beam CUT
// ...at once when a beam changes, and every 200 ms anyway (so the backend knows the board is alive).
//
// BEAM NUMBERS (seen from above, lasers on the TOP and LEFT edges, receivers opposite):
//     X1..X4 = lasers on the top edge shining down,    numbered from LEFT to right
//     Y1..Y4 = lasers on the left edge shining right,  numbered from TOP to bottom
// The drone's starting corner is chosen in the app (Perimeter > laser grid > Drone starting corner),
// so you never change the numbers here.
//
// BEFORE UPLOADING: fill in the 4 settings below. Board: "ESP32 Dev Module".

#include <WiFi.h>
#include <WiFiUdp.h>

// ======================= SETTINGS =======================
const char* WIFI_NAME     = "YOUR_WIFI_NAME";      // the SAME Wi-Fi as the laptop running the backend (2.4 GHz only!)
const char* WIFI_PASSWORD = "YOUR_WIFI_PASSWORD";
const char* DEVICE_ID     = "grid-1";              // type exactly this as "Device ID" in the app
const char* SERVER_IP     = "";                    // "" = broadcast (finds the server by itself)
                                                   // or the backend laptop's address, e.g. "172.20.10.15",
                                                   // if your Wi-Fi blocks broadcasts
// ========================================================

// Which beams this board reads:
//   READ_X = true, READ_Y = true   -> ONE ESP32 reads all 8 beams (normal setup)
//   two boards: give BOTH the same DEVICE_ID; board A: READ_X only, board B: READ_Y only
const bool READ_X = true;
const bool READ_Y = true;

// Receiver OUT pins (the same as the wiring guide).
const int X_PINS[4] = {32, 33, 25, 26};   // X1, X2, X3, X4
const int Y_PINS[4] = {27, 14, 13, 23};   // Y1, Y2, Y3, Y4
// On a second board that reads only Y, wire Y1..Y4 to 32, 33, 25, 26 and set Y_PINS to {32, 33, 25, 26}.

// Most laser receiver modules give HIGH (1) when the light hits them. If yours gives LOW when lit
// (one_pair_test.ino prints 0 with the laser on), set this to true.
const bool RECEIVER_INVERTED = false;

const uint16_t PORT = 4210;               // the backend listens here (Laser:UdpPort)
const unsigned long STABLE_MS = 20;       // ignore flickers shorter than this (long wires pick up noise)
const unsigned long HEARTBEAT_MS = 200;

WiFiUDP udp;
int stableX[4], stableY[4], rawX[4], rawY[4];        // 1 = light reaches the receiver, 0 = cut
unsigned long changedX[4], changedY[4], lastSend = 0, lastWifiTry = 0;

int readBeam(int pin) {
  int value = digitalRead(pin);
  return RECEIVER_INVERTED ? !value : value;
}

// One group of 4 beams as text: "1011". "-" when this board does not read that direction.
void beamsText(bool enabled, const int* stable, char* out) {
  if (!enabled) { strcpy(out, "-"); return; }
  for (int i = 0; i < 4; i++) out[i] = stable[i] ? '1' : '0';
  out[4] = '\0';
}

void sendState() {
  lastSend = millis();
  if (WiFi.status() != WL_CONNECTED) return;

  char x[6], y[6], message[80];
  beamsText(READ_X, stableX, x);
  beamsText(READ_Y, stableY, y);
  snprintf(message, sizeof(message), "AEROLASER,%s,%s,%s", DEVICE_ID, x, y);

  IPAddress target = WiFi.broadcastIP();
  if (strlen(SERVER_IP) > 0) target.fromString(SERVER_IP);

  udp.beginPacket(target, PORT);
  udp.print(message);
  udp.endPacket();
}

// Watches one group of beams; prints and returns true when a beam changed.
bool update(bool enabled, const int* pins, int* raw, int* stable, unsigned long* changedAt, char name) {
  if (!enabled) return false;
  bool changed = false;
  unsigned long now = millis();
  for (int i = 0; i < 4; i++) {
    int value = readBeam(pins[i]);
    if (value != raw[i]) { raw[i] = value; changedAt[i] = now; }
    if (value != stable[i] && now - changedAt[i] >= STABLE_MS) {
      stable[i] = value;
      changed = true;
      Serial.printf("%c%d %s\n", name, i + 1, value ? "ok" : "CUT");
    }
  }
  return changed;
}

void connectWifi() {
  Serial.printf("Connecting to %s", WIFI_NAME);
  WiFi.mode(WIFI_STA);
  WiFi.setSleep(false);                  // answer faster
  WiFi.begin(WIFI_NAME, WIFI_PASSWORD);
  unsigned long start = millis();
  while (WiFi.status() != WL_CONNECTED && millis() - start < 15000) { delay(300); Serial.print("."); }
  Serial.println();
  if (WiFi.status() == WL_CONNECTED) {
    Serial.print("Connected. My address: ");
    Serial.println(WiFi.localIP());
    Serial.print("Sending to: ");
    Serial.println(strlen(SERVER_IP) > 0 ? SERVER_IP : WiFi.broadcastIP().toString().c_str());
  } else {
    Serial.println("Wi-Fi failed. Check the name/password, and that it is 2.4 GHz. Trying again...");
  }
}

void setup() {
  Serial.begin(115200);
  delay(300);
  for (int i = 0; i < 4; i++) {
    // PULLDOWN: a loose receiver wire reads 0 = "cut", so a broken wire shows up in the app instead of hiding.
    if (READ_X) { pinMode(X_PINS[i], INPUT_PULLDOWN); stableX[i] = rawX[i] = readBeam(X_PINS[i]); changedX[i] = millis(); }
    if (READ_Y) { pinMode(Y_PINS[i], INPUT_PULLDOWN); stableY[i] = rawY[i] = readBeam(Y_PINS[i]); changedY[i] = millis(); }
  }
  connectWifi();
}

void loop() {
  if (WiFi.status() != WL_CONNECTED && millis() - lastWifiTry > 5000) {
    lastWifiTry = millis();
    connectWifi();
  }

  bool changed = update(READ_X, X_PINS, rawX, stableX, changedX, 'X');
  changed = update(READ_Y, Y_PINS, rawY, stableY, changedY, 'Y') || changed;

  if (changed || millis() - lastSend >= HEARTBEAT_MS) sendState();
  delay(1);
}
