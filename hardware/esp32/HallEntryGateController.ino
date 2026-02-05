
/*
	HallEntryGateController.ino (Servo Barrier Version - SG90)

	ESP32 firmware to:
	- read fingerprint matches from a UART fingerprint sensor (R307/AS608 class)
	- call an ASP.NET server over WiFi (HTTP JSON)
	- drive a servo boom barrier (gate open/close)
	- poll server for manual commands (unlock/lock/auto_off/auto_on)

	Libraries (Arduino IDE / PlatformIO):
	- Adafruit Fingerprint Sensor Library
	- ArduinoJson
	- ESP32Servo
*/

#include <WiFi.h>
#include <HTTPClient.h>
#include <ArduinoJson.h>
#include <Adafruit_Fingerprint.h>
#include <ESP32Servo.h>
#include <esp_system.h>

// -------------------- CONFIG --------------------
static const char* WIFI_SSID = "Moto";
static const char* WIFI_PASS = "09876543210";

// Your ASP.NET server base URL (same machine as your MVC app). Example:
//   http://192.168.1.50:5002
static const char* SERVER_BASE_URL = "http://10.211.81.131:5002";

// Must match ASP.NET setting: DeviceApi:ApiKey
// Send it on every request as: X-Api-Key: <key>
static const char* DEVICE_API_KEY = "ashikur30607525";

static const char* VERIFY_PATH = "/api/device/verify";
static const char* CMD_NEXT_PATH = "/api/device/command/next"; // GET ?deviceId=GATE-01
static const char* CMD_ACK_PATH  = "/api/device/command/ack";  // POST {deviceId, commandId, result, details}

static const char* DEVICE_ID = "GATE-01";
static const char* GATE_NAME = "Main Gate";
// Default direction for this device. You can override at runtime using DIR_PIN.
// Use "auto" to let the server decide entry vs exit per user (based on last logs).
static const char* DEFAULT_DIRECTION = "auto";

// Fingerprint sensor UART pins (ESP32 UART2 defaults)
static const int FP_RX = 16; // ESP32 RX2 <- sensor TX
static const int FP_TX = 17; // ESP32 TX2 -> sensor RX
static const uint32_t FP_BAUD = 57600;

// Entry/Exit selector pin (optional)
// Wiring:
// - Leave unconnected => entry (pull-up)
// - Connect to GND => exit
static const int DIR_PIN = 25;

// Servo control (SG90)
static const int SERVO_PIN = 26;
static const int SERVO_CLOSED_DEG = 10; // avoid hard stop
static const int SERVO_OPEN_DEG = 80;   // tune for your arm
static const uint32_t OPEN_MS = 2500;

// Optional indicators
static const int LED_OK = 2;
static const int LED_ERR = 4;

static bool AUTO_MODE = true;
static const uint32_t CMD_POLL_MS = 800;
static uint32_t lastCmdPoll = 0;

static bool fpReady = false;
static uint32_t lastFpErrMs = 0;
static uint32_t lastFpNoMatchMs = 0;

// -------------------- FINGERPRINT SETUP --------------------
HardwareSerial FingerSerial(2);
Adafruit_Fingerprint finger = Adafruit_Fingerprint(&FingerSerial);

// -------------------- SERVO SETUP --------------------
Servo gateServo;

static void printResetReason() {
	esp_reset_reason_t r = esp_reset_reason();
	Serial.print("Reset reason: ");
	switch (r) {
		case ESP_RST_POWERON: Serial.println("POWERON"); break;
		case ESP_RST_EXT: Serial.println("EXT"); break;
		case ESP_RST_SW: Serial.println("SW"); break;
		case ESP_RST_PANIC: Serial.println("PANIC"); break;
		case ESP_RST_INT_WDT: Serial.println("INT_WDT"); break;
		case ESP_RST_TASK_WDT: Serial.println("TASK_WDT"); break;
		case ESP_RST_WDT: Serial.println("WDT"); break;
		case ESP_RST_DEEPSLEEP: Serial.println("DEEPSLEEP"); break;
		case ESP_RST_BROWNOUT: Serial.println("BROWNOUT"); break;
		case ESP_RST_SDIO: Serial.println("SDIO"); break;
		default: Serial.printf("%d\n", (int)r); break;
	}
}

static void blink(int pin, int times, int onMs = 80, int offMs = 80) {
	for (int i = 0; i < times; i++) {
		digitalWrite(pin, HIGH);
		delay(onMs);
		digitalWrite(pin, LOW);
		delay(offMs);
	}
}

static void gateClose() {
	gateServo.write(SERVO_CLOSED_DEG);
}

static void gateOpenFor(uint32_t openMs) {
	gateServo.write(SERVO_OPEN_DEG);
	delay(openMs);
	gateServo.write(SERVO_CLOSED_DEG);
}

static bool waitForImage(uint32_t timeoutMs, uint8_t& lastCodeOut) {
	uint32_t start = millis();
	while (millis() - start < timeoutMs) {
		uint8_t p = finger.getImage();
		lastCodeOut = p;
		if (p == FINGERPRINT_OK) return true;
		if (p == FINGERPRINT_NOFINGER) {
			delay(80);
			continue;
		}
		// Other error
		delay(180);
	}
	return false;
}

static bool waitForNoFinger(uint32_t timeoutMs) {
	uint32_t start = millis();
	while (millis() - start < timeoutMs) {
		uint8_t p = finger.getImage();
		if (p == FINGERPRINT_NOFINGER) return true;
		delay(80);
	}
	return false;
}

static bool enrollFinger(uint16_t id, String& failReason) {
	failReason = "";
	if (!fpReady) {
		failReason = "sensor not ready";
		return false;
	}
	if (id <= 0) {
		failReason = "invalid id";
		return false;
	}

	Serial.printf("ENROLL: id=%u\n", (unsigned)id);

	uint8_t p = 0;
	Serial.println("ENROLL: place finger...");
	if (!waitForImage(20000, p)) {
		failReason = "timeout waiting finger";
		return false;
	}

	p = finger.image2Tz(1);
	if (p != FINGERPRINT_OK) {
		failReason = "image2Tz(1) failed";
		return false;
	}

	Serial.println("ENROLL: remove finger...");
	if (!waitForNoFinger(12000)) {
		failReason = "timeout waiting remove";
		return false;
	}

	Serial.println("ENROLL: place SAME finger again...");
	if (!waitForImage(20000, p)) {
		failReason = "timeout waiting second scan";
		return false;
	}

	p = finger.image2Tz(2);
	if (p != FINGERPRINT_OK) {
		failReason = "image2Tz(2) failed";
		return false;
	}

	p = finger.createModel();
	if (p != FINGERPRINT_OK) {
		failReason = "createModel failed";
		return false;
	}

	p = finger.storeModel(id);
	if (p != FINGERPRINT_OK) {
		failReason = "storeModel failed";
		return false;
	}

	Serial.println("ENROLL: OK");
	blink(LED_OK, 2, 120, 120);
	return true;
}

static String joinUrl(const char* base, const char* path) {
	String u(base);
	if (u.endsWith("/")) u.remove(u.length() - 1);
	if (path[0] != '/') u += '/';
	u += path;
	return u;
}

static bool httpPostJson(const String& url, const JsonDocument& doc, JsonDocument& responseDoc, int& httpCodeOut) {
	HTTPClient http;
	http.begin(url);
	http.addHeader("Content-Type", "application/json");
	http.addHeader("X-Api-Key", DEVICE_API_KEY);

	String payload;
	serializeJson(doc, payload);
	int code = http.POST(payload);
	httpCodeOut = code;

	if (code <= 0) {
		http.end();
		return false;
	}

	String body = http.getString();
	http.end();

	if (body.length() == 0) return true;
	DeserializationError err = deserializeJson(responseDoc, body);
	return !err;
}

static bool httpGetJson(const String& url, JsonDocument& responseDoc, int& httpCodeOut) {
	HTTPClient http;
	http.begin(url);
	http.addHeader("X-Api-Key", DEVICE_API_KEY);
	int code = http.GET();
	httpCodeOut = code;
	if (code <= 0) {
		http.end();
		return false;
	}
	String body = http.getString();
	http.end();
	if (body.length() == 0) return true;
	DeserializationError err = deserializeJson(responseDoc, body);
	return !err;
}

static int readFingerMatch(uint16_t& confidenceOut) {
	confidenceOut = 0;
	uint8_t p = finger.getImage();
	if (p != FINGERPRINT_OK) return -1;
	p = finger.image2Tz();
	if (p != FINGERPRINT_OK) return -1;
	p = finger.fingerSearch();
	if (p != FINGERPRINT_OK) return -1;
	confidenceOut = finger.confidence;
	return finger.fingerID;
}

static void handleSerialCommands() {
	if (!Serial.available()) return;
	String cmd = Serial.readStringUntil('\n');
	cmd.trim();
	if (cmd.length() == 0) return;

	if (cmd.equalsIgnoreCase("fpstatus")) {
		Serial.printf("FP ready: %s\n", fpReady ? "YES" : "NO");
		Serial.printf("Direction: %s (GPIO%d=%s)\n", currentDirection(), DIR_PIN, digitalRead(DIR_PIN) == LOW ? "LOW" : "HIGH");
		Serial.printf("WiFi: %s\n", WiFi.status() == WL_CONNECTED ? "CONNECTED" : "DISCONNECTED");
		if (WiFi.status() == WL_CONNECTED) {
			Serial.print("IP: ");
			Serial.println(WiFi.localIP());
		}
		return;
	}

	if (cmd.equalsIgnoreCase("fpinit")) {
		fpReady = tryInitFingerprint();
		Serial.printf("FP init => %s\n", fpReady ? "OK" : "FAIL");
		return;
	}

	if (cmd.equalsIgnoreCase("empty")) {
		finger.emptyDatabase();
		Serial.println("OK: database cleared");
		return;
	}

	if (cmd.startsWith("delete ")) {
		int id = cmd.substring(7).toInt();
		uint8_t r = finger.deleteModel((uint16_t)id);
		Serial.printf("delete %d => %s\n", id, (r == FINGERPRINT_OK ? "OK" : "FAIL"));
		return;
	}

	if (cmd.startsWith("servo ")) {
		int deg = cmd.substring(6).toInt();
		if (deg < 0) deg = 0;
		if (deg > 180) deg = 180;
		gateServo.write(deg);
		Serial.printf("SERVO => %d\n", deg);
		return;
	}

	if (cmd.startsWith("enroll ")) {
		int id = cmd.substring(7).toInt();
		Serial.printf("Enroll start: id=%d\n", id);

		int p = -1;
		Serial.println("Place finger...");
		while (p != FINGERPRINT_OK) {
			p = finger.getImage();
			if (p == FINGERPRINT_NOFINGER) {
				delay(80);
				continue;
			}
			if (p != FINGERPRINT_OK) {
				Serial.println("Image failed, try again");
				delay(300);
			}
		}

		p = finger.image2Tz(1);
		if (p != FINGERPRINT_OK) {
			Serial.println("image2Tz(1) failed");
			return;
		}

		Serial.println("Remove finger...");
		while (finger.getImage() != FINGERPRINT_NOFINGER) {
			delay(80);
		}

		Serial.println("Place SAME finger again...");
		p = -1;
		while (p != FINGERPRINT_OK) {
			p = finger.getImage();
			if (p == FINGERPRINT_NOFINGER) {
				delay(80);
				continue;
			}
			if (p != FINGERPRINT_OK) {
				Serial.println("Image failed, try again");
				delay(300);
			}
		}

		p = finger.image2Tz(2);
		if (p != FINGERPRINT_OK) {
			Serial.println("image2Tz(2) failed");
			return;
		}

		p = finger.createModel();
		if (p != FINGERPRINT_OK) {
			Serial.println("createModel failed (did you use same finger?)");
			return;
		}

		p = finger.storeModel((uint16_t)id);
		Serial.println(p == FINGERPRINT_OK ? "Enroll OK" : "Enroll FAIL");
		return;
	}

	Serial.println("Unknown cmd. Use: enroll <id> | delete <id> | empty | servo <deg>");
}

static void ensureWiFi() {
	if (WiFi.status() == WL_CONNECTED) return;
	Serial.println("WiFi reconnecting...");
	WiFi.disconnect(true);
	delay(200);
	WiFi.begin(WIFI_SSID, WIFI_PASS);
	uint32_t start = millis();
	while (WiFi.status() != WL_CONNECTED && millis() - start < 15000) {
		delay(300);
		Serial.print(".");
	}
	Serial.println();
	if (WiFi.status() == WL_CONNECTED) {
		Serial.print("WiFi OK. IP=");
		Serial.println(WiFi.localIP());
	} else {
		Serial.println("WiFi still not connected.");
	}
}

static const char* currentDirection() {
	// LOW => exit, HIGH => entry (pull-up)
	return digitalRead(DIR_PIN) == LOW ? "exit" : DEFAULT_DIRECTION;
}

static void logFpErrorThrottled(const char* where, uint8_t code) {
	if (millis() - lastFpErrMs < 1500) return;
	lastFpErrMs = millis();
	Serial.printf("FP %s error: %u\n", where, (unsigned)code);
}

static bool tryInitFingerprint() {
	const uint32_t baudList[] = { FP_BAUD, 115200, 9600 };

	for (auto baud : baudList) {
		Serial.printf("Fingerprint init: trying baud %lu ...\n", (unsigned long)baud);
		FingerSerial.begin(baud, SERIAL_8N1, FP_RX, FP_TX);
		finger.begin(baud);
		if (finger.verifyPassword()) {
			Serial.printf("Fingerprint sensor OK (baud %lu)\n", (unsigned long)baud);
			blink(LED_OK, 2);
			return true;
		}
		delay(250);
	}

	Serial.println("Fingerprint sensor NOT found. Check VCC/GND, TX/RX swap, and baud rate.");
	blink(LED_ERR, 5);
	return false;
}

void setup() {
	pinMode(LED_OK, OUTPUT);
	pinMode(LED_ERR, OUTPUT);
	digitalWrite(LED_OK, LOW);
	digitalWrite(LED_ERR, LOW);

	pinMode(DIR_PIN, INPUT_PULLUP);

	Serial.begin(115200);
	delay(200);
	printResetReason();

	gateServo.setPeriodHertz(50);
	gateServo.attach(SERVO_PIN, 500, 2400);
	gateClose();

	WiFi.mode(WIFI_STA);
	WiFi.begin(WIFI_SSID, WIFI_PASS);
	Serial.print("WiFi connecting");
	while (WiFi.status() != WL_CONNECTED) {
		delay(300);
		Serial.print(".");
	}
	Serial.println();
	Serial.print("WiFi OK. IP=");
	Serial.println(WiFi.localIP());

	fpReady = tryInitFingerprint();
}

void loop() {
	handleSerialCommands();
	ensureWiFi();

	// ---- Manual commands: poll server ----
	if (millis() - lastCmdPoll >= CMD_POLL_MS) {
		lastCmdPoll = millis();
		StaticJsonDocument<512> cmdResp;
		int cmdHttp = 0;
		String cmdUrl = joinUrl(SERVER_BASE_URL, CMD_NEXT_PATH);
		cmdUrl += "?deviceId=";
		cmdUrl += DEVICE_ID;

		bool cmdParsed = httpGetJson(cmdUrl, cmdResp, cmdHttp);
		if (cmdHttp == 401) {
			Serial.println("CMD poll unauthorized (check X-Api-Key matches appsettings)");
		} else if (cmdHttp <= 0) {
			Serial.println("CMD poll failed (no HTTP response)");
		}
		if (cmdHttp >= 200 && cmdHttp < 300 && cmdParsed && cmdResp.containsKey("hasCommand") && cmdResp["hasCommand"].as<bool>()) {
			int commandId = cmdResp["commandId"].as<int>();
			const char* command = cmdResp["command"].as<const char*>();
			int seconds = cmdResp.containsKey("seconds") ? cmdResp["seconds"].as<int>() : 0;
			int enrollId = cmdResp.containsKey("fingerId") ? cmdResp["fingerId"].as<int>() : 0;

			Serial.printf("CMD recv id=%d cmd=%s sec=%d fid=%d\n", commandId, (command ? command : "(null)"), seconds, enrollId);

			bool ok = true;
			String note = "";

			if (command && String(command) == "unlock") {
				uint32_t openMs = (seconds > 0 ? (uint32_t)seconds * 1000UL : OPEN_MS);
				gateOpenFor(openMs);
				note = "unlock executed";
			} else if (command && String(command) == "lock") {
				gateClose();
				note = "lock executed";
			} else if (command && String(command) == "auto_off") {
				AUTO_MODE = false;
				note = "auto mode disabled";
			} else if (command && String(command) == "auto_on") {
				AUTO_MODE = true;
				note = "auto mode enabled";
			} else if (command && String(command) == "enroll") {
				if (enrollId <= 0) {
					ok = false;
					note = "missing fingerId";
				} else {
					String fail;
					ok = enrollFinger((uint16_t)enrollId, fail);
					note = ok ? (String("enroll ok id=") + enrollId) : (String("enroll fail: ") + fail);
				}
			} else {
				ok = false;
				note = "unknown command";
			}

			StaticJsonDocument<256> ack;
			ack["deviceId"] = DEVICE_ID;
			ack["commandId"] = commandId;
			ack["result"] = ok ? "done" : "fail";
			ack["details"] = note;

			StaticJsonDocument<256> ackResp;
			int ackHttp = 0;
			String ackUrl = joinUrl(SERVER_BASE_URL, CMD_ACK_PATH);
			httpPostJson(ackUrl, ack, ackResp, ackHttp);
			Serial.printf("CMD ack http=%d result=%s\n", ackHttp, ok ? "done" : "fail");
		}
	}

	// Poll for fingerprint match
	if (!fpReady) {
		delay(200);
		return;
	}

	uint16_t conf = 0;
	uint8_t img = finger.getImage();
	if (img != FINGERPRINT_OK) {
		if (img != FINGERPRINT_NOFINGER) {
			logFpErrorThrottled("getImage", img);
		}
		delay(80);
		return;
	}
	uint8_t tz = finger.image2Tz();
	if (tz != FINGERPRINT_OK) {
		logFpErrorThrottled("image2Tz", tz);
		delay(120);
		return;
	}
	uint8_t srch = finger.fingerSearch();
	if (srch != FINGERPRINT_OK) {
		// No match is normal; don't spam logs.
		if (srch == FINGERPRINT_NOTFOUND) {
			if (millis() - lastFpNoMatchMs > 1500) {
				lastFpNoMatchMs = millis();
				Serial.println("FP: no match (not enrolled in sensor, or different finger)");
			}
		} else {
			logFpErrorThrottled("fingerSearch", srch);
		}
		delay(120);
		return;
	}

	conf = finger.confidence;
	int id = finger.fingerID;
	if (id < 0) {
		delay(80);
		return;
	}

	if (!AUTO_MODE) {
		Serial.println("AUTO_MODE is OFF. Ignoring fingerprint match.");
		while (finger.getImage() != FINGERPRINT_NOFINGER) {
			delay(80);
		}
		delay(200);
		return;
	}

	StaticJsonDocument<256> req;
	req["deviceId"] = DEVICE_ID;
	req["fingerId"] = id;
	req["confidence"] = conf;
	req["gateName"] = GATE_NAME;
	req["direction"] = currentDirection();

	StaticJsonDocument<512> resp;
	int httpCode = 0;
	String url = joinUrl(SERVER_BASE_URL, VERIFY_PATH);
	bool parsed = httpPostJson(url, req, resp, httpCode);

	bool allow = false;
	if (httpCode >= 200 && httpCode < 300) {
		if (parsed && resp.containsKey("allow")) {
			allow = resp["allow"].as<bool>();
		}
	} else if (httpCode == 401) {
		Serial.println("VERIFY unauthorized (check X-Api-Key matches appsettings)");
	}

	if (allow) {
		Serial.printf("ALLOW id=%d conf=%u http=%d\n", id, conf, httpCode);
		blink(LED_OK, 1, 100, 80);
		Serial.println("Gate opening...");
		gateOpenFor(OPEN_MS);
		Serial.println("Gate closed.");
	} else {
		Serial.printf("DENY  id=%d conf=%u http=%d\n", id, conf, httpCode);
		blink(LED_ERR, 2, 120, 120);
	}

	while (finger.getImage() != FINGERPRINT_NOFINGER) {
		delay(80);
	}
	delay(200);
}
