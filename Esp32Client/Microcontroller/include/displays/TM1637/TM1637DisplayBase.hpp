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
#include "DebugHelper.hpp"
#if defined(USE_TM1637_4) || defined(USE_TM1637_6)
#ifndef __TM1637_DISPLAY_BASE_HPP__
#define __TM1637_DISPLAY_BASE_HPP__

#include "DeviceBase.hpp"
#include <ArduinoJson.h>

using namespace IotZoo;
using namespace std;

namespace IotZoo
{
    enum class Tm1637DisplayType
    {
        Undefined,
        Digits4,
        Digits6
    };

    class TM1637DisplayBase : public DeviceBase
    {
      public:
        TM1637DisplayBase(int deviceIndex, Settings* const settings, MqttClient* mqttClient, const String& baseTopic)
            : DeviceBase(deviceIndex, settings, mqttClient, baseTopic)
        {
            Serial.println("Constructor TM1637DisplayBase");
        }

        virtual ~TM1637DisplayBase() = default;

        virtual std::vector<Topic> getTopics() const override
        {
            debug("TM1637DisplayBase::getTopics. DeviceIndex: " + String(deviceIndex) + ", baseTopic: " + baseTopic);
            std::vector<Topic> topics;

            String displayType = getDisplayType() == Tm1637DisplayType::Digits4 ? "4" : (getDisplayType() == Tm1637DisplayType::Digits6 ? "6" : "undefined");

            topics.emplace_back(baseTopic + "/tm1637_" + displayType + "/" + String(deviceIndex) + "/time",
                                "Send time to TM1637 " + displayType + " digits LCD display with index " + String(deviceIndex) + ".",
                                MessageDirection::IotZooClientOutbound);

            topics.emplace_back(baseTopic + "/tm1637_" + displayType + "/" + String(deviceIndex) + "/number",
                                "Send a number to TM1637 " + displayType + " digits LCD display with index " + String(deviceIndex) + ".",
                                MessageDirection::IotZooClientOutbound);

            topics.emplace_back(baseTopic + "/tm1637_" + displayType + "/" + String(deviceIndex) + "/text",
                                "Send a text to TM1637 " + displayType + " digits LCD display with index " + String(deviceIndex) + ".",
                                MessageDirection::IotZooClientOutbound);

            if (getDisplayType() == Tm1637DisplayType::Digits4)
            {
                for (int position = 1; position <= 4; ++position)
                    topics.emplace_back(baseTopic + "/tm1637_4/" + String(deviceIndex) + "/digit/" + String(position),
                                        "Write one ASCII letter, digit or space to this position (1 = leftmost).",
                                        MessageDirection::IotZooClientOutbound);
            }
            else if (getDisplayType() == Tm1637DisplayType::Digits6)
            {
                for (int position = 1; position <= 6; ++position)
                    topics.emplace_back(baseTopic + "/tm1637_6/" + String(deviceIndex) + "/digit/" + String(position),
                                        "Write one ASCII letter, digit or space to this position (1 = leftmost).",
                                        MessageDirection::IotZooClientOutbound);
            }

            topics.emplace_back(baseTopic + "/tm1637_" + displayType + "/" + String(deviceIndex) + "/level",
                                "Use TM1637 " + displayType + " digits LCD display with index " + String(deviceIndex) + " to indicate a level between 0 and 100.",
                                MessageDirection::IotZooClientOutbound);
                                
            topics.emplace_back(baseTopic + "/tm1637_" + displayType + "/" + String(deviceIndex) + "/temperature",
                                "Use TM1637 " + displayType + " digits LCD display with index " + String(deviceIndex) + " to indicate a temperature.",
                                MessageDirection::IotZooClientOutbound);                                

            return topics;
        }

        virtual int getDefaultDisplayLength() const = 0;

        virtual Tm1637DisplayType getDisplayType() const = 0;

        virtual void begin() = 0;

        /// @brief Sets the orientation of the display.
        /// @param flip flip Flip display upside down true/false. Setting this parameter to true will cause the rendering on digits to be displayed
        /// upside down.
        virtual void flipDisplay(bool flip = true) = 0;

        /// @brief Returns the orientation of the display.
        /// @return True = Display has been flipped (upside down)
        virtual bool isDisplayFlipped() const = 0;

        //! Sets the brightness of the display.
        //!
        //! The setting takes effect when a command is given to change the data being
        //! displayed.
        //!
        //! @param brightness A number from 0 (lowest brightness) to 7 (highest brightness)
        //! @param on Turn display on or off
        virtual void setBrightness(uint8_t brightness, bool on = true) = 0;

        /// @brief  Clears the display
        virtual void clear() = 0;

        //! Display a decimal number
        //!
        //! Display the given argument as a decimal number.
        //!
        //! @param num The number to be shown
        //! @param leading_zero When true, leading zeros are displayed. Otherwise unnecessary digits are
        //!        blank. NOTE: leading zero is not supported with negative numbers.
        //! @param length The number of digits to set. The user must ensure that the number to be shown
        //!        fits to the number of digits requested (for example, if two digits are to be displayed,
        //!        the number must be between 0 to 99)
        //! @param pos The position of the most significant digit (0 - leftmost, 3 - rightmost)
        virtual void showNumber(int num, bool leading_zero = false, uint8_t length = 6, uint8_t pos = 0) = 0;

        //! Display a decimal number, with dot control
        //!
        //! Display the given argument as a decimal number. The dots between the digits (or colon)
        //! can be individually controlled.
        //!
        //! @param num The number to be shown
        //! @param dots Dot/Colon enable. The argument is a bitmask, with each bit corresponding to a dot
        //!        between the digits (or colon mark, as implemented by each module). i.e.
        //!        For displays with dots between each digit:
        //!        * 0.000 (0b10000000)
        //!        * 00.00 (0b01000000)
        //!        * 000.0 (0b00100000)
        //!        * 0000. (0b00010000)
        //!        * 0.0.0.0 (0b11100000)
        //!        For displays with just a colon:
        //!        * 00:00 (0b01000000)
        //!        For displays with dots and colons colon:
        //!        * 0.0:0.0 (0b11100000)
        //! @param leading_zero When true, leading zeros are displayed. Otherwise unnecessary digits are
        //!        blank. NOTE: leading zero is not supported with negative numbers.
        //! @param length The number of digits to set. The user must ensure that the number to be shown
        //!        fits to the number of digits requested (for example, if two digits are to be displayed,
        //!        the number must be between 0 to 99)
        //! @param pos The position of the most significant digit (0 - leftmost, 3 - rightmost)
        virtual void showNumberDec(int num, uint8_t dots = 0, bool leading_zero = false, uint8_t length = -1, uint8_t pos = 0) = 0;

        //! Display a string
        //!
        //! Display the given string and if more than 4 characters, will scroll message on display
        //!
        //! @param s The string to be shown
        //! @param scrollDelay  The delay, in microseconds to wait before scrolling to next frame
        //! @param length The number of digits to set.
        //! @param pos The position of the most significant digit (0 - leftmost, 3 - rightmost)
        //! @param dots Dot/Colon enable. The argument is a bitmask, with each bit corresponding to a dot
        //!        between the digits (or colon mark, as implemented by each module). i.e.
        //!        For displays with dots between each digit:
        //!        * 0.000 (0b10000000)
        //!        * 00.00 (0b01000000)
        //!        * 000.0 (0b00100000)
        //!        * 0000. (0b00010000)
        //!        * 0.0.0.0 (0b11100000)
        //!        For displays with just a colon:
        //!        * 00:00 (0b01000000)
        //!        For displays with dots and colons colon:
        //!        * 0.0:0.0 (0b11100000)
        //! See showString_P function for reading PROGMEM read-only flash memory space instead of RAM
        virtual void showString(const char s[], uint8_t length = 6, uint8_t pos = 0, uint8_t dots = 0) = 0;

        //! Display a Level Indicator (both orientations)
        //!
        //! Illuminate LEDs to provide a visual indicator of level (horizontal or vertical orientation)
        //!
        //! @param level A value between 0 and 100 (representing percentage)
        //! @param horizontal Boolean (true/false) where true = horizontal, false = vertical
        virtual void showLevel(unsigned int level = 100, bool horizontal = true) = 0;

        void setServerDownText(const String& serverDownText)
        {
            Serial.println("TM1637DisplayBase::setServerDownText: " + serverDownText);
            this->serverDownText = serverDownText;
        }

        const String& getServerDownText() const
        {
            return serverDownText;
        }

      protected:
        String serverDownText = "- - -";
    };

} // namespace IotZoo

#endif
#endif