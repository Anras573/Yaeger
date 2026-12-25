namespace WargameTutor.Content.Tests;

public class LessonTextTests
{
    [Theory]
    [InlineData("0", "0 shots hit")]
    [InlineData("1", "1 shot hit")]
    [InlineData("2", "2 shots hit")]
    public void Format_ShouldChooseSingularOrPlural(string hits, string expected)
    {
        var text = LessonText.TryParse("{hits:shot|shots} hit")!;

        Assert.Equal(expected, text.Format(new Dictionary<string, string> { ["hits"] = hits }));
    }

    [Theory]
    [InlineData("{hits")]
    [InlineData("hits}")]
    [InlineData("{}")]
    [InlineData("{hits:shot}")]
    public void TryParse_ShouldRejectBrokenPlaceholders(string template)
    {
        Assert.Null(LessonText.TryParse(template));
    }
}
