using Yaeger.Diagnostics;

namespace Yaeger.Tests.Diagnostics;

public class DebugDumpScheduleTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Parse_ShouldReturnNull_WhenNothingIsRequested(string? value)
    {
        Assert.Null(DebugDumpSchedule.Parse(value));
    }

    [Theory]
    [InlineData("out", "out", DebugDumpSchedule.DefaultFrame)]
    [InlineData("out@frame:120", "out", 120)]
    [InlineData("a@b/out", "a@b/out", DebugDumpSchedule.DefaultFrame)]
    [InlineData("a@frame:x/out@frame:3", "a@frame:x/out", 3)]
    public void Parse_ShouldReadDirectoryAndFrame(string value, string directory, int frame)
    {
        Assert.Equal(new DebugDumpSchedule(directory, frame), DebugDumpSchedule.Parse(value));
    }

    [Theory]
    [InlineData("@frame:5")]
    [InlineData("out@frame:")]
    [InlineData("out@frame:0")]
    [InlineData("out@frame:-1")]
    [InlineData("out@frame:soon")]
    public void Parse_ShouldThrow_WhenRequestIsMalformed(string value)
    {
        Assert.Throws<FormatException>(() => DebugDumpSchedule.Parse(value));
    }
}
