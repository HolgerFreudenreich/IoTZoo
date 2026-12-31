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
// Support for LCD1602, LCD2004
// --------------------------------------------------------------------------------------------------------------------
#include "Defines.hpp"
#ifdef USE_LCD_160X

#ifndef __LCD_DISPLAY_HPP__
#define __LCD_DISPLAY_HPP__

#include "DeviceBase.hpp"

#include <LiquidCrystal_I2C.h>
#include <Wire.h>
#include <vector>

namespace IotZoo
{
    class LcdDisplay : public DeviceBase, public Print
    {
      public:
        LcdDisplay(int deviceIndex, Settings* const settings, MqttClient* mqttClient, const String& baseTopic, u_int8_t address, u_int8_t cols,
                   u_int8_t rows);

        ~LcdDisplay() override;

        void turnBacklightOn();

        void turnBacklightOff();

        void clear();

        void setCursor(uint8_t col, uint8_t row);

        /// @brief Let the user know what the device can do.
        /// @param topics
        void addMqttTopicsToRegister(std::vector<Topic>* const topics) const override;

        /// @brief The MQTT connection is established. Now subscribe to the topics. An existing MQTT connection is a prerequisite for a subscription.
        /// @param mqttClient
        /// @param baseTopic
        void onMqttConnectionEstablished() override;

        void onIotZooClientUnavailable() override;

        size_t write(uint8_t data) override;

        void setBacklightStatus(const String& rawData);

        // Accepts a single object or an array of objects with text, clear, x and y properties.
        void setLcd160xData(const String& json);

        void subscribeSetLcd160xData();

        void subscribeSetBacklight();
        void subscribeClear();

      protected:
        LiquidCrystal_I2C* lcd = nullptr;
        u_int8_t cols;
        u_int8_t rows;
        std::vector<String> lastText;

        void updateLcd(uint8_t column, uint8_t row, const String& text);
    };
} // namespace IotZoo

#endif // __LCD_DISPLAY_HPP__

#endif // USE_LCD_160X