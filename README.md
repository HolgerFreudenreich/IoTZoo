# IoTZoo

IoTZoo connects things and microcontrollers in a simple way.

## Purpose

The purpose of IoTZoo is to make it simple to connect physical hardware (sensors, switches, displays, actuators) to automated workflows. Microcontrollers running the IoTZoo firmware act as the bridge between the physical world and the IoTZoo service: they report hardware state changes as MQTT messages and execute the commands they receive. The IoTZoo service evaluates these messages against user-defined rules, so that devices can react to each other without custom code.

## Overview

IoTZoo consists of three components that work together:

1. **IoTZoo firmware** for ESP32 microcontrollers, installed on one or more microcontrollers.
2. **IoTZoo service**, which processes rules and runs on a web server. A Raspberry Pi running a Docker container can serve as the host.
3. **MQTT broker**, installed on a web server. The IoTZoo service includes its own MQTT broker, but an external broker such as Mosquitto can also be used.


## Components

### IoTZoo firmware (ESP32)
The firmware is located in `Esp32Client\Microcontroller` and is built with PlatformIO (`platformio.ini`). It runs on ESP32 boards and provides drivers for many connected devices, such as buttons, switches, reed contacts, motion sensors, temperature sensors, displays, LED matrices, stepper motors, and GPS modules. The Docker image builds the `esp32dev` firmware and serves the browser installer on `/FlashFirmware`.

- Flash an ESP32 DevKit connected either to the Raspberry Pi running IoTZoo or to a supported browser's computer. Rebuild the Docker image and flash the current firmware after firmware changes.
- With browser USB, Wi-Fi and MQTT settings are sent directly from the browser to the ESP32 and are not submitted to the IoTZoo server. With Raspberry Pi USB, the settings are sent to the server and then to the ESP32. In both cases they are stored in device flash. Close other serial applications before sending the configuration.
- Both forms suggest known MQTT settings, the namespace and the selected project. The Wi-Fi network and passwords are not stored in IoTZoo settings for this purpose and must be entered. Empty passwords overwrite any passwords already stored on the ESP32. For the internal broker, the suggested address comes from the page URL; verify that it is reachable by the ESP32, and enter an address manually when using localhost or a proxy.
- Browser USB requires Web Serial in a supported browser and a secure context (HTTPS or localhost).
- On Known Microcontrollers, the OTA action can update an online device using a selected `.bin` image. For ESP32 DevKit, IoTZoo suggests its bundled `firmware.bin` when available, or the local PlatformIO `esp32dev` build in a development installation; a different file can be selected in the browser. The image format and checksums are checked, but do not prove the image's origin or compatibility with the installed device and partition layout. Verify these before updating. ArduinoOTA uses password `IotZoo` and UDP port 8266 on the device; the device must reach TCP port 8267 on the IoTZoo server. Docker publishes that callback port, and server firewalls must allow it. After a successful update, the list refreshes after five seconds and shows the updated boot time if the device has restarted and registered by then.
- Enables the connected hardware to be used.
- Publishes an MQTT message when the state of the hardware changes. Example: a motion detector detects movement.
- Receives MQTT messages to control the hardware. Example: showing the time on a display.

### IoTZoo service
- Provides a web interface for defining rules.
- Receives all MQTT messages.
- Processes MQTT messages: checks whether a rule applies, executes it, and publishes a response message. This response may trigger another rule.
- Publishes script execution exceptions, including compilation errors such as invalid call arguments, to `<Namespace>/<Project>/Exception`, with the exception text (including its stack trace) as the payload. Scripts are shared across projects, so each configured project receives the notification. The project default topics include `Exception` with history enabled; register default topics for existing projects to add it. Existing topic settings are preserved. Compilation errors from the editor's separate compile check are reported in the editor instead. Publishing failures are logged; delivery requires a connection to the MQTT broker.

### MQTT broker
The broker acts as an intermediary between publishers and subscribers. It receives all messages, filters them, and forwards them to subscribed clients.

Clients publish messages to the broker, and other clients subscribe to topics of interest to receive them. Each MQTT message contains a topic. Topics are hierarchical strings with levels separated by slashes, similar to a file path or URL.

**Example**

- Topic: `IOTZOO/TIME/EVERY_15_SECONDS`
- Payload: `{ "DateTime": "03.01.2025 15:13:45", "Time": "15:13:45", "TimeShort": "15:13" }`

The publish/subscribe model decouples publishers from subscribers. They do not need to know about each other; the broker manages the connection between them.

## Getting Started

To learn how IoTZoo works, review the included instructions and examples. Open `IoTZoo\IotZoo.sln` from the IoTZoo folder in Visual Studio.

### AI project assistant (prototype)

The **AI Project Assistant** uses an OpenAI-compatible chat-completions endpoint to interpret a description. This initial version supports a button press counter (optionally increasing by a fixed step from 1 to 1000 per press, for example by 3) or countdown (start value 0–9999, decreasing by 1) displayed on a TM1637 four-digit module, a button triggering a fixed buzzer sequence, or a countdown of the minutes, hours or days until a date and time (for example "count the minutes until 2027"), a timer of a fixed number of seconds or minutes, or the minutes until the next sunrise or sunset (using the location configured in IoTZoo, updated every minute, optionally as hh:mm). The time countdown needs no button, updates every 10 seconds, stops at zero and uses a six-digit TM1637 if the initial value exceeds 9999 (at most 999999). Seconds timers can display remaining whole seconds or the remaining fraction as a 100-to-0 percent level on a four-digit TM1637; they update every second and use an absolute UTC deadline. The level is sent to the display's level topic (its configured level factor should be 1). An explicitly requested completion text of one to 32 ASCII letters or digits is sent to the four-digit display's `/text` topic after a seconds timer ends (level or numeric with at most 9999 seconds); more than four characters scroll once and then clear. Otherwise level 0 is an empty display. A seconds timer can additionally play one explicitly specified buzzer tone (1–20000 Hz, 1–60000 ms) through `/buzzer/<index>/beep` after the text. The one-shot rule is disabled persistently before publishing; interruptions, disconnected devices, or a restart during a delayed scrolling message can cause the beep to be missed. Re-enabling the rule manually can play it again. Enable browser audio to hear the virtual buzzer. Like minute timers, they start when the virtual project is created or the disabled physical rules are saved; delays in setup or enabling the rules consume time. MQTT and IoTZoo must be running, so updates may be delayed or missed. Absolute date targets are interpreted in the local time of the IoTZoo server (containers often use UTC). Other requests are not automatically set up. The generated plan is a proposal, not proof that the hardware is electrically compatible. Check that the exact behavior shown in the preview matches the request: the model can misinterpret it.

The assistant can also show a fixed text of one to four ASCII letters or digits on a four-digit TM1637 without a button. It sends the text to the display's `/text` topic when the ESP32 starts; after enabling and applying a physical rule, restart the ESP32 with IoTZoo and MQTT connected. Letters are approximated with seven segments, and another display command can overwrite the text. The virtual project starts and displays it automatically.

For example, “Erzeuge eine Zufallszahl zwischen 10 und 20 und zeige sie auf einem 4 digits display an” proposes a single random integer, including both bounds, when the ESP32 starts. Alternatively, request a button to generate a number on each press; the same number may appear more than once. Before the first press no random number is generated. The supported display range is 0–9999. IoTZoo generates and sends the value to the `/number` topic; MQTT and IoTZoo must be connected when the start or button event arrives. For a physical device, enable and apply the rule; the startup variant also requires restarting the ESP32. Missed events are not replayed, and another display command can replace the value. The reusable rule target payload `@iotzoo-random-v1|<minimum>|<maximum>` supports inclusive signed 32-bit integer bounds and generates a new value for every rule execution; it is not intended for cryptographic use.

Four-digit TM1637 displays support individual character updates through `esp32/<mac>/tm1637_4/<index>/digit/<position>` (under the project's MQTT namespace). Positions 1–4 count from left to right. Send exactly one ASCII letter, digit or a space to clear that position; other positions remain unchanged. A full text, number, time or level command replaces the display. This requires updated ESP32 firmware; the virtual ESP32 supports the same topics. The assistant can configure a fixed character on one position or cycle uppercase A through Z at one position. The alphabet advances on IoTZoo's one-second timer and repeats after Z. The first event after IoTZoo starts displays A; progress is held in memory, not persisted, and an ESP32 restart alone does not reset it. MQTT or timer delays affect the sequence; seven-segment displays can only approximate letters. IoTZoo and MQTT must remain connected.

A button-triggered ascending buzzer frequency sweep is also available as an explicitly accepted **square-wave alternative**, not a true sine wave. It repeats the specified inclusive frequency range from the beginning until the exact requested duration has elapsed, using at most 100 equally timed steps. Physical ESP32s require the updated firmware, and the blocking playback occupies the device until the sequence finishes. For a true sine waveform, use suitable analog audio hardware instead.

The **AI Script Assistant** (linked from AI Project Assistant and Scripts) generates a C# script proposal using the same provider settings. It shows the explanation, code and an example rule target payload such as `::Roman(25)`. Review the code and explicitly confirm before saving. Generation and compilation do not execute the script or create a rule; after saving, inspect or edit it under Scripts and add a call to a rule yourself. Existing script names are not overwritten. The compiler checks syntax and references, not correctness or security: C# scripts are not sandboxed and run with IoTZoo server permissions when invoked. Never execute code you do not trust, and test it before enabling rules. The AI provider can make mistakes; review the suggested call and arguments.

Under **Settings → AI project assistant**, enter the full chat-completions endpoint URL, model, API key and request timeout in seconds (1–86400, default 240), then select **Save AI settings**. Changes apply to the next request without a restart; leaving the key field empty retains the current key. The key is encrypted at rest using the configured IoTZoo encryption key. Back up this key with the database; changing or losing it makes the saved credential unreadable. AI settings are excluded from Settings clipboard export and import. Protect access to Settings and use HTTPS for the IoTZoo web interface when entering credentials.

The endpoint must support `response_format: { "type": "json_object" }` and use HTTPS, except that HTTP is allowed for loopback addresses. Until AI settings are saved in the UI, `AiProjectPlanner:Endpoint`, `AiProjectPlanner:Model`, `AiProjectPlanner:ApiKey` and `AiProjectPlanner:TimeoutSeconds` remain available through application configuration, user secrets or the environment variables `AiProjectPlanner__Endpoint`, `AiProjectPlanner__Model`, `AiProjectPlanner__ApiKey` and `AiProjectPlanner__TimeoutSeconds`. Once saved, the UI settings take precedence as a complete set. Never put API keys in checked-in configuration. Endpoint, model capabilities, availability and costs depend on the provider. The description is sent to that provider when the user requests a proposal; do not include sensitive information. The assistant shows a progress indicator while waiting and uses the configured timeout (240 seconds by default) for the provider response. It displays the model's understanding below the request, including for unsupported requests; verify this summary and the generated behavior before creating a project. The assistant does not use Microsoft Agent Framework or execute AI-generated code.

To try a supported proposal without hardware, configure the MQTT broker and namespace in Settings and connect IoTZoo, then choose **Try in a virtual project**. Each click creates a separate persistent project, virtual ESP32 and enabled rules, applies the current rules and starts the simulator. The project's description contains the displayed AI understanding. Press the virtual button in the assistant; enable audio in the browser for the buzzer. Saved controllers start with IoTZoo and can be managed on the Virtual ESP32 Simulator page. This simulates MQTT device behavior, not firmware or electrical characteristics. If setup fails, a partially created project may remain; inspect Projects, Rules and the simulator before retrying.

For physical hardware, create a project and register an ESP32 with the IoTZoo firmware first. In the assistant, review the scenario, example wiring and rule, then select that project, controller and device indices. Configure the devices and pins on the ESP32 using **Known Microcontrollers**; the assistant does not alter or inspect the controller's actual device configuration. It saves the reviewed rules disabled, without overwriting existing matching rules. Check the wiring and device configuration, then enable and apply all the rules on the **Rules** page. For a countdown, restart the ESP32 after enabling the rules to initialize its display.

The countdown uses three rules and a fixed built-in countdown operation, never AI-generated code. It stops at zero, including after the button's 16-bit counter wraps. It resets to its start value when IoTZoo or the ESP32 starts; its state is not persisted. The first observed press after a reset counts once even if earlier presses were missed. MQTT must be connected and the device must receive initialization; presses during disconnection may be lost. Delayed or out-of-order messages, including older duplicates, can cause an incorrect count. Do not use this prototype where an exact or safety-critical count is required.

Disconnect power before wiring. Verify the specific board and module pinouts, supply voltage, GPIO compatibility and any existing connections. The display power diagram assumes a verified 3.3 V-compatible TM1637 module, including its signal pull-ups; ESP32 GPIOs are not 5 V tolerant. The counter shows `over` above 9999 and can reset on restart. Do not use the example with mains, unknown loads or unverified hardware.

### Docker build

Before transferring files, DeployTool checks the Raspberry Pi for Docker and, if missing, downloads and runs the official Docker installation script with sudo. This requires `curl`, internet access, and a supported operating system; installation changes system packages and services and may leave partial changes if it fails. An existing Docker installation is not modified. DeployTool also checks for the Docker Compose plugin and a running daemon; if either is unavailable, follow the [Docker installation instructions](https://docs.docker.com/engine/install/) for the Pi's operating system and retry. For manual builds, install Docker Engine and Compose first and verify `sudo docker --version`, `sudo docker compose version`, and `sudo docker info`.

After a successful deployment, DeployTool displays the elapsed deployment time in hours, minutes, and seconds. The time excludes the initial input prompts.

Build from a complete repository checkout, including the root `.dockerignore` and both the `IoTZoo` and `Esp32Client` directories. The Compose file uses the repository root as its build context; copying only the `IoTZoo` directory is not sufficient. From the repository root, run:

```sh
docker compose -f IoTZoo/docker-compose.yml --progress plain build iotzoo
```

If the build reports that `Esp32Client/Microcontroller/platformio.ini` is missing, check that the complete firmware directory is present in the checkout and is not excluded from the build context.

The Docker build generates firmware with empty Wi-Fi and MQTT credentials; it does not use or transfer either local `ConnectionSettings.hpp` or `ConnectionSettings.example.hpp`. After flashing, provision the device's connection settings using the firmware installer. Local PlatformIO builds continue to use their own `ConnectionSettings.hpp`.

### Flashing through a Raspberry Pi USB port

The optional server-side installer flashes an ESP32 DevKit connected to the Raspberry Pi rather than to the browser's computer. On a Linux Docker host, enable USB access explicitly using the additional Compose file from the directory containing `docker-compose.yml`:

```sh
docker compose -f docker-compose.yml -f docker-compose.usb.yml up -d
```

Open `/FlashFirmware`, connect the ESP32 to the Pi using a USB data cable, refresh the device list, select the device, and follow the instructions. The installer uses `/dev/serial/by-id`; the host must provide a stable by-id entry for the USB serial adapter. Only start an operation when you have selected the correct ESP32: flashing overwrites its firmware. Close other serial tools before installing. The built image contains the tools and firmware; PlatformIO is not required on the Pi at runtime. Distribute `docker-compose.usb.yml` alongside the Compose file and image when this feature is needed. To disable server-side access, recreate the stack without the USB override.

The USB override exposes the host's `/dev` directory to the container and allows USB serial device access via device cgroup rules. This is a significant host access permission: enable it only for a trusted IoTZoo image and host, not on shared or untrusted systems. The server receives the connection settings; HTTP does not encrypt them between the browser and Pi. Use HTTPS with a trusted certificate or another secure connection, enable the application lock, and restrict access to trusted users and networks. Do not expose the HTTP port to untrusted networks. Browser USB installation remains available separately with HTTPS or localhost.

### HTTPS for Docker and Web Serial

The Compose deployment includes Caddy as an HTTPS reverse proxy alongside the IoTZoo image. Caddy creates a unique local certificate authority (CA) for each installation and stores its private key and certificates in the `iotzoo_caddy_data` Docker volume. Preserve this volume across container upgrades. For an image-based deployment, distribute the Compose file and `Caddyfile` along with the IoTZoo image; recipients do not need PlatformIO to run the image.

1. In the directory containing `docker-compose.yml`, create a `.env` file containing the hostname or IP address clients will use, for example `IOTZOO_HOST=192.168.1.50`. Use a stable LAN address or a hostname that resolves to the Raspberry Pi on each client. The default is `pi5`, which requires working mDNS or a resolvable Pi hostname. Do not include a scheme or port.
2. Start both services: `docker compose up -d`. Allow a moment for Caddy to create its CA and server certificate.
3. On the Raspberry Pi, export **only** the public CA certificate: `docker cp "$(docker compose ps -q iotzoo-https):/data/caddy/pki/authorities/local/root.crt" ./iotzoo-local-ca.crt`. Transfer it to each client over a trusted channel, such as a verified SSH connection. Never distribute the CA private key or the Caddy data volume.
4. Install the CA certificate in each client's trusted root certificate store. On Windows, inspect the certificate and verify its fingerprint with the administrator first, then run `certutil -user -addstore Root iotzoo-local-ca.crt` in a terminal. Restart Chrome. Trusting a CA allows it to authenticate other sites too; install it only if you trust the administrator and can protect the CA private key. To remove it later, remove the corresponding Caddy Local Authority certificate from the user's Trusted Root Certification Authorities store.
5. Open `https://<IOTZOO_HOST>:8080/FlashFirmware` in Chrome or Edge on the computer connected to the ESP32. The hostname or IP must exactly match `IOTZOO_HOST`; simply accepting a certificate warning is not a substitute for trusting the CA.

If the host address changes, update `.env` and run `docker compose up -d` again. If the Caddy data volume is lost or replaced, export and trust the new root certificate on every client. Keep the data volume private and back it up securely. The existing HTTP port 8085 remains available for compatibility but is unencrypted and does not support Web Serial over a LAN; use HTTPS for credentials. Do not expose either port to untrusted networks without appropriate access controls.

