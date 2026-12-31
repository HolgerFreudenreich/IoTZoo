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

#include "Button.hpp"
#include "ButtonHelper.hpp"

#include <vector>

namespace IotZoo
{
    void ButtonHelper::onInterruptTriggered()
    {
        for (auto& button : ButtonHelper::buttons)
        {
            button.onInterruptTriggered();
        }
    }

    // Initialize static members.
    std::vector<IotZoo::Button> ButtonHelper::buttons{};
} // namespace IotZoo
#endif // USE_BUTTON