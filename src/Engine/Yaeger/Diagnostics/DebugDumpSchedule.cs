using System.Globalization;

namespace Yaeger.Diagnostics;

/// <summary>A dump requested up front through the <c>YAEGER_DUMP</c> environment variable.</summary>
internal sealed record DebugDumpSchedule(string Directory, int Frame)
{
    // Late enough for the opening frames' loading and transitions to have settled.
    internal const int DefaultFrame = 60;

    private const string FrameMarker = "@frame:";

    /// <summary>Parses <c>&lt;directory&gt;</c> or <c>&lt;directory&gt;@frame:&lt;n&gt;</c>.</summary>
    /// <returns><c>null</c> when <paramref name="value"/> is empty, i.e. no dump was requested.</returns>
    /// <exception cref="FormatException">The value has no directory or an invalid frame.</exception>
    internal static DebugDumpSchedule? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var markerIndex = value.LastIndexOf(FrameMarker, StringComparison.Ordinal);
        if (markerIndex < 0)
            return new DebugDumpSchedule(value, DefaultFrame);

        var directory = value[..markerIndex];
        var frameText = value[(markerIndex + FrameMarker.Length)..];
        if (
            string.IsNullOrWhiteSpace(directory)
            || !int.TryParse(
                frameText,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var frame
            )
            || frame < 1
        )
        {
            throw new FormatException(
                $"'{value}' is not a valid debug dump request. Expected '<directory>' or "
                    + $"'<directory>{FrameMarker}<n>' with n of at least 1."
            );
        }

        return new DebugDumpSchedule(directory, frame);
    }
}
