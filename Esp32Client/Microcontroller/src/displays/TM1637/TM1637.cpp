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
#if defined(USE_TM1637_4) || defined(USE_TM1637_6)
#include "./displays/TM1637/TM1637.hpp"

#include <Arduino.h>

namespace IotZoo
{
    TM1637::TM1637(int deviceIndex, Settings* const settings, MqttClient* mqttClient, const String& baseTopic, Tm1637DisplayType displayType,
                   int clkPin, int dioPin, bool flipDisplay, const String& serverDownText)
        : TM1637DisplayBase(deviceIndex, settings, mqttClient, baseTopic)
    {
        Serial.println("Constructor TM1637.");
        displayTm1637 = std::make_unique<TM1637Display>(deviceIndex, settings, mqttClient, baseTopic, displayType, clkPin, dioPin, flipDisplay, serverDownText);
    }

    Tm1637DisplayType TM1637::getDisplayType() const
    {
        return displayTm1637->getDisplayType();
    }

    void TM1637::addMqttTopicsToRegister(std::vector<Topic>* const topics) const
    {
        displayTm1637->addMqttTopicsToRegister(topics);
    }
} // namespace IotZoo
#endif