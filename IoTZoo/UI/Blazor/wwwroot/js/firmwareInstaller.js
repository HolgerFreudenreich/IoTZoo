window.iotZooFirmware = {
    initialize() {
        const form = document.getElementById("firmwareProvisioningForm");
        if (!form || form.dataset.initialized) {
            return;
        }

        form.dataset.initialized = "true";
        form.addEventListener("submit", async (event) => {
            event.preventDefault();

            const status = document.getElementById("firmwareProvisioningStatus");
            const submit = document.getElementById("firmwareProvisioningSubmit");
            if (!window.isSecureContext || !navigator.serial) {
                status.textContent = "Web Serial is unavailable. Use Chrome or Edge over HTTPS or localhost.";
                return;
            }

            const value = (id) => document.getElementById(id).value;
            const config = {
                WifiSsid: value("wifiSsid"),
                WifiPassword: value("wifiPassword"),
                MqttBrokerIp: value("mqttBrokerIp").trim(),
                MqttBrokerPort: Number(value("mqttBrokerPort").trim()),
                MqttUserName: value("mqttUserName"),
                MqttPassword: value("mqttPassword"),
                NamespaceName: value("namespaceName").trim(),
                ProjectName: value("projectName").trim()
            };

            const encoder = new TextEncoder();
            const payload = encoder.encode(`IOTZOO_CONFIG:${JSON.stringify(config)}\n`);
            if (payload.length > 1024) {
                status.textContent = "The configuration is too large. Shorten the values and try again.";
                return;
            }

            submit.disabled = true;
            status.textContent = "Select a serial port...";

            let port;
            let reader;
            let writer;
            let opened = false;
            let stage = "select";
            try {
                port = await navigator.serial.requestPort();
                stage = "open";
                await port.open({ baudRate: 115200 });
                opened = true;
                reader = port.readable.getReader();
                writer = port.writable.getWriter();

                let resolveReady;
                let resolveResponse;
                const ready = new Promise((resolve) => { resolveReady = resolve; });
                const response = new Promise((resolve) => { resolveResponse = resolve; });
                (async () => {
                    const decoder = new TextDecoder();
                    let received = "";
                    try {
                        while (true) {
                            const { value: chunk, done } = await reader.read();
                            if (done) {
                                break;
                            }
                            received += decoder.decode(chunk, { stream: true });
                            let newlineIndex = received.indexOf("\n");
                            while (newlineIndex >= 0) {
                                const line = received.slice(0, newlineIndex).trim();
                                received = received.slice(newlineIndex + 1);
                                if (line.endsWith("IOTZOO_SERIAL_READY")) {
                                    resolveReady(true);
                                } else if (line.endsWith("IOTZOO_CONFIG_OK")) {
                                    resolveResponse("ok");
                                } else if (line.endsWith("IOTZOO_CONFIG_ERROR")) {
                                    resolveResponse("rejected");
                                }
                                newlineIndex = received.indexOf("\n");
                            }
                            if (received.length > 2048) {
                                received = received.slice(-512);
                            }
                        }
                    } catch {
                        // A disconnected port also ends the read loop.
                    }
                    resolveReady(false);
                    resolveResponse("disconnected");
                })();

                stage = "handshake";
                status.textContent = "Waiting for the ESP32...";
                const deadline = Date.now() + 30000;
                let isReady;
                while (isReady === undefined && Date.now() < deadline) {
                    await writer.write(encoder.encode("\nIOTZOO_HELLO\n"));
                    isReady = await Promise.race([
                        ready,
                        new Promise((resolve) => setTimeout(resolve, 1000))
                    ]);
                }
                if (isReady === undefined) {
                    throw new Error("handshake-timeout");
                }
                if (!isReady) {
                    throw new Error("disconnected");
                }

                stage = "transfer";
                status.textContent = "Sending configuration...";
                for (let offset = 0; offset < payload.length; offset += 32) {
                    await writer.write(payload.slice(offset, offset + 32));
                    if (offset + 32 < payload.length) {
                        await new Promise((resolve) => setTimeout(resolve, 50));
                    }
                }
                let timeoutId;
                const timeout = new Promise((resolve) => {
                    timeoutId = setTimeout(() => resolve("timeout"), 15000);
                });
                let result;
                try {
                    result = await Promise.race([response, timeout]);
                } finally {
                    clearTimeout(timeoutId);
                }
                if (result !== "ok") {
                    throw new Error(result);
                }

                status.textContent = "Configuration saved. The ESP32 will restart and connect to Wi-Fi.";
            } catch (error) {
                if (stage === "select" && error.name === "NotFoundError") {
                    status.textContent = "No serial port was selected.";
                } else if (stage === "open") {
                    status.textContent = "Could not open the serial port. Close any serial monitor or flash dialog and try again.";
                } else if (error.message === "handshake-timeout") {
                    status.textContent = "The ESP32 did not respond. Flash the current IoTZoo firmware, close the flash dialog, and try again. Press RESET if necessary.";
                } else if (error.message === "rejected") {
                    status.textContent = "The ESP32 rejected the configuration. Check the values and flash the current IoTZoo firmware before retrying.";
                } else if (error.message === "timeout") {
                    status.textContent = "The ESP32 did not confirm the configuration. Check the USB connection, flash the current IoTZoo firmware, and try again.";
                } else {
                    status.textContent = "Serial communication failed. Check the USB connection, close other serial applications, and try again.";
                }
            } finally {
                try {
                    if (reader) {
                        await reader.cancel();
                        reader.releaseLock();
                    }
                    if (writer) {
                        writer.releaseLock();
                    }
                    if (opened) {
                        await port.close();
                    }
                } catch {
                    status.textContent += " Could not release the serial port; reconnect the device before retrying.";
                }
                submit.disabled = false;
            }
        });
    }
};

const firmwarePageObserver = new MutationObserver(() => window.iotZooFirmware.initialize());
firmwarePageObserver.observe(document.body, { childList: true, subtree: true });
window.iotZooFirmware.initialize();
