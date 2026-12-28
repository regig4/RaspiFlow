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

    // Home Assistant marks a camera as unavailable after this long without a heartbeat.
    private static readonly TimeSpan HeartbeatExpiry = TimeSpan.FromMinutes(5);

    /// <summary>Publishes the result of a full analysis.</summary>
    public Task PublishAsync(string camera, string label, string description, IReadOnlyCollection<string> tags, bool person) =>
        ConnectAsync(camera, async (client, ids, cancellationToken) =>
        {
            await SendAsync(client, $"homeassistant/sensor/{ids.Id}_scene/config", new
            {
                name = "Scene",
                unique_id = $"{ids.Id}_scene",
                state_topic = ids.SceneTopic,
                value_template = "{{ value_json.label }}",
                json_attributes_topic = ids.SceneTopic,
                icon = "mdi:cctv",
                device = ids.Device
            }, cancellationToken);

            await SendAsync(client, $"homeassistant/binary_sensor/{ids.Id}_person/config", new
            {
                name = "Person in frame",
                unique_id = $"{ids.Id}_person",
                state_topic = ids.SceneTopic,
                value_template = "{{ 'ON' if value_json.person else 'OFF' }}",
                device_class = "occupancy",
                device = ids.Device
            }, cancellationToken);

            await SendAsync(client, ids.SceneTopic, new
            {
                label,
                person,
                description,
                tags,
                analysed_at = DateTimeOffset.Now
            }, cancellationToken);
        });

    /// <summary>
    /// Tells Home Assistant that a photo was handled, also when nothing changed in it.
    /// Without this, a quiet room looks the same as a broken pipeline.
    /// </summary>
    public Task PublishHeartbeatAsync(string camera) =>
        ConnectAsync(camera, async (client, ids, cancellationToken) =>
        {
            await SendAsync(client, $"homeassistant/binary_sensor/{ids.Id}_online/config", new
            {
                name = "Online",
                unique_id = $"{ids.Id}_online",
                state_topic = ids.HeartbeatTopic,
                value_template = "{{ 'ON' if value_json.ok else 'OFF' }}",
                expire_after = (int)HeartbeatExpiry.TotalSeconds,
                device_class = "connectivity",
                device = ids.Device
            }, cancellationToken);

            // Not retained: an old heartbeat must not come back to life when Home Assistant restarts.
            await SendAsync(client, ids.HeartbeatTopic, new { ok = true }, cancellationToken, retain: false);
        });

    private async Task ConnectAsync(string camera, Func<IMqttClient, CameraIds, CancellationToken, Task> publish)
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
            await publish(client, CameraIds.For(camera), cts.Token);
            await client.DisconnectAsync(cancellationToken: cts.Token);
        }
        catch (Exception ex)
        {
            // A broker outage must not break image analysis.
            logger.LogWarning(ex, "Could not publish camera {Camera} to MQTT broker {Host}", camera, host);
        }
    }

    private static Task SendAsync(IMqttClient client, string topic, object payload, CancellationToken cancellationToken, bool retain = true)
    {
        var message = new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(JsonSerializer.SerializeToUtf8Bytes(payload))
            .WithRetainFlag(retain)
            .Build();

        return client.PublishAsync(message, cancellationToken);
    }

    private sealed record CameraIds(string Id, string SceneTopic, string HeartbeatTopic, object Device)
    {
        // The default camera keeps its original ids, so existing dashboards and automations still work.
        public static CameraIds For(string camera)
        {
            var isDefault = camera == CameraName.Default;
            var id = isDefault ? "raspiflow" : $"raspiflow_{camera}";
            var topic = $"raspiflow/{camera}";

            return new CameraIds(id, $"{topic}/scene", $"{topic}/heartbeat", new
            {
                identifiers = new[] { $"{id}_scene" },
                name = isDefault ? "RaspiFlow camera" : $"RaspiFlow {camera}"
            });
        }
    }
}
