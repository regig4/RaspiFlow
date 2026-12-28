using System.Text.Json;
using MQTTnet;

namespace RaspberryAzure.ImageRecognition.Services;

/// <summary>
/// Publishes the latest scene analysis to Home Assistant over MQTT.
/// Entities are created automatically through MQTT discovery.
/// Disabled when "Mqtt:Host" is not configured.
/// </summary>
public class HomeAssistantPublisher(IConfiguration configuration, ILogger<HomeAssistantPublisher> logger)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public async Task PublishAsync(string camera, string label, string description, IReadOnlyCollection<string> tags, bool person)
    {
        var host = configuration["Mqtt:Host"];
        if (string.IsNullOrWhiteSpace(host))
            return;

        // The default camera keeps its original ids, so existing dashboards and automations still work.
        var isDefault = camera == CameraName.Default;
        var id = isDefault ? "raspiflow" : $"raspiflow_{camera}";
        var stateTopic = isDefault ? "dom/kamera/scena" : $"dom/kamera/{camera}/scena";
        var device = new
        {
            identifiers = new[] { $"{id}_scene" },
            name = isDefault ? "RaspiFlow kamera" : $"RaspiFlow {camera}"
        };

        try
        {
            using var cts = new CancellationTokenSource(Timeout);
            using var client = new MqttClientFactory().CreateMqttClient();

            var options = new MqttClientOptionsBuilder()
                .WithTcpServer(host, configuration.GetValue("Mqtt:Port", 1883));

            var username = configuration["Mqtt:Username"];
            if (!string.IsNullOrEmpty(username))
                options.WithCredentials(username, configuration["Mqtt:Password"]);

            await client.ConnectAsync(options.Build(), cts.Token);

            await SendAsync(client, $"homeassistant/sensor/{id}_scene/config", new
            {
                name = "Scena",
                unique_id = $"{id}_scene",
                state_topic = stateTopic,
                value_template = "{{ value_json.label }}",
                json_attributes_topic = stateTopic,
                icon = "mdi:cctv",
                device
            }, cts.Token);

            await SendAsync(client, $"homeassistant/binary_sensor/{id}_person/config", new
            {
                name = "Osoba w kadrze",
                unique_id = $"{id}_person",
                state_topic = stateTopic,
                value_template = "{{ 'ON' if value_json.person else 'OFF' }}",
                device_class = "occupancy",
                device
            }, cts.Token);

            await SendAsync(client, stateTopic, new
            {
                label,
                person,
                description,
                tags,
                analysed_at = DateTimeOffset.Now
            }, cts.Token);

            await client.DisconnectAsync(cancellationToken: cts.Token);
        }
        catch (Exception ex)
        {
            // A broker outage must not break image analysis.
            logger.LogWarning(ex, "Could not publish the scene to MQTT broker {Host}", host);
        }
    }

    private static Task SendAsync(IMqttClient client, string topic, object payload, CancellationToken cancellationToken)
    {
        var message = new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(JsonSerializer.SerializeToUtf8Bytes(payload))
            .WithRetainFlag()
            .Build();

        return client.PublishAsync(message, cancellationToken);
    }
}
