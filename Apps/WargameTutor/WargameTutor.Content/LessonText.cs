using System.Text.RegularExpressions;

namespace WargameTutor.Content;

/// <summary>
/// Lesson wording with placeholders. <c>{hits}</c> inserts a value, and <c>{hits:shot|shots}</c> adds the
/// singular or plural word after it, giving "1 shot" or "3 shots".
/// </summary>
public sealed partial class LessonText
{
    private readonly string _template;

    private LessonText(string template) => _template = template;

    public IEnumerable<string> Placeholders =>
        Pattern().Matches(_template).Select(match => match.Groups["name"].Value).Distinct();

    /// <summary>Returns null if <paramref name="template"/> has a brace that is not a placeholder.</summary>
    public static LessonText? TryParse(string template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return Pattern().Replace(template, "").IndexOfAny(['{', '}']) < 0
            ? new LessonText(template)
            : null;
    }

    /// <exception cref="KeyNotFoundException">A placeholder has no value.</exception>
    public string Format(IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return Pattern()
            .Replace(
                _template,
                match =>
                {
                    var value = values[match.Groups["name"].Value];
                    if (!match.Groups["one"].Success)
                        return value;
                    return $"{value} {match.Groups[value == "1" ? "one" : "many"].Value}";
                }
            );
    }

    [GeneratedRegex(@"\{(?<name>[A-Za-z]+)(?::(?<one>[^{}|]+)\|(?<many>[^{}|]+))?\}")]
    private static partial Regex Pattern();
}
