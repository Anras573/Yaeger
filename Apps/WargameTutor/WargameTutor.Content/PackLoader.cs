using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using WargameTutor.Rules;

namespace WargameTutor.Content;

/// <summary>Reads a file of a pack by its relative path, or returns null if it does not exist.</summary>
public delegate Task<string?> ReadPackFile(string path, CancellationToken cancellationToken);

/// <summary>
/// Loads and validates packs. Files come from a delegate rather than a folder, because a browser has to
/// fetch them.
/// </summary>
public static class PackLoader
{
    public const string ManifestFile = "pack.json";

    // Upper bounds stop a typo or a hostile pack from requesting millions of dice or models.
    private const int MaxCharacteristic = 999;
    private const int MaxDicePerModel = 100;
    private const int MaxModels = 100;
    private const float MaxBaseMm = 1000f;

    public static async Task<PackLoadResult> LoadAsync(
        ReadPackFile readFile,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(readFile);

        var errors = new List<ContentError>();
        var manifest = await ReadAsync(
                readFile,
                ManifestFile,
                PackJsonContext.Strict.PackFile,
                errors,
                cancellationToken
            )
            .ConfigureAwait(false);
        if (manifest is null)
            return new PackLoadResult.Invalid([.. errors]);

        var validator = new FileValidator(ManifestFile, errors);
        validator.Version(manifest.FormatVersion);
        var id = validator.Text(manifest.Id, "$.id");
        var name = validator.Text(manifest.Name, "$.name");
        if (manifest.Units is null or [])
            validator.Add("$.units", "must list at least one unit file");
        var paths = ValidatePaths(manifest.Units ?? [], "$.units", validator);
        var lessonPaths = ValidatePaths(manifest.Lessons ?? [], "$.lessons", validator);

        var units = ImmutableArray.CreateBuilder<UnitDefinition>();
        var unitIds = new HashSet<string>();
        foreach (var path in paths)
        {
            var file = await ReadAsync(
                    readFile,
                    path,
                    PackJsonContext.Strict.UnitFile,
                    errors,
                    cancellationToken
                )
                .ConfigureAwait(false);
            if (file is null)
                continue;

            var unitValidator = new FileValidator(path, errors);
            unitValidator.Unique(file.Id ?? "", unitIds, "$.id");
            if (BuildUnit(file, unitValidator, errors) is { } unit)
                units.Add(unit);
        }

        // Lessons refer to units, so checking them against broken ones would only add noise.
        if (errors.Count > 0)
            return new PackLoadResult.Invalid([.. errors]);

        var lessons = ImmutableArray.CreateBuilder<Lesson>();
        var lessonIds = new HashSet<string>();
        foreach (var path in lessonPaths)
        {
            var file = await ReadAsync(
                    readFile,
                    path,
                    PackJsonContext.Strict.LessonFile,
                    errors,
                    cancellationToken
                )
                .ConfigureAwait(false);
            if (file is null)
                continue;

            var lessonValidator = new FileValidator(path, errors);
            lessonValidator.Unique(file.Id ?? "", lessonIds, "$.id");
            if (new LessonBuilder(lessonValidator, errors, units).Build(file) is { } lesson)
                lessons.Add(lesson);
        }

        return errors.Count == 0
            ? new PackLoadResult.Loaded(
                new Pack(id, name, units.ToImmutable(), lessons.ToImmutable())
            )
            : new PackLoadResult.Invalid([.. errors]);
    }

    private static async Task<T?> ReadAsync<T>(
        ReadPackFile readFile,
        string path,
        JsonTypeInfo<T> type,
        List<ContentError> errors,
        CancellationToken cancellationToken
    )
        where T : class
    {
        var json = await readFile(path, cancellationToken).ConfigureAwait(false);
        if (json is null)
        {
            errors.Add(new ContentError(path, "$", "file not found"));
            return null;
        }

        try
        {
            var value = JsonSerializer.Deserialize(json, type);
            if (value is null)
                errors.Add(new ContentError(path, "$", "must be a JSON object"));
            return value;
        }
        catch (JsonException exception)
        {
            errors.Add(new ContentError(path, exception.Path ?? "$", exception.Message));
            return null;
        }
    }

    private static List<string> ValidatePaths(
        string?[] files,
        string listField,
        FileValidator validator
    )
    {
        var paths = new List<string>();
        var seen = new HashSet<string>();
        for (var i = 0; i < files.Length; i++)
        {
            var field = $"{listField}[{i}]";
            var path = validator.Text(files[i], field);
            if (path.Length == 0)
                continue;

            if (!IsInsidePack(path))
                validator.Add(field, $"'{path}' must be a relative path inside the pack");
            else if (!seen.Add(path))
                validator.Add(field, $"'{path}' is used more than once");
            else
                paths.Add(path);
        }

        return paths;
    }

    // Packs may come from other people, so a manifest must not be able to reach files or URLs elsewhere.
    private static bool IsInsidePack(string path) =>
        path.IndexOfAny(['\\', ':', '%', '?', '#']) < 0
        && path.Split('/').All(segment => segment is not ("" or "." or ".."));

    private static UnitDefinition? BuildUnit(
        UnitFile file,
        FileValidator validator,
        List<ContentError> errors
    )
    {
        var errorsBefore = errors.Count;

        validator.Version(file.FormatVersion);
        var id = validator.Text(file.Id, "$.id");
        var name = validator.Text(file.Name, "$.name");
        var keywords = (file.Keywords ?? [])
            .Select((keyword, i) => validator.Text(keyword, $"$.keywords[{i}]"))
            .ToImmutableArray();
        ValidateWeapons(file.Weapons, validator);

        if (file.Models is not [{ } group])
        {
            validator.Add("$.models", "must contain exactly one group of identical models");
            return null;
        }

        ValidateModels(group, file.Weapons ?? [], validator);
        if (errors.Count > errorsBefore)
            return null;

        // Validated above, so every value is present and within the ranges the profiles accept.
        var weapons = file.Weapons!.ToDictionary(weapon => weapon!.Id!, weapon => weapon!);
        return new UnitDefinition(
            id,
            name,
            keywords,
            new ModelProfile(
                group.Toughness!.Value,
                group.Save!.Value,
                group.Invulnerable,
                group.Wounds!.Value,
                group.BaseMm!.Value
            ),
            group.Count!.Value,
            [.. group.Weapons!.Select(weaponId => BuildWeapon(weapons[weaponId!]))]
        );
    }

    private static WeaponDefinition BuildWeapon(WeaponJson weapon) =>
        new(
            weapon.Name!,
            new WeaponProfile(
                weapon.Id!,
                weapon.RangeInches!.Value,
                weapon.Attacks!.Value,
                weapon.Skill!.Value,
                weapon.Strength!.Value,
                weapon.Ap!.Value,
                weapon.Damage!.Value
            )
        );

    private static void ValidateModels(
        ModelGroupJson group,
        WeaponJson?[] weapons,
        FileValidator validator
    )
    {
        const string field = "$.models[0]";
        validator.Number(group.Count, $"{field}.count", 1, MaxModels);
        validator.Number(group.Toughness, $"{field}.toughness", 1, MaxCharacteristic);
        validator.Number(group.Save, $"{field}.save", 2, 6);
        if (group.Invulnerable is not null)
            validator.Number(group.Invulnerable, $"{field}.invulnerable", 2, 6);
        validator.Number(group.Wounds, $"{field}.wounds", 1, MaxCharacteristic);

        if (group.BaseMm is null)
            validator.Add($"{field}.baseMm", "is required");
        else if (group.BaseMm is not (> 0f and <= MaxBaseMm))
            validator.Add($"{field}.baseMm", $"must be above 0 and at most {MaxBaseMm}");

        if (group.Weapons is null)
        {
            validator.Add($"{field}.weapons", "is required");
            return;
        }

        var carried = new HashSet<string>();
        for (var i = 0; i < group.Weapons.Length; i++)
        {
            var weaponField = $"{field}.weapons[{i}]";
            var id = validator.Text(group.Weapons[i], weaponField);
            validator.Unique(id, carried, weaponField);
            if (id.Length > 0 && !weapons.Any(weapon => weapon?.Id == id))
                validator.Add(weaponField, $"there is no weapon '{id}' in this file");
        }
    }

    private static void ValidateWeapons(WeaponJson?[]? weapons, FileValidator validator)
    {
        if (weapons is null)
        {
            validator.Add("$.weapons", "is required");
            return;
        }

        var ids = new HashSet<string>();
        for (var i = 0; i < weapons.Length; i++)
        {
            var field = $"$.weapons[{i}]";
            if (weapons[i] is not { } weapon)
            {
                validator.Add(field, "is required");
                continue;
            }

            validator.Unique(validator.Text(weapon.Id, $"{field}.id"), ids, $"{field}.id");
            validator.Text(weapon.Name, $"{field}.name");
            validator.Number(weapon.RangeInches, $"{field}.rangeInches", 1, MaxCharacteristic);
            validator.Number(weapon.Attacks, $"{field}.attacks", 1, MaxDicePerModel);
            validator.Number(weapon.Skill, $"{field}.skill", 2, 6);
            validator.Number(weapon.Strength, $"{field}.strength", 1, MaxCharacteristic);
            validator.Number(weapon.Ap, $"{field}.ap", -MaxCharacteristic, 0);
            validator.Number(weapon.Damage, $"{field}.damage", 1, MaxCharacteristic);
        }
    }
}
