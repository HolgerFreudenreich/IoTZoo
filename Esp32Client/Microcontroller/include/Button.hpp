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
#ifdef USE_BUTTON
#ifndef __BUTTON_HPP__
#define __BUTTON_HPP__

#include "Arduino.h"
#include "DeviceBase.hpp"

namespace IotZoo
{
    class Button : public DeviceBase
    {
      protected:
        uint8_t       pin;
        volatile uint16_t counter;
        uint16_t      counterOld;
        unsigned long lastPressedMillis = 0;
        bool          hasPressed = false;
        bool          pressed = false;
        String        topicButtonPushedCounter;
        String        topicButtonSetCounter;

      public:
        Button(int deviceIndex, Settings* const settings, MqttClient* const mqttClient, const String& baseTopic, uint8_t pin);

        ~Button() override;

        /// @brief interrupt is triggered.
        void onInterruptTriggered()
        {
            // The shared interrupt callback checks each button; count only its own press transition.
            bool isPressed = digitalRead(pin) == LOW;
            if (isPressed && !pressed)
            {
                unsigned long now = millis();
                if (!hasPressed || now - lastPressedMillis > 50)
                {
                    counter++;
                    lastPressedMillis = now;
                    hasPressed = true;
                }
            }
            pressed = isPressed;
        }

        void setup(void (*ISR_callback)(void))
        {
            Serial.println("attach interrupt for Button with deviceIndex " + String(deviceIndex) + ", pin: " + String(pin));
            attachInterrupt(pin, ISR_callback, CHANGE);
        }

        /// @brief Let the user know what the device can do.
        /// @param topics
        void addMqttTopicsToRegister(std::vector<Topic>* const topics) const override;

        /// @brief The MQTT connection is established. Now subscribe to the topics. An existing MQTT connection is
        /// a prerequisite for a subscription.
        /// @param mqttClient
        /// @param baseTopic
        void onMqttConnectionEstablished() override;

        uint8_t getPin() const;

        bool hasStateChanged();

        void loop() override;
    };
} // namespace IotZoo

#endif // __BUTTON_HPP__
#endif // USE_BUTTON