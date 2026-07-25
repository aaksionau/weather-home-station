// ESP32 + SCD40 weather station firmware.
//
// Reads CO2/temperature/humidity from an SCD40 over I2C and POSTs each
// reading as JSON to WeatherGateway.API's /api/weather-readings endpoint.
// The SCD40 has no barometric sensor, so Pressure is always sent as 0 —
// WeatherReading still requires the field today. Co2 is included in the
// payload for forward-compatibility; WeatherGateway.API currently ignores
// unknown JSON properties, so it won't be persisted until the backend
// contract is extended to store it.
//
// Libraries required (install via Arduino Library Manager):
//   - "Sensirion I2C SCD4x" (by Sensirion)
//   - "ArduinoJson" (by Benoit Blanchon)
// Board support: install "esp32 by Espressif Systems" via Boards Manager.
//
// Wiring (I2C, default ESP32 pins):
//   SCD40 VCC  -> 3V3
//   SCD40 GND  -> GND
//   SCD40 SCL  -> GPIO 22
//   SCD40 SDA  -> GPIO 21
//   SCD40 addr -> 0x62 (fixed, not configurable)

#include <WiFi.h>
#include <HTTPClient.h>
#include <Wire.h>
#include <SensirionI2cScd4x.h>
#include <ArduinoJson.h>

// ---- Configuration -------------------------------------------------------

const char* WIFI_SSID     = "ssid";
const char* WIFI_PASSWORD = "password";

// WeatherGateway.API ingestion endpoint. Update the host/port if the
// gateway moves; the path must stay /api/weather-readings.
const char* API_URL = "http://192.168.1.240:30135/api/weather-readings";

// Must start with "inside_" or "outside_" — WeatherGateway.API rejects
// anything else (see StationLocationParser on the backend).
const char* STATION_ID = "inside_02";

const unsigned long READ_INTERVAL_MS = 60UL * 1000UL; // send a reading every 60s

// How long to wait for the SCD40 to report fresh data before giving up on
// a read cycle. The sensor's own periodic-measurement cadence is 5s.
const unsigned long MEASUREMENT_TIMEOUT_MS = 6000UL;

// ---------------------------------------------------------------------------

SensirionI2cScd4x scd4x;
bool scd4xReady = false;

void connectWifi() {
  Serial.printf("Connecting to WiFi '%s'...\n", WIFI_SSID);
  WiFi.mode(WIFI_STA);
  WiFi.begin(WIFI_SSID, WIFI_PASSWORD);

  while (WiFi.status() != WL_CONNECTED) {
    delay(500);
    Serial.print(".");
  }

  Serial.printf("\nWiFi connected, IP address: %s\n", WiFi.localIP().toString().c_str());
}

void ensureWifiConnected() {
  if (WiFi.status() == WL_CONNECTED) {
    return;
  }
  Serial.println("WiFi disconnected, reconnecting...");
  connectWifi();
}

bool readScd4xMeasurement(uint16_t &co2Ppm, float &temperatureC, float &humidityPct) {
  char errorMessage[256];
  unsigned long start = millis();
  bool dataReady = false;

  while (millis() - start < MEASUREMENT_TIMEOUT_MS) {
    uint16_t error = scd4x.getDataReadyStatus(dataReady);
    if (error) {
      errorToString(error, errorMessage, sizeof(errorMessage));
      Serial.printf("getDataReadyStatus failed: %s\n", errorMessage);
      return false;
    }
    if (dataReady) {
      break;
    }
    delay(100);
  }

  if (!dataReady) {
    Serial.println("Timed out waiting for SCD40 data.");
    return false;
  }

  uint16_t error = scd4x.readMeasurement(co2Ppm, temperatureC, humidityPct);
  if (error) {
    errorToString(error, errorMessage, sizeof(errorMessage));
    Serial.printf("readMeasurement failed: %s\n", errorMessage);
    return false;
  }

  return true;
}

void sendReading(uint16_t co2Ppm, float temperatureC, float humidityPct) {
  HTTPClient http;
  http.begin(API_URL);
  http.addHeader("Content-Type", "application/json");

  // SCD40 reports Celsius; WeatherGateway.API expects Fahrenheit.
  float temperatureF = temperatureC * 9.0F / 5.0F + 32.0F;

  JsonDocument doc;
  doc["StationId"] = STATION_ID;
  doc["Temperature"] = temperatureF;
  doc["Humidity"] = humidityPct;
  doc["Pressure"] = 0;
  doc["Co2"] = co2Ppm;
  // WeatherGateway.API expects an ISO-8601 timestamp with offset
  // (DateTimeOffset), sourced from NTP (see configTime in setup()).
  time_t now;
  time(&now);
  struct tm timeinfo;
  gmtime_r(&now, &timeinfo);
  char isoTimestamp[32];
  strftime(isoTimestamp, sizeof(isoTimestamp), "%Y-%m-%dT%H:%M:%S+00:00", &timeinfo);
  doc["Timestamp"] = isoTimestamp;

  String payload;
  serializeJson(doc, payload);

  Serial.printf("POST %s -> %s\n", API_URL, payload.c_str());
  int statusCode = http.POST(payload);

  if (statusCode > 0) {
    Serial.printf("Response: %d %s\n", statusCode, http.getString().c_str());
  } else {
    Serial.printf("HTTP request failed: %s\n", http.errorToString(statusCode).c_str());
  }

  http.end();
}

void setup() {
  Serial.begin(115200);
  delay(1000);

  Wire.begin();
  scd4x.begin(Wire, SCD41_I2C_ADDR_62);

  char errorMessage[256];

  // Stop any measurement left running from a previous boot — the sensor
  // rejects reconfiguration while periodic measurement is active.
  uint16_t error = scd4x.stopPeriodicMeasurement();
  if (error) {
    errorToString(error, errorMessage, sizeof(errorMessage));
    Serial.printf("Failed to stop periodic measurement: %s\n", errorMessage);
  }

  error = scd4x.startPeriodicMeasurement();
  scd4xReady = (error == 0);
  if (!scd4xReady) {
    errorToString(error, errorMessage, sizeof(errorMessage));
    Serial.printf("Could not start SCD40, check wiring: %s\n", errorMessage);
  }

  connectWifi();

  // NTP sync so Timestamp reflects real UTC time instead of the ESP32's
  // epoch-since-boot clock.
  configTime(0, 0, "pool.ntp.org", "time.nist.gov");
}

void loop() {
  ensureWifiConnected();

  if (scd4xReady) {
    uint16_t co2Ppm = 0;
    float temperatureC = 0.0F;
    float humidityPct = 0.0F;

    if (readScd4xMeasurement(co2Ppm, temperatureC, humidityPct)) {
      sendReading(co2Ppm, temperatureC, humidityPct);
    }
  } else {
    Serial.println("Skipping read: SCD40 not initialized.");
  }

  delay(READ_INTERVAL_MS);
}
