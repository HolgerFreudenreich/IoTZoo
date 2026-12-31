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

// Connect «Things» with microcontrollers in a simple way.
// --------------------------------------------------------------------------------------------------------------------

#ifndef __MICROCONTROLLER_HPP__
#define __MICROCONTROLLER_HPP__

#include <WString.h>

namespace IotZoo
{
    struct Microcontroller
    {
        String MicrocontrollerType;
        String MacAddress;
        String IpAddress;
        String IpMqttBroker;
        String NamespaceName;
        String ProjectName;
        String BoardType;
        String FirmwareVersion;
        String Description;
    };
}

#endif // __MICROCONTROLLER_HPP__