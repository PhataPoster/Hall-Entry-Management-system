/*
  UartLoopbackTest.ino

  Use this to verify the ESP32 pins you chose can actually TX/RX bytes.

  How to use:
    1) Pick two pins (RX_PIN, TX_PIN).
    2) Wire a jumper: TX_PIN -> RX_PIN (loopback).
    3) Upload and open Serial Monitor @115200.
    4) It will send a pattern and report what it reads.

  If loopback works but fingerprint still doesn't, the issue is sensor wiring/voltage/level-shifting.
*/

#include <Arduino.h>

static const int RX_PIN = 16;
static const int TX_PIN = 17;
static const uint32_t BAUD = 57600;

HardwareSerial TestSerial(2);

void setup() {
  Serial.begin(115200);
  delay(300);

  Serial.println("\nUART loopback test");
  Serial.printf("Using RX=%d TX=%d baud=%lu\n", RX_PIN, TX_PIN, (unsigned long)BAUD);
  Serial.println("Connect a jumper wire: TX_PIN -> RX_PIN");

  TestSerial.begin(BAUD, SERIAL_8N1, RX_PIN, TX_PIN);
  delay(200);

  const char* msg = "HELLO_UART";
  Serial.printf("Sending: %s\n", msg);
  TestSerial.print(msg);
  TestSerial.flush();

  delay(200);

  String got = "";
  while (TestSerial.available()) {
    got += (char)TestSerial.read();
  }

  Serial.printf("Received: %s\n", got.c_str());
  if (got == msg) {
    Serial.println("PASS: loopback OK");
  } else {
    Serial.println("FAIL: loopback did not match");
  }
}

void loop() {
  delay(1000);
}
