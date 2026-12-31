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
// WS2818 Adafruit_NeoPixel arranged as Pixel-Matrix.
// --------------------------------------------------------------------------------------------------------------------
#include "PixelMatrix.hpp"

#include "./DeviceExtensions/AlarmZonesDeviceExtension.hpp"
#include "PixelMatrixRotation.hpp"
#include <stdexcept>

#ifdef USE_WS2818_PIXEL_MATRIX

namespace IotZoo
{
    PixelMatrix::PixelMatrix(int deviceIndex, Settings* const settings, MqttClient* const mqttClient, const String& baseTopic, int pin,
                             uint numberOfLedsPerColumn, uint numberOfLedsPerRow, PixelMatrixExtensions extensions, uint rotateClockwise)
        : WS2818(deviceIndex, settings, mqttClient, baseTopic, pin, numberOfLedsPerColumn * numberOfLedsPerRow)
    {
        if (rotateClockwise != 0 && rotateClockwise != 90 && rotateClockwise != 180 && rotateClockwise != 270)
        {
            throw std::invalid_argument("PixelMatrix rotateClockwise must be 0, 90, 180 or 270");
        }
        Serial.println("Constructor PixelMatrix");
        this->numberOfLedsPerColumn = numberOfLedsPerColumn;
        this->numberOfLedsPerRow    = numberOfLedsPerRow;
        this->rotateClockwise       = rotateClockwise;
        deviceName                  = "pixel_matrix";
        pixelMatrixExtensions       = extensions;
        if (pixelMatrixExtensions == PixelMatrixExtensions::AlarmZones)
        {
            alarmZonesDeviceExtension = new AlarmZonesDeviceExtension(this);
        }
    }
    
    PixelMatrix::~PixelMatrix()
    {
    }

    uint32_t PixelMatrix::physicalPixelIndex(uint32_t index) const
    {
        return rotatePixelMatrixIndex(index, numberOfLedsPerColumn, numberOfLedsPerRow, rotateClockwise);
    }

    // @brief The MQTT connection is established. Now subscribe to the topics. An existing MQTT connection is a prerequisite
    /// for a subscription.
    /// @param mqttClient
    /// @param baseTopic
    void PixelMatrix::onMqttConnectionEstablished()
    {
        debug("PixelMatrix::onMqttConnectionEstablished");

        WS2818::onMqttConnectionEstablished();

        if (pixelMatrixExtensions == PixelMatrixExtensions::AlarmZones && nullptr != alarmZonesDeviceExtension)
        {
            alarmZonesDeviceExtension->onMqttConnectionEstablished();
        }
    }

    void PixelMatrix::addMqttTopicsToRegister(std::vector<Topic>* const topics) const
    {
        WS2818::addMqttTopicsToRegister(topics);
        if (pixelMatrixExtensions == PixelMatrixExtensions::AlarmZones && nullptr != alarmZonesDeviceExtension)
        {
            alarmZonesDeviceExtension->addMqttTopicsToRegister(topics);
        }
    }
} // namespace IotZoo
#endif // USE_WS2818_PIXEL_MATRIX