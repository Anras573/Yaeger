namespace WargameTutor.Content.Tests;

/// <summary>Breaks the shipped lesson in one place at a time.</summary>
public class LessonLoadingTests
{
    private const string LessonPath = "lessons/first-shot.json";

    [Theory]
    [InlineData("\"board\": [44, 30]", "\"board\": [44]", "$.board")]
    [InlineData("\"unit\": \"militia\"", "\"unit\": \"nobody\"", "$.scenes[0].units[0].unit")]
    [InlineData("\"side\": \"player\"", "\"side\": \"mine\"", "$.scenes[0].units[0].side")]
    [InlineData("[[4, 11], ", "[", "$.scenes[0].units[0].positions")]
    [InlineData("[4, 11]", "[4, 31]", "$.scenes[0].units[0].positions[0]")]
    [InlineData("\"dice\": [4", "\"dice\": [7", "$.scenes[0].dice[0]")]
    [InlineData("2, 6, 4]", "2, 6]", "$.scenes[0].dice")]
    [InlineData("2, 6, 4]", "2, 6, 4, 1]", "$.scenes[0].dice")]
    [InlineData("2, 6, 4]", "6, 6, 6]", "$.scenes[0].dice")]
    [InlineData("\"type\": \"explain\"", "\"type\": \"sing\"", "$.scenes[0].steps[0].type")]
    [InlineData(
        "\"shooter\": \"squad\"",
        "\"shooter\": \"raiders\"",
        "$.scenes[0].steps[1].shooter"
    )]
    [InlineData("\"weapon\": \"rifle\"", "\"weapon\": \"spoon\"", "$.scenes[0].steps[1].weapon")]
    [InlineData("\"stage\": \"hit\"", "\"stage\": \"wound\"", "$.scenes[0].steps[2]")]
    [InlineData("reach {range} inches", "reach {hits} inches", "$.scenes[0].steps[1].text")]
    [InlineData("reach {range} inches", "reach {range inches", "$.scenes[0].steps[1].text")]
    public async Task LoadAsync_ShouldNameTheField_WhenLessonIsBroken(
        string original,
        string replacement,
        string expectedField
    )
    {
        var error = Assert.Single(await LoadBrokenAsync(original, replacement));

        Assert.Equal((LessonPath, expectedField), (error.File, error.Field));
    }

    [Fact]
    public async Task LoadAsync_ShouldRequireExactlyOneLegalTarget()
    {
        // Brings the out-of-range unit close enough to be a second legal target.
        var error = Assert.Single(
            await LoadBrokenAsync(
                "[[40, 12], [40, 15], [40, 18]]",
                "[[24, 12], [24, 15], [24, 18]]"
            )
        );

        Assert.Equal("$.scenes[0].steps[1]", error.Field);
    }

    [Fact]
    public async Task LoadAsync_ShouldRequireWordingForEarlyEnd_WhenDiceAreRandom()
    {
        var errors = await LoadBrokenAsync(
            "\"dice\": [4, 2, 6, 1, 5, 3, 4, 1, 5, 2, 3, 1, 5, 6, 2, 2, 6, 4],",
            ""
        );

        Assert.Equal(
            ["$.scenes[0].steps[3].none", "$.scenes[0].steps[5].none", "$.scenes[0].steps[7].none"],
            errors.Select(error => error.Field)
        );
    }

    private static async Task<IReadOnlyList<ContentError>> LoadBrokenAsync(
        string original,
        string replacement
    )
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Packs", "training");
        var result = await PackLoader.LoadAsync(
            async (path, token) =>
            {
                var json = await File.ReadAllTextAsync(Path.Combine(root, path), token);
                return path == LessonPath ? ReplaceFirst(json, original, replacement) : json;
            }
        );
        return Assert.IsType<PackLoadResult.Invalid>(result).Errors;
    }

    private static string ReplaceFirst(string text, string original, string replacement)
    {
        var index = text.IndexOf(original, StringComparison.Ordinal);
        Assert.True(index >= 0, $"The lesson does not contain: {original}");
        return text.Remove(index, original.Length).Insert(index, replacement);
    }
}
