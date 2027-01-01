using Yaeger.Diagnostics;

namespace Yaeger.Tests.Diagnostics;

public class ConsoleLogTests
{
    private static string[] ReadLines(ConsoleLog log) =>
        log.Serialize().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void Record_ShouldPassEverythingOnUnchanged()
    {
        var target = new StringWriter();
        var expected = new StringWriter();
        var writer = new ConsoleLog().Record(target, isError: false);

        foreach (var output in (TextWriter[])[writer, expected])
        {
            output.Write('a');
            output.Write("b {0}", 1);
            output.Write(2.5f);
            output.Write("cd".ToCharArray());
            output.Write("ef".AsSpan());
            output.WriteLine();
            output.WriteLine("line");
            output.WriteLine((string?)null);
            output.WriteLine(true);
        }

        Assert.Equal(expected.ToString(), target.ToString());
    }

    [Fact]
    public void Serialize_ShouldStampLinesWithFrameAndStream()
    {
        var log = new ConsoleLog();
        log.Record(TextWriter.Null, isError: false).WriteLine("loaded");
        log.Frame = 42;
        log.Record(TextWriter.Null, isError: true).WriteLine("broken");

        var lines = ReadLines(log);

        Assert.Equal(2, lines.Length);
        Assert.EndsWith(" frame 0 out| loaded", lines[0]);
        Assert.EndsWith(" frame 42 err| broken", lines[1]);
    }

    [Fact]
    public void Serialize_ShouldJoinPiecesOfOneLine()
    {
        var log = new ConsoleLog();
        var output = log.Record(TextWriter.Null, isError: false);
        output.Write("load");
        log.Record(TextWriter.Null, isError: true).WriteLine("warning");
        output.Write("ing\r\nnext\n");

        var lines = ReadLines(log);

        Assert.Equal(3, lines.Length);
        Assert.EndsWith("| warning", lines[0]);
        Assert.EndsWith("| loading", lines[1]);
        Assert.EndsWith("| next", lines[2]);
    }

    [Fact]
    public void Serialize_ShouldIncludeUnfinishedLine()
    {
        var log = new ConsoleLog();
        log.Record(TextWriter.Null, isError: false).Write("loading level...");

        Assert.EndsWith("| loading level...", Assert.Single(ReadLines(log)));
    }

    [Fact]
    public void Serialize_ShouldKeepFirstAndLastLines_WhenThereAreTooMany()
    {
        var log = new ConsoleLog();
        var writer = log.Record(TextWriter.Null, isError: false);
        const int kept = ConsoleLog.MaxFirstLines + ConsoleLog.MaxLastLines;
        for (var i = 1; i <= kept + 7; i++)
            writer.WriteLine($"line {i}");

        var lines = ReadLines(log);

        Assert.Equal(kept + 1, lines.Length);
        Assert.EndsWith("| line 1", lines[0]);
        Assert.Equal("... 7 lines left out ...", lines[ConsoleLog.MaxFirstLines]);
        Assert.EndsWith($"| line {kept + 7}", lines[^1]);
    }

    [Fact]
    public void Serialize_ShouldCutOffVeryLongLine()
    {
        var log = new ConsoleLog();
        var writer = log.Record(TextWriter.Null, isError: false);
        writer.Write(new string('x', ConsoleLog.MaxLineLength));
        writer.WriteLine("more");
        writer.WriteLine("next");

        var lines = ReadLines(log);

        Assert.Equal(ConsoleLog.MaxLineLength, lines[0].Count(character => character == 'x'));
        Assert.EndsWith("| next", lines[1]);
    }

    [Fact]
    public void GetLatestErrors_ShouldReturnLatestDifferentErrorsInOrder()
    {
        var log = new ConsoleLog();
        log.Record(TextWriter.Null, isError: false).WriteLine("not an error");
        var error = log.Record(TextWriter.Null, isError: true);
        foreach (var message in (string[])["first", "second", "third", "second"])
            error.WriteLine(message);

        Assert.Equal(["third", "second"], log.GetLatestErrors(2));
    }

    [Fact]
    public async Task Record_ShouldKeepLinesWhole_WhenThreadsPrintAtOnce()
    {
        var log = new ConsoleLog();
        var writers = Enumerable
            .Range(0, 4)
            .Select(id =>
                Task.Run(() =>
                {
                    var writer = log.Record(TextWriter.Null, isError: false);
                    for (var i = 0; i < 100; i++)
                        writer.WriteLine($"thread {id}");
                })
            );

        await Task.WhenAll(writers);

        var lines = ReadLines(log);
        Assert.Equal(400, lines.Length);
        Assert.All(lines, line => Assert.Matches(@"\| thread \d$", line));
    }
}
