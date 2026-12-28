using System.Text.RegularExpressions;

namespace RaspberryAzure.ImageRecognition;

/// <summary>
/// Name of the camera that sent a photo. It ends up in file names, MQTT topics
/// and Home Assistant ids, so only a short, safe set of characters is allowed.
/// </summary>
public static partial class CameraName
{
    public const string Default = "pi";
    public const int MaxLength = 20;

    /// <summary>Returns the default camera when no name was sent, or null when the name is invalid.</summary>
    public static string? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return Default;

        var name = value.Trim().ToLowerInvariant();
        return NameRegex().IsMatch(name) ? name : null;
    }

    [GeneratedRegex(@"\A[a-z0-9_]{1,20}\z")]
    private static partial Regex NameRegex();
}
