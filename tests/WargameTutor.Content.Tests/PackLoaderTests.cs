using System.Numerics;
using WargameTutor.Rules;

namespace WargameTutor.Content.Tests;

public class PackLoaderTests
{
    private const string Manifest = """
        { "formatVersion": 1, "id": "test", "name": "Test", "units": ["unit.json"] }
        """;

    private const string UnitJson = """
        {
          "formatVersion": 1, "id": "squad", "name": "Squad", "keywords": ["infantry"],
          "models": [{
            "count": 2, "baseMm": 32, "toughness": 3, "save": 5, "invulnerable": 4, "wounds": 1,
            "weapons": ["rifle"]
          }],
          "weapons": [{
            "id": "rifle", "name": "Rifle", "rangeInches": 24, "attacks": 2,
            "skill": 4, "strength": 5, "ap": -1, "damage": 3
          }]
        }
        """;

    [Fact]
    public async Task LoadAsync_ShouldMapEveryUnitField()
    {
        var unit = Assert.Single((await LoadValidAsync()).Units);

        Assert.Equal(("squad", "Squad", 2), (unit.Id, unit.Name, unit.ModelCount));
        Assert.Equal("infantry", Assert.Single(unit.Keywords));
        Assert.Equal(new ModelProfile(3, 5, 4, 1, 32f), unit.Profile);
        Assert.Equal(
            new WeaponDefinition("Rifle", new WeaponProfile("rifle", 24, 2, 4, 5, -1, 3)),
            Assert.Single(unit.Weapons)
        );
    }

    [Theory]
    [InlineData("\"save\": 5", "\"save\": 7", "$.models[0].save")]
    [InlineData("\"save\": 5, ", "", "$.models[0].save")]
    [InlineData("\"invulnerable\": 4", "\"invulnerable\": 1", "$.models[0].invulnerable")]
    [InlineData("\"count\": 2", "\"count\": 0", "$.models[0].count")]
    [InlineData("\"count\": 2", "\"count\": 1000000", "$.models[0].count")]
    [InlineData("\"baseMm\": 32", "\"baseMm\": 0", "$.models[0].baseMm")]
    [InlineData("[\"rifle\"]", "[\"spoon\"]", "$.models[0].weapons[0]")]
    [InlineData("[\"rifle\"]", "[\"rifle\", \"rifle\"]", "$.models[0].weapons[1]")]
    [InlineData("[\"rifle\"]", "[null]", "$.models[0].weapons[0]")]
    [InlineData("\"ap\": -1", "\"ap\": 1", "$.weapons[0].ap")]
    [InlineData("\"skill\": 4", "\"skill\": \"4+\"", "$.weapons[0].skill")]
    [InlineData("\"formatVersion\": 1", "\"formatVersion\": 2", "$.formatVersion")]
    [InlineData("\"name\": \"Squad\"", "\"name\": \" \"", "$.name")]
    [InlineData("[\"infantry\"]", "[null]", "$.keywords[0]")]
    public async Task LoadAsync_ShouldNameFileAndField_WhenUnitIsInvalid(
        string original,
        string replacement,
        string expectedField
    )
    {
        var error = Assert.Single(
            await LoadInvalidAsync(Manifest, UnitJson.Replace(original, replacement))
        );

        Assert.Equal(("unit.json", expectedField), (error.File, error.Field));
    }

    [Theory]
    [InlineData("\"damage\": 3", "\"damage\": 3, \"damge\": 1")]
    [InlineData("\"damage\": 3", "\"damage\": 3, \"damage\": 1")]
    public async Task LoadAsync_ShouldRejectUnknownAndDuplicateFields(
        string original,
        string replacement
    )
    {
        var errors = await LoadInvalidAsync(Manifest, UnitJson.Replace(original, replacement));

        Assert.Equal("unit.json", Assert.Single(errors).File);
    }

    [Fact]
    public async Task LoadAsync_ShouldReportEveryProblem()
    {
        var unit = UnitJson
            .Replace("\"wounds\": 1", "\"wounds\": 0")
            .Replace("\"damage\": 3", "\"damage\": 0");

        var errors = await LoadInvalidAsync(Manifest, unit);

        Assert.Equal(
            ["$.models[0].wounds", "$.weapons[0].damage"],
            errors.Select(error => error.Field).Order()
        );
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[null]")]
    [InlineData("[{}, {}]")]
    public async Task LoadAsync_ShouldRequireExactlyOneModelGroup(string models)
    {
        var unit = $$"""
            {
              "formatVersion": 1, "id": "squad", "name": "Squad",
              "models": {{models}}, "weapons": []
            }
            """;

        Assert.Equal("$.models", Assert.Single(await LoadInvalidAsync(Manifest, unit)).Field);
    }

    [Theory]
    [InlineData("../secret.json")]
    [InlineData("/etc/unit.json")]
    [InlineData("units/../../unit.json")]
    [InlineData("https://example.com/unit.json")]
    [InlineData("%2e%2e/unit.json")]
    public async Task LoadAsync_ShouldNotReadFilesOutsideThePack(string path)
    {
        var read = new List<string>();

        var result = await PackLoader.LoadAsync(
            (file, _) =>
            {
                read.Add(file);
                return Task.FromResult<string?>(Manifest.Replace("unit.json", path));
            }
        );

        Assert.IsType<PackLoadResult.Invalid>(result);
        Assert.Equal([PackLoader.ManifestFile], read);
    }

    [Fact]
    public async Task LoadAsync_ShouldReportMissingUnitFile()
    {
        var error = Assert.Single(await LoadInvalidAsync(Manifest, null));

        Assert.Equal(new ContentError("unit.json", "$", "file not found"), error);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    [InlineData("{ not json")]
    public async Task LoadAsync_ShouldReportUnreadableManifest(string? manifest)
    {
        var error = Assert.Single(await LoadInvalidAsync(manifest, UnitJson));

        Assert.Equal(PackLoader.ManifestFile, error.File);
    }

    [Fact]
    public async Task LoadAsync_ShouldRejectDuplicateUnitIds()
    {
        var manifest = Manifest.Replace("\"unit.json\"", "\"unit.json\", \"copy.json\"");

        var error = Assert.Single(await LoadInvalidAsync(manifest, UnitJson));

        Assert.Equal(("copy.json", "$.id"), (error.File, error.Field));
    }

    [Fact]
    public async Task Deploy_ShouldCreateFullStrengthUnitAtThePositions()
    {
        var definition = Assert.Single((await LoadValidAsync()).Units);

        var unit = definition.Deploy("alpha", Side.Player, [Vector2.Zero, Vector2.One]);

        Assert.Equal("alpha", unit.Id);
        Assert.Equal(
            [new Model(1, Vector2.Zero, 1), new Model(2, Vector2.One, 1)],
            unit.Models.AsEnumerable()
        );
    }

    [Fact]
    public async Task Deploy_ShouldThrow_WhenPositionCountDiffers()
    {
        var definition = Assert.Single((await LoadValidAsync()).Units);

        Assert.Throws<ArgumentException>(() =>
            definition.Deploy("alpha", Side.Player, [Vector2.Zero])
        );
    }

    private static async Task<Pack> LoadValidAsync() =>
        Assert.IsType<PackLoadResult.Loaded>(await LoadAsync(Manifest, UnitJson)).Pack;

    private static async Task<IReadOnlyList<ContentError>> LoadInvalidAsync(
        string? manifest,
        string? unit
    ) => Assert.IsType<PackLoadResult.Invalid>(await LoadAsync(manifest, unit)).Errors;

    private static Task<PackLoadResult> LoadAsync(string? manifest, string? unit) =>
        PackLoader.LoadAsync(
            (path, _) => Task.FromResult(path == PackLoader.ManifestFile ? manifest : unit)
        );
}
