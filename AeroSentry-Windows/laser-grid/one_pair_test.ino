// Step 2: test ONE laser + ONE receiver
const int RX_PIN = 32;

void setup() {
  Serial.begin(115200);
  pinMode(RX_PIN, INPUT_PULLDOWN);
}

void loop() {
  Serial.println(digitalRead(RX_PIN));
  delay(200);
}
