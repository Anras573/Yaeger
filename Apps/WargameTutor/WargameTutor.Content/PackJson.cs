using System.Text.Json;
using System.Text.Json.Serialization;

namespace WargameTutor.Content;

// Everything is nullable so that a missing field reaches the validator, which reports it by path
// together with every other problem instead of stopping at the first.
internal sealed record PackFile(
    int? FormatVersion,
    string? Id,
    string? Name,
    string?[]? Units,
    string?[]? Lessons
);

internal sealed record UnitFile(
    int? FormatVersion,
    string? Id,
    string? Name,
    string?[]? Keywords,
    ModelGroupJson?[]? Models,
    WeaponJson?[]? Weapons
);

internal sealed record ModelGroupJson(
    int? Count,
    float? BaseMm,
    int? Toughness,
    int? Save,
    int? Invulnerable,
    int? Wounds,
    string?[]? Weapons
);

internal sealed record WeaponJson(
    string? Id,
    string? Name,
    int? RangeInches,
    int? Attacks,
    int? Skill,
    int? Strength,
    int? Ap,
    int? Damage
);

// Source-generated, because trimmed WebAssembly builds cannot rely on reflection.
[JsonSerializable(typeof(PackFile))]
[JsonSerializable(typeof(UnitFile))]
[JsonSerializable(typeof(LessonFile))]
internal sealed partial class PackJsonContext : JsonSerializerContext
{
    public static PackJsonContext Strict { get; } =
        new(
            new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
                AllowDuplicateProperties = false,
            }
        );
}
