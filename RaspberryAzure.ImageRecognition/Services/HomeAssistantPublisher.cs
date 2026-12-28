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
    private const string StateTopic = "dom/kamera/scena";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private static readonly object Device = new
    {
        identifiers = new[] { "raspiflow_scene" },
        name = "RaspiFlow kamera"
    };

    public async Task PublishAsync(string label, string description, IReadOnlyCollection<string> tags, bool person)
    {
        var host = configuration["Mqtt:Host"];
        if (string.IsNullOrWhiteSpace(host))
            return;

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

            await SendAsync(client, "homeassistant/sensor/raspiflow_scene/config", new
            {
                name = "Scena",
                unique_id = "raspiflow_scene",
                state_topic = StateTopic,
                value_template = "{{ value_json.label }}",
                json_attributes_topic = StateTopic,
                icon = "mdi:cctv",
                device = Device
            }, cts.Token);

            await SendAsync(client, "homeassistant/binary_sensor/raspiflow_person/config", new
            {
                name = "Osoba w kadrze",
                unique_id = "raspiflow_person",
                state_topic = StateTopic,
                value_template = "{{ 'ON' if value_json.person else 'OFF' }}",
                device_class = "occupancy",
                device = Device
            }, cts.Token);

            await SendAsync(client, StateTopic, new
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
