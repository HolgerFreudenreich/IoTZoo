// --------------------------------------------------------------------------------------------------------------------
//      ____    ______   _____
//     /  _/___/_  __/  /__  / ____  ____
//     / // __ \/ /       / / / __ \/ __ /
//   _/ // /_/ / /       / /_/ /_/ / /_/ /
//  /___/\____/_/       /____|____/\____/   P L A Y G R O U N D
// --------------------------------------------------------------------------------------------------------------------
// Connect «Things» with microcontrollers in a simple way.
// --------------------------------------------------------------------------------------------------------------------
// (c) 2025 - 2027 Holger Freudenreich under the MIT license
// --------------------------------------------------------------------------------------------------------------------

// Save Settings permanently in flash memory.
// --------------------------------------------------------------------------------------------------------------------

#include "Defines.hpp"
#include "Settings.hpp"
#include "DebugHelper.hpp"

namespace IotZoo
{
    Settings::Settings()
    {
        debug("Constructor Settings");

        if (!preferences.begin(NamespaceNameConfig)) // create namespace config if it does not exist yet.
        {
            debug("Settings failure!");
        }
        preferences.end();
    }

    Settings::~Settings()
    {
        debug("Destructor Settings");
    }

    void Settings::saveDeviceConfigurations(const String& json)
    {
        saveConfigurationData("devices", json);
    }

    void Settings::saveConfigurationData(const String& key, const String& data)
    {
        debug("save configuration. key: " + key + ", NamespaceNameConfig: " + NamespaceNameConfig + ", data: " + data);
        if (key.length() == 0)
        {
            return;
        }
        preferences.begin(NamespaceNameConfig, false);
        int bytesWritten = preferences.putString(key.c_str(), data);
        debug("Bytes written: " + String(bytesWritten));
        if (bytesWritten == data.length())
        {
            debug(" (ok)");
        }
        preferences.end();
        debug("Check: " + loadConfiguration(key));
    }

    String Settings::loadConfiguration(const String& key)
    {
        debug("load configuration. key: " + key + ", NamespaceNameConfig: " + NamespaceNameConfig);

        if (!preferences.begin(NamespaceNameConfig, true))
        {
            debug("namespace not found in config");
            return "";
        }

        String data = preferences.getString(key.c_str(), "");
        debug("Loaded data: " + data);

        preferences.end();
        return data;
    }

    String Settings::loadDeviceConfigurations()
    {
        return loadConfiguration("devices");
    }

    // gets the interval for sending alive message via mqtt.
    long Settings::getAliveIntervalMillis()
    {
        preferences.begin(NamespaceNameConfig, true);
        long interval = preferences.getLong("interval_alive", 15000);
        preferences.end();
        return interval;
    }

    void Settings::setAliveIntervalMillis(long interval)
    {
        preferences.begin(NamespaceNameConfig, false);
        preferences.putLong("interval_alive", interval);
        preferences.end();
    }

    // 0 = off, 1 = on, 2 = turned on during the day 
    short Settings::getAliveAckLedMode()
    {
        preferences.begin(NamespaceNameConfig, true);       
        short isActive = preferences.getUShort("alive_led", 2); // default = turned on during the day (off at night)
        preferences.end();
        return isActive;
    }

    bool Settings::setAliveLedMode(short aliveLedMode)
    {
        preferences.begin(NamespaceNameConfig, false);
        bool ok = preferences.getUShort("alive_led", aliveLedMode) == aliveLedMode;
        preferences.end();
        return ok;
    }

    bool Settings::storeData(const String& key, const String& data)
    {
        try
        {
            debug("storeData to '" + key + "' data: '" + data + "'");
            int size = 0;
            if (preferences.begin(NamespaceNameConfig, false))
            {
                size = preferences.putString(key.c_str(), data);
                preferences.end();
            }
            return size == data.length();
        }
        catch (const std::exception& e)
        {
            debug(e.what()); // Exception handling does only work with build_flags -DPIO_FRAMEWORK_ARDUINO_ENABLE_EXCEPTIONS
            return false;
        }
    }

    String Settings::getDataString(const String& key, const String& fallbackValue, bool printLog /*= true*/)
    {
        if (printLog)
        {
            debug("getData '" + key + "', fallback is '" + fallbackValue + "'");
        }

        String data;
        try
        {
            if (preferences.begin(NamespaceNameConfig, true))
            {
                // isKey avoids the "nvs_get_str len fail: NOT_FOUND" error log of getString.
                data = preferences.isKey(key.c_str()) ? preferences.getString(key.c_str(), fallbackValue)
                                                      : fallbackValue;
            }
            preferences.end();
            if (data == "null")
            {
                debug("Using fallback '" + fallbackValue + "'!");
                return fallbackValue;
            }
        }
        catch (const std::exception& e)
        {
            debug(e.what()); // Exception handling does only work with build_flags -DPIO_FRAMEWORK_ARDUINO_ENABLE_EXCEPTIONS
            return fallbackValue;
        }
        if (data.length() == 0)
        {
            debug("Using fallback '" + fallbackValue + "'!");
            return fallbackValue;
        }
        if (printLog)
        {
            debug(key + ": " + data);
        }
        return data;
    }

    bool Settings::setMqttBrokerIp(const String& data)
    {
        return storeData("MqttBrokerIp", data);
    }

    String Settings::getMqttBrokerIp(const String& fallbackValue)
    {
        String configuredValue = getProvisioningValue("MqttBrokerIp");
        return configuredValue.length() > 0 ? configuredValue : getDataString("MqttBrokerIp", fallbackValue);
    }

    bool Settings::saveProvisioningSettings(const String& wifiSsid, const String& wifiPassword, const String& mqttBrokerIp,
                                            unsigned short mqttBrokerPort, const String& mqttUserName, const String& mqttPassword,
                                            const String& namespaceName, const String& projectName)
    {
        if (wifiSsid.length() == 0 || mqttBrokerIp.length() == 0 || mqttBrokerPort == 0 ||
            !preferences.begin(NamespaceNameConfig, false))
        {
            return false;
        }

        auto saveValue = [this](const char* key, const String& value) {
            size_t written = preferences.putString(key, value);
            return written == value.length() && preferences.isKey(key) && preferences.getString(key) == value;
        };
        bool ok = saveValue("WifiSsid", wifiSsid);
        ok = saveValue("WifiPassword", wifiPassword) && ok;
        ok = saveValue("MqttBrokerIp", mqttBrokerIp) && ok;
        ok = saveValue("MqttBrokerPort", String(mqttBrokerPort)) && ok;
        ok = saveValue("MqttUserName", mqttUserName) && ok;
        ok = saveValue("MqttPassword", mqttPassword) && ok;
        ok = saveValue("NamespaceName", namespaceName) && ok;
        ok = saveValue("ProjectName", projectName) && ok;
        preferences.end();
        return ok;
    }

    String Settings::getProvisioningValue(const char* key, const String& fallbackValue)
    {
        if (!preferences.begin(NamespaceNameConfig, true))
        {
            return fallbackValue;
        }

        String value = preferences.isKey(key) ? preferences.getString(key, fallbackValue) : fallbackValue;
        preferences.end();
        return value;
    }

    String Settings::getWifiSsid(const String& fallbackValue)
    {
        return getProvisioningValue("WifiSsid", fallbackValue);
    }

    String Settings::getWifiPassword(const String& fallbackValue)
    {
        return getProvisioningValue("WifiPassword", fallbackValue);
    }

    unsigned short Settings::getMqttBrokerPort(unsigned short fallbackValue)
    {
        long port = getProvisioningValue("MqttBrokerPort", String(fallbackValue)).toInt();
        return port > 0 && port <= 65535 ? static_cast<unsigned short>(port) : fallbackValue;
    }

    String Settings::getMqttUserName(const String& fallbackValue)
    {
        return getProvisioningValue("MqttUserName", fallbackValue);
    }

    String Settings::getMqttPassword(const String& fallbackValue)
    {
        return getProvisioningValue("MqttPassword", fallbackValue);
    }

    /// @brief Sets the Namespace Name. This is a prefix of every MQTT Topic. <NamespaceName>/<ProjectName>/
    /// @param namespaceName
    bool Settings::setNamespaceName(const String& namespaceName)
    {
        return storeData("NamespaceName", namespaceName);
    }

    String Settings::getNamespaceName(const String& fallbackValue)
    {
        return getDataString("NamespaceName", fallbackValue, false);
    }

    /// @brief Sets the Project Name. Each microcontroller is assigned to exactly one project.
    /// @param projectName
    bool Settings::setProjectName(const String& projectName)
    {
        return storeData("ProjectName", projectName);
    }

    String Settings::getProjectName(const String& fallbackValue)
    {
        return getDataString("ProjectName", fallbackValue, false);
    }

    long Settings::getIntervalTemperatureSensorsMillis()
    {
        debug("getIntervalTemperatureSensorsMillis");
        preferences.begin(NamespaceNameConfig, true);
        long interval = preferences.getLong("interval_temperature_sensors", 30000);
        preferences.end();
        return interval;
    }

    void Settings::setIntervalTemperatureSensorsMillis(long interval)
    {
        debug("setIntervalTemperatureSensorsMillis: " + String(interval));
        preferences.begin(NamespaceNameConfig, false);
        preferences.putLong("interval_temperature_sensors", interval);
        preferences.end();
    }
} // namespace IotZoo