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

// ReedContact
// --------------------------------------------------------------------------------------------------------------------

#include "Defines.hpp"

#ifdef USE_KY025
#include "DebugHelper.hpp"
#include "ReedContactKY025.hpp"

#include <Arduino.h>

namespace IotZoo
{
    volatile unsigned long reedContactCounter    = 0;
    volatile unsigned long lastRotationMillis    = 0;
    volatile unsigned long diffMs                = 0;
    volatile unsigned long oldReedContactCounter = 0;

    double rpm = 0.0;

    void IRAM_ATTR isrKY025()
    {
        diffMs = millis() - lastRotationMillis;
        if (diffMs > 300.0)
        {
            digitalWrite(2, !digitalRead(2));
            reedContactCounter++;
            rpm                = 1.0 / (diffMs / 60000.0);
            lastRotationMillis = millis();
        }
    }

    KY025::KY025(int deviceIndex, Settings* const settings, MqttClient* const mqttClient, const String& baseTopic, u16_t intervalMs, u8_t pinData)
        : DeviceBase(deviceIndex, settings, mqttClient, baseTopic)
    {
        debug("Constructor KY025, intervalMs: " + String(intervalMs) + ", pinData: " + String(pinData));
        this->intervalMs = intervalMs;
        pinMode(pinData, INPUT_PULLUP);
        attachInterrupt(pinData, isrKY025, FALLING);
    }

    void KY025::addMqttTopicsToRegister(std::vector<Topic>* const topics) const
    {
        String topic = getBaseTopic() + "/reed_contact/" + String(getDeviceIndex()) + "/rpm";
        topics->emplace_back(topic, String(0), MessageDirection::IotZooClientInbound);

        topic = getBaseTopic() + "/reed_contact/" + String(getDeviceIndex()) + "/counter";
        topics->emplace_back(topic, String(44151), MessageDirection::IotZooClientInbound);
    }

    bool KY025::setPayloadPropertyOfTopicLink(TopicLink& topicLink)
    {
        bool handled = false;
        if (DeviceBase::setPayloadPropertyOfTopicLink(topicLink))
        {
            handled = true;
        }
        else if (topicLink.TriggeringTopic.equalsIgnoreCase(getBaseTopic() + "/reed_contact/" + String(getDeviceIndex()) + "/rpm"))
        {
            topicLink.Payload = String(rpm, 0);
            handled           = true;
        }
        else if (topicLink.TriggeringTopic.equalsIgnoreCase(getBaseTopic() + "/reed_contact/" + String(getDeviceIndex()) + "/counter"))
        {
            topicLink.Payload = String(reedContactCounter);
            handled           = true;
        }
        return handled;
    }

    void KY025::loop()
    {
        debug("KY025::loop oldCounter: " + String(oldReedContactCounter) + ", counter: " + String(reedContactCounter) + ", rpm: " + String(rpm, 0));
        DeviceBase::loop();
        if (millis() - lastLoopMillis < 200)
        {
            debug("KY025 skip loop");
            return;
        }

        if (oldReedContactCounter != reedContactCounter)
        {
            oldReedContactCounter = reedContactCounter;
            mqttClient->publish(getBaseTopic() + "/reed_contact/" + String(getDeviceIndex()) + "/rpm", String(rpm, 0));
            mqttClient->publish(getBaseTopic() + "/reed_contact/" + String(getDeviceIndex()) + "/counter", String(reedContactCounter));
            lastLoopMillis = millis();
        }
        else
        {
            if (millis() - lastLoopMillis > 3000)
            {
                rpm = 0.0;
                mqttClient->publish(getBaseTopic() + "/reed_contact/" + String(getDeviceIndex()) + "/rpm", "0");
                lastLoopMillis = millis();
            }
        }
    }

} // namespace IotZoo

#endif // USE_KY025