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

using Domain.Interfaces;
using Domain.Services.MQTT;
using Microsoft.Extensions.Logging;
using MQTTnet;
using MQTTnet.Protocol;
using Quartz;
using System.Reflection;
using System.Text.Json;

namespace Domain.Services.Timer;

[DisallowConcurrentExecution]
public class PublishTimeJob : MqttPublisher, IJob
{
    public PublishTimeJob(ILogger<PublishTimeJob> logger, IDataTransferService dataTransferService) : base(logger, dataTransferService)
    {
    }

    public virtual async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            if (null == MqttClient || !MqttClient.IsConnected)
            {
                return;
            }

            if (context.MergedJobDataMap.TryGetValue("Topic", out object? topicData) && topicData != null)
            {
                string? strTopic = topicData.ToString();
                if (null != strTopic)
                {
                    DateTime dateTime = DateTime.Now;

                    string jsonPayload = string.Empty;
                    try
                    {
                        jsonPayload = JsonSerializer.Serialize(new
                        {
                            DateTime = dateTime.ToString($"{DataTransferService.DateTimeFormat}"),
                            Date = dateTime.Date.ToShortDateString(),
                            Time = dateTime.ToString("HH:mm:ss"),
                            TimeShort = dateTime.ToString("HH:mm")
                        });
                    }
                    catch (Exception ex)
                    {
                        jsonPayload = ex.GetBaseException().Message;
                    }

                    var applicationMessage = new MqttApplicationMessageBuilder()
                                            .WithTopic(strTopic)
                                            .WithPayload(jsonPayload)
                                            .WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtMostOnce)
                                            .Build();

                    try
                    {
                        await MqttClient.PublishAsync(applicationMessage);
                    }
                    catch (ObjectDisposedException ex) when (ex.ObjectName == "AsyncLockWaiter")
                    {
                        Logger.LogWarning("The MQTT connection became unavailable while publishing scheduled time topic {Topic}; delivery could not be confirmed.", strTopic);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, $"{MethodBase.GetCurrentMethod()} failed!");
        }
    }
}
