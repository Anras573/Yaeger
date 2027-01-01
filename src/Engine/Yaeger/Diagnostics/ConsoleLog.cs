using System.Globalization;
using System.Text;

namespace Yaeger.Diagnostics;

/// <summary>
/// Remembers what is printed to the console, so a debug dump can include it. Each line is stamped
/// with the time and the frame it was printed in.
/// </summary>
/// <remarks>
/// The first and the last lines are kept and the middle is dropped. A message printed every frame
/// would otherwise push out the startup warnings that often explain it.
/// </remarks>
internal sealed class ConsoleLog
{
    internal const int MaxFirstLines = 500;
    internal const int MaxLastLines = 1500;
    internal const int MaxLineLength = 4000;

    private readonly Lock _lock = new();
    private readonly List<Line> _firstLines = [];
    private readonly Queue<Line> _lastLines = [];
    private readonly StringBuilder _unfinishedOutput = new();
    private readonly StringBuilder _unfinishedError = new();
    private int _omittedCount;

    /// <summary>The frame that lines are stamped with.</summary>
    internal int Frame { get; set; }

    /// <summary>Starts recording the console. Everything is still printed as before.</summary>
    internal static ConsoleLog Attach()
    {
        var log = new ConsoleLog();
        Console.SetOut(log.Record(Console.Out, isError: false));
        Console.SetError(log.Record(Console.Error, isError: true));
        return log;
    }

    /// <summary>Returns a writer that records what is written and passes it on.</summary>
    internal TextWriter Record(TextWriter target, bool isError) =>
        new RecordingWriter(this, target, isError);

    /// <summary>The recorded lines, oldest first, including one that is not finished yet.</summary>
    internal string Serialize()
    {
        lock (_lock)
        {
            var text = new StringBuilder();
            foreach (var line in _firstLines)
                text.AppendLine(line.ToString());
            if (_omittedCount > 0)
            {
                text.AppendLine(
                    CultureInfo.InvariantCulture,
                    $"... {_omittedCount} lines left out ..."
                );
            }
            foreach (var line in _lastLines)
                text.AppendLine(line.ToString());
            foreach (var isError in (ReadOnlySpan<bool>)[false, true])
            {
                if (GetUnfinished(isError).Length > 0)
                    text.AppendLine(CreateLine(isError).ToString());
            }
            return text.ToString();
        }
    }

    /// <summary>The latest different messages printed as errors, oldest first.</summary>
    internal IReadOnlyList<string> GetLatestErrors(int maxCount)
    {
        lock (_lock)
        {
            return _firstLines
                .Concat(_lastLines)
                .Where(line => line.IsError && !string.IsNullOrWhiteSpace(line.Text))
                .Select(line => line.Text)
                .Reverse()
                .Distinct()
                .Take(maxCount)
                .Reverse()
                .ToList();
        }
    }

    private void Append(ReadOnlySpan<char> text, bool isError)
    {
        lock (_lock)
        {
            var unfinished = GetUnfinished(isError);
            while (text.IndexOf('\n') is >= 0 and var end)
            {
                AppendLimited(unfinished, text[..end]);
                Add(CreateLine(isError));
                unfinished.Clear();
                text = text[(end + 1)..];
            }
            AppendLimited(unfinished, text);
        }

        static void AppendLimited(StringBuilder line, ReadOnlySpan<char> text) =>
            line.Append(text[..Math.Min(text.Length, MaxLineLength - line.Length)]);
    }

    private void Add(Line line)
    {
        if (_firstLines.Count < MaxFirstLines)
        {
            _firstLines.Add(line);
            return;
        }

        _lastLines.Enqueue(line);
        if (_lastLines.Count > MaxLastLines)
        {
            _lastLines.Dequeue();
            _omittedCount++;
        }
    }

    private StringBuilder GetUnfinished(bool isError) =>
        isError ? _unfinishedError : _unfinishedOutput;

    private Line CreateLine(bool isError) =>
        new(DateTime.UtcNow, Frame, isError, GetUnfinished(isError).ToString().TrimEnd('\r'));

    private readonly record struct Line(DateTime TimeUtc, int Frame, bool IsError, string Text)
    {
        public override string ToString() =>
            string.Create(
                CultureInfo.InvariantCulture,
                $"{TimeUtc:HH:mm:ss.fff} frame {Frame} {(IsError ? "err" : "out")}| {Text}"
            );
    }

    // Every other TextWriter overload ends up in one of these.
    private sealed class RecordingWriter(ConsoleLog log, TextWriter target, bool isError)
        : TextWriter(target.FormatProvider)
    {
        public override Encoding Encoding => target.Encoding;

        // Recorded before printing, so a closed or broken console doesn't lose the message.
        public override void Write(char value)
        {
            log.Append([value], isError);
            target.Write(value);
        }

        public override void Write(string? value)
        {
            log.Append(value, isError);
            target.Write(value);
        }

        public override void Write(char[] buffer, int index, int count)
        {
            log.Append(buffer.AsSpan(index, count), isError);
            target.Write(buffer, index, count);
        }

        public override void Write(ReadOnlySpan<char> buffer)
        {
            log.Append(buffer, isError);
            target.Write(buffer);
        }

        // In one call, so that lines printed by several threads stay whole.
        public override void WriteLine(string? value) => Write(value + target.NewLine);

        public override void Flush() => target.Flush();
    }
}
