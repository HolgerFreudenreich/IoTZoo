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

// Connect WS2812, WS2818 Leds with microcontrollers in a simple way.
// --------------------------------------------------------------------------------------------------------------------
// WS2818 Adafruit_NeoPixel
// --------------------------------------------------------------------------------------------------------------------
#include "Defines.hpp"
#ifdef USE_WS2818
#ifndef __WS2818_HPP__
#define __WS2818_HPP__

#include "DeviceBase.hpp"

#include <Adafruit_NeoPixel.h>
#include <ArduinoJson.h>

namespace IotZoo
{
    struct PixelProperty
    {
        int           PixelId            = 0;
        unsigned long MillisUntilTurnOff = 0;
    };

    class WS2818 : public DeviceBase
    {
      protected:
        Adafruit_NeoPixel*    pixels = nullptr;
        int                   dioPin;
        uint                  numberOfLeds;
        vector<PixelProperty> pixelProperties;

        virtual uint32_t physicalPixelIndex(uint32_t index) const { return index; }

      public:
        WS2818(int deviceIndex, Settings* const settings, MqttClient* const mqttClient, const String& baseTopic, uint pin, uint numberOfLeds);

        ~WS2818() override;

        virtual void setup();

        void loop() override;

        /// @brief Example: iotzoo/esp32/08:D1:F9:E0:31:78/neo/0/setPixelColor
        /// @param json
        void setPixelColor(const String& json);

        void setPixelsByPreset(const String& presetName);

        /// @brief Let the user know what the device can do.
        /// @param topics
        void addMqttTopicsToRegister(std::vector<Topic>* const topics) const override;

        /// @brief The MQTT connection is established. Now subscribe to the topics. An existing MQTT connection is a prerequisite for a subscription.
        /// @param mqttClient
        /// @param baseTopic
        void onMqttConnectionEstablished() override;

        void setPixelColorRgb(uint8_t r, uint8_t g, uint8_t b, uint16_t index, uint8_t brightness = 20, uint64_t millisUntilTurnOff = 0);
        void setPixelColorRgb(uint8_t r, uint8_t g, uint8_t b, uint16_t startIndex, uint16_t length, uint8_t brightness = 20,
                              uint64_t millisUntilTurnOff = 0);

        void setPixelColor(uint32_t color, uint16_t index, uint8_t brightness = 20, uint64_t millisUntilTurnOff = 0);
        void setPixelColor(uint32_t color, uint16_t startIndex, uint16_t length, uint8_t brightness = 20, uint64_t millisUntilTurnOff = 0);

        Adafruit_NeoPixel* getPixels() const
        {
            return pixels;
        }
    };



} // namespace IotZoo

#endif // __WS2818_HPP__
#endif // USE_WS2818