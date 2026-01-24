/*
  FingerprintSensorTest.ino

  Minimal ESP32 test sketch to verify UART fingerprint sensor wiring/baud.

  Libraries:
    - Adafruit Fingerprint Sensor Library

  Wiring (typical R307/AS608 style UART module):
    Sensor TX -> ESP32 GPIO16 (RX2)
    Sensor RX -> ESP32 GPIO17 (TX2)
    Sensor GND -> ESP32 GND (common ground, also share with servo PSU)
    Sensor VCC -> 5V (VIN/5V) OR 3.3V depending on your module spec

  IMPORTANT:
    If the sensor TX is 5V TTL, protect ESP32 RX with a level shifter or divider.
*/

#include <Arduino.h>
#include <Adafruit_Fingerprint.h>

// IMPORTANT:
// Some ESP32 boards/modules do not expose GPIO16/17 (or they are used internally).
// This test tries several safe pin pairs. Choose one that works and use it in your main firmware.
//
// Wiring reminder:
//   Sensor TX -> ESP32 RX
//   Sensor RX -> ESP32 TX

HardwareSerial FingerSerial(2);
Adafruit_Fingerprint finger(&FingerSerial);

static bool tryBaudPins(uint32_t baud, int rxPin, int txPin) {
  Serial.printf("  Trying baud %lu on RX=%d TX=%d ...\n", (unsigned long)baud, rxPin, txPin);
  FingerSerial.begin(baud, SERIAL_8N1, rxPin, txPin);
  finger.begin(baud);

  if (finger.verifyPassword()) {
    Serial.printf("  OK: sensor responded (baud %lu, RX=%d TX=%d)\n", (unsigned long)baud, rxPin, txPin);
    finger.getParameters();
    Serial.printf("  Status=0x%02X  SysID=0x%02X  Capacity=%u  Security=%u  Address=0x%08lX\n",
                  finger.status_reg, finger.system_id, finger.capacity, finger.security_level, (unsigned long)finger.device_addr);
    return true;
  }

  Serial.println("  No response / verifyPassword failed");
  return false;
}

static bool tryPins(int rxPin, int txPin) {
  const uint32_t bauds[] = { 57600, 115200, 9600 };
  for (auto b : bauds) {
    if (tryBaudPins(b, rxPin, txPin)) return true;
    delay(250);
  }
  return false;
}

void setup() {
  Serial.begin(115200);
  delay(300);

  Serial.println("\nFingerprint sensor UART test");

  // Candidate pin pairs (RX, TX):
  //  - 16/17 is common for UART2 on many devkits
  //  - 32/33 are often free and safe
  //  - 4/5 are often free (avoid GPIO0/2/15 strap pins)
  const int candidates[][2] = {
    {16, 17},
    {32, 33},
    {4, 5}
  };

  bool ok = false;
  for (auto &pair : candidates) {
    int rxPin = pair[0];
    int txPin = pair[1];
    Serial.printf("\nTesting pins RX=%d TX=%d\n", rxPin, txPin);
    if (tryPins(rxPin, txPin)) {
      ok = true;
      Serial.printf("\nSUCCESS: Use RX=%d TX=%d in your main firmware.\n", rxPin, txPin);
      break;
    }
  }

  if (!ok) {
    Serial.println("FAIL: Sensor not detected.");
    Serial.println("Check: VCC/GND, TX/RX swap, correct voltage (often 5V), level shifting, common ground.");
    Serial.println("Also: try a different ESP32 RX/TX pin pair (some boards can't use GPIO16/17).\n");
  } else {
    Serial.println("SUCCESS: Sensor detected.");
    Serial.println("Next: type 'enroll <id>' in your main firmware, or use Adafruit examples.");
  }
}

void loop() {
  // Nothing. Open Serial Monitor to see result.
  delay(1000);
}
