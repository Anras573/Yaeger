using System.Collections.Immutable;

namespace WargameTutor.Content;

public abstract record PackLoadResult
{
    private PackLoadResult() { }

    public sealed record Loaded(Pack Pack) : PackLoadResult;

    /// <summary>The pack was refused. Every problem found is listed.</summary>
    public sealed record Invalid(ImmutableArray<ContentError> Errors) : PackLoadResult;
}

/// <summary>A problem in a pack file.</summary>
/// <param name="Field">JSON path of the field, or "$" for the file as a whole.</param>
public sealed record ContentError(string File, string Field, string Problem)
{
    public override string ToString() => $"{File}: {Field}: {Problem}";
}
