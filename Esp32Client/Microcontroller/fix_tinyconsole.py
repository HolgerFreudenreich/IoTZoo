from pathlib import Path

Import("env")

source = Path(env.subst("$PROJECT_LIBDEPS_DIR/$PIOENV/TinyConsole/src/TinyString.cpp"))
content = source.read_bytes()
updated = content

if b"#include <utility>" not in updated:
    include = b"#include <cstdlib>"
    if updated.count(include) != 1:
        raise RuntimeError(f"Unexpected TinyConsole source: {source}")
    newline = b"\r\n" if b"\r\n" in updated else b"\n"
    updated = updated.replace(include, include + newline + b"#include <utility>", 1)

old_signature = b"TinyString& TinyString::operator +=(int i)"
new_signature = b"TinyString& TinyString::operator +=(int32_t i)"
if updated.count(old_signature) == 1:
    updated = updated.replace(old_signature, new_signature, 1)
elif updated.count(new_signature) != 1:
    raise RuntimeError(f"Unexpected TinyConsole operator definition: {source}")

if updated != content:
    source.write_bytes(updated)

streaming = Path(env.subst("$PROJECT_LIBDEPS_DIR/$PIOENV/TinyConsole/src/TinyStreaming.h"))
content = streaming.read_bytes()
updated = content

old_byte = b"  byte val;\n  _BYTE_CODE(byte v) : val(v)\n"
new_byte = b"  uint8_t val;\n  _BYTE_CODE(uint8_t v) : val(v)\n"
if updated.count(old_byte) == 1:
    updated = updated.replace(old_byte, new_byte, 1)
elif updated.count(new_byte) != 1:
    raise RuntimeError(f"Unexpected TinyConsole byte definition: {streaming}")

if updated != content:
    streaming.write_bytes(updated)

mqtt_header = Path(env.subst("$PROJECT_LIBDEPS_DIR/$PIOENV/EspMQTTClient/src/EspMQTTClient.h"))
if mqtt_header.exists():
    content = mqtt_header.read_bytes()
    updated = content

    wifi_include = b"#include <WiFi.h>"
    wifi_client_include = b"#include <WiFiClient.h>"
    if wifi_include not in updated:
        if updated.count(wifi_client_include) == 1:
            updated = updated.replace(
                wifi_client_include,
                wifi_client_include + b"\n  " + wifi_include,
                1,
            )
        else:
            raise RuntimeError(f"Unexpected EspMQTTClient header: {mqtt_header}")

    if updated != content:
        mqtt_header.write_bytes(updated)
        print("Applied EspMQTTClient ESP32 compatibility fix")

print("Applied TinyConsole 0.4.3 compatibility fixes")
