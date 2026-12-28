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
    private const int MaxLabelLength = 50; // the size of the Label column

    // The categories suggested to LabelAgent in WorkflowFactory.
    private const string LabelWords =
        "animal|food|landscape|architecture|vehicle|document|sport|art|technology";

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

    /// <summary>
    /// Returns a one-word label. When the model answered with a sentence, falls back to
    /// "person", then to a known category in the answer, then to the first one-word tag.
    /// </summary>
    public static string ParseLabel(string raw, bool personDetected, IReadOnlyCollection<string> tags)
    {
        var label = Normalize(raw);

        if (IsLabel(label))
            return label;

        if (personDetected)
            return "person";

        var category = LabelRegex().Match(label);
        if (category.Success)
            return category.Value;

        return tags.FirstOrDefault(IsLabel) ?? UnknownLabel;
    }

    /// <summary>
    /// Searches the description and the tags, ignoring phrases such as "no people".
    /// </summary>
    public static bool ContainsPerson(string description, IReadOnlyCollection<string> tags)
    {
        var text = $"{description} {string.Join(", ", tags)}";
        return PersonRegex().IsMatch(NegatedPersonRegex().Replace(text, " "));
    }

    private static bool IsLabel(string value) =>
        value.Length is > 0 and <= MaxLabelLength && WordCount(value) == 1;

    private static string Normalize(string value) =>
        value.Trim().Trim('.', '"', '\'', '*', '#', '-', ' ').ToLowerInvariant();

    private static int WordCount(string value) =>
        value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;

    [GeneratedRegex($@"\b({LabelWords})\b", RegexOptions.IgnoreCase)]
    private static partial Regex LabelRegex();

    [GeneratedRegex($@"\b({PersonWords})\b(?!-)", RegexOptions.IgnoreCase)]
    private static partial Regex PersonRegex();

    [GeneratedRegex($@"\b(no|not any|without|without any)\s+(\w+\s+)?({PersonWords})\b", RegexOptions.IgnoreCase)]
    private static partial Regex NegatedPersonRegex();
}
