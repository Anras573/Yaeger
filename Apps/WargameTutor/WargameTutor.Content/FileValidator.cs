namespace WargameTutor.Content;

/// <summary>
/// Checks fields of one file, recording problems as it goes. A failed check returns a placeholder, so
/// results must only be used once the pack is known to have no errors.
/// </summary>
internal sealed class FileValidator(string file, List<ContentError> errors)
{
    public const int SupportedVersion = 1;

    public void Add(string field, string problem) =>
        errors.Add(new ContentError(file, field, problem));

    public void Version(int? version)
    {
        if (version is null)
            Add("$.formatVersion", "is required");
        else if (version != SupportedVersion)
            Add("$.formatVersion", $"is {version}, but only {SupportedVersion} is supported");
    }

    public string Text(string? value, string field)
    {
        if (!string.IsNullOrWhiteSpace(value))
            return value;

        Add(field, "is required");
        return "";
    }

    public void Number(int? value, string field, int minimum, int maximum)
    {
        if (value is null)
            Add(field, "is required");
        else if (value < minimum || value > maximum)
            Add(field, $"is {value}, but must be between {minimum} and {maximum}");
    }

    public void Unique(string value, HashSet<string> seen, string field)
    {
        if (value.Length > 0 && !seen.Add(value))
            Add(field, $"'{value}' is used more than once");
    }
}
