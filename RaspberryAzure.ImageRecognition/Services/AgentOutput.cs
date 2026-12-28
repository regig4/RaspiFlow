using System.Text.RegularExpressions;

namespace RaspberryAzure.ImageRecognition.Services;

/// <summary>
/// Cleans up what the agents return. Small vision models often ignore
/// "one word only" and answer with full sentences.
/// </summary>
public static partial class AgentOutput
{
    public const string UnknownLabel = "unknown";

    private const int MaxTagWords = 3;
    private const int ProseWords = 6; // a fragment this long means the model wrote a sentence
    private const int MaxTags = 10;
    private const string PersonWords =
        "persons?|people|humans?|man|men|woman|women|boys?|girls?|child|children|baby|babies";

    /// <summary>Returns the tags, or an empty list when the model answered with a sentence.</summary>
    public static List<string> ParseTags(string raw)
    {
        var parts = raw.Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(Normalize)
            .Where(t => t.Length > 0)
            .ToList();

        if (parts.Any(t => WordCount(t) >= ProseWords))
            return [];

        return parts
            .Where(t => WordCount(t) <= MaxTagWords)
            .Distinct()
            .Take(MaxTags)
            .ToList();
    }

    /// <summary>Returns a one-word label, or a fallback when the model answered with a sentence.</summary>
    public static string ParseLabel(string raw, bool personDetected)
    {
        var label = Normalize(raw);

        if (label.Length is > 0 and <= 50 && WordCount(label) == 1)
            return label;

        return personDetected ? "person" : UnknownLabel;
    }

    /// <summary>
    /// Searches the description and the tags, ignoring phrases such as "no people".
    /// </summary>
    public static bool ContainsPerson(string description, IReadOnlyCollection<string> tags)
    {
        var text = $"{description} {string.Join(", ", tags)}";
        return PersonRegex().IsMatch(NegatedPersonRegex().Replace(text, " "));
    }

    private static string Normalize(string value) =>
        value.Trim().Trim('.', '"', '\'', '*', '#', '-', ' ').ToLowerInvariant();

    private static int WordCount(string value) =>
        value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    [GeneratedRegex($@"\b({PersonWords})\b(?!-)", RegexOptions.IgnoreCase)]
    private static partial Regex PersonRegex();

    [GeneratedRegex($@"\b(no|not any|without|without any)\s+(\w+\s+)?({PersonWords})\b", RegexOptions.IgnoreCase)]
    private static partial Regex NegatedPersonRegex();
}
