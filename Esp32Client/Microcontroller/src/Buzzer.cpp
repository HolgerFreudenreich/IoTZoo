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

// Firmware for ESP8266 and ESP32 Microcontrollers
// --------------------------------------------------------------------------------------------------------------------
#include "Defines.hpp"
#ifdef USE_BUZZER
#include "ArduinoJson.h"
#include "Buzzer.hpp"

namespace IotZoo
{
    Buzzer::Buzzer(int deviceIndex, Settings* const settings, MqttClient* const mqttClient, const String& baseTopic, uint8_t pinBuzzer,
                   uint8_t pinLed)
        : DeviceBase(deviceIndex, settings, mqttClient, baseTopic)
    {
        debug("Constructor Buzzer ");
        debug(toString());
        if (pinLed > 0)
        {
            buzzer = new ::Buzzer(pinBuzzer, pinLed);
        }
        else
        {
            buzzer = new ::Buzzer(pinBuzzer);
        }
        topicBeep = getBaseTopic() + "/buzzer/" + String(deviceIndex) + "/beep";
    }

    Buzzer::~Buzzer()
    {
        debug("Destructor Buzzer");
        debug(toString());
    }

    void Buzzer::beep(u_int16_t frequencyHz, u_int16_t durationMs)
    {
        debug("Beep frequencyHz: " + String(frequencyHz) + ", durationMs: " + String(durationMs));
        buzzer->sound(frequencyHz, durationMs);
    }

    /// @brief Let the user know what the device can do.
    /// @param topics
    void Buzzer::addMqttTopicsToRegister(std::vector<Topic>* const topics) const
    {
        topics->emplace_back(topicBeep,
                             "[{'FrequencyHz': 1000, 'DurationMs': 100}, {'FrequencyHz': 0, 'DurationMs': "
                             "100}, {'FrequencyHz': 2000, 'DurationMs': 100}]",
                             MessageDirection::IotZooClientOutbound);
    }

    /// @brief The MQTT connection is established. Now subscribe to the topics. An existing MQTT connection is a
    /// prerequisite for a subscription.
    /// @param mqttClient
    /// @param baseTopic
    void Buzzer::onMqttConnectionEstablished()
    {
        debug("Buzzer::onMqttConnectionEstablished");

        mqttClient->subscribe(topicBeep,
                              [&](const String& json)
                              {
                                  debug(topicBeep + ": " + json);
                                  DynamicJsonDocument jsonDocument(8192);

                                  DeserializationError error = deserializeJson(jsonDocument, json);
                                  if (error)
                                  {
                                      publishError("deserializeJson() failed: " + String(error.c_str()));
                                      return;
                                  }

                                  JsonArray arrActions = jsonDocument.as<JsonArray>();
                                  if (arrActions.isNull() || arrActions.size() > 100)
                                  {
                                      publishError("Buzzer requires an array of at most 100 notes.");
                                      return;
                                  }
                                  for (JsonVariant value : arrActions)
                                  {
                                      u_int16_t frequencyHz = value["FrequencyHz"].as<u_int16_t>();
                                      u_int16_t durationMs  = value["DurationMs"].as<u_int16_t>();
                                      beep(frequencyHz, durationMs);
                                  }
                              });
    }

    String Buzzer::toString()
    {
        return buzzer->toString();
    }
} // namespace IotZoo

#endif // USE_BUZZER