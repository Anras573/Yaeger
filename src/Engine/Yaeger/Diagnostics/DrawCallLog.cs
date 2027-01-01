using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Yaeger.ECS;

namespace Yaeger.Diagnostics;

/// <summary>One OpenGL draw call.</summary>
/// <param name="Renderer">The class that issued it.</param>
/// <param name="Primitives">Triangles, or lines if <paramref name="IsLines"/>, per instance.</param>
/// <param name="Instances">How many copies it drew.</param>
/// <param name="Texture">The texture's path; empty for a flat colour, <c>null</c> if not known.</param>
/// <param name="MeshId">The <c>MeshHandle</c> id, or 0 if it drew no registered mesh.</param>
internal readonly record struct DrawCall(
    string Renderer,
    int Primitives,
    int Instances = 1,
    string? Texture = null,
    int MeshId = 0,
    bool IsLines = false
);

/// <summary>
/// Remembers the draw calls of the current and the previous frame, so a debug dump can list them in
/// order. Renderers report to <see cref="Record"/>, which does nothing until a log is attached.
/// </summary>
internal sealed class DrawCallLog
{
    // Bounds the memory used if a game never ends a frame.
    internal const int MaxDrawCalls = 10_000;

    // Shared, because renderers have only the OpenGL context in common and games shouldn't have to
    // connect each one. Drawing happens on one thread.
    private static DrawCallLog? _attached;

    // A crash on another thread is written while the game may still be drawing.
    private readonly Lock _lock = new();
    private Frame _current = new() { Number = 1 };
    private Frame _previous = new();

    /// <summary>Starts recording what the engine's renderers draw.</summary>
    internal static DrawCallLog Attach() => _attached = new DrawCallLog();

    internal static void Record(DrawCall drawCall) => _attached?.Add(drawCall);

    internal void Add(DrawCall drawCall)
    {
        lock (_lock)
        {
            if (_current.DrawCalls.Count < MaxDrawCalls)
                _current.DrawCalls.Add(drawCall);
            else
                _current.OmittedCount++;
        }
    }

    internal void EndFrame()
    {
        lock (_lock)
        {
            // Swapped rather than replaced, so that recording allocates nothing once warmed up.
            var next = _previous;
            next.Number = _current.Number + 1;
            next.DrawCalls.Clear();
            next.OmittedCount = 0;
            _previous = _current;
            _current = next;
        }
    }

    /// <summary>Writes a frame's draw calls as JSON, one per line, in the order they were made.</summary>
    /// <param name="isCrash">
    /// Whether the game crashed. If nothing was drawn yet in the crashed frame, the one before it is
    /// written instead.
    /// </param>
    internal string Serialize(bool isCrash)
    {
        var frame = CopyFrame(isCrash);
        var json = new StringBuilder();
        json.Append(
            CultureInfo.InvariantCulture,
            $"{{\n\"frame\": {frame.Number},\n\"count\": {frame.TotalCount},\n\"drawCalls\": ["
        );
        if (frame.DrawCalls.Count > 0)
        {
            var lines = frame.DrawCalls.Select(call =>
                Describe(call).ToJsonString(WorldDump.JsonOptions)
            );
            json.Append('\n').AppendJoin(",\n", lines).Append('\n');
        }
        return json.Append("]\n}\n").ToString();
    }

    /// <summary>Counts for the summary: the total, then each renderer's share.</summary>
    internal IReadOnlyList<string> Summarize(bool isCrash)
    {
        var frame = CopyFrame(isCrash);
        var lines = new List<string>
        {
            frame.TotalCount == 0
                ? $"nothing was drawn in frame {frame.Number}"
                : $"{frame.TotalCount} in frame {frame.Number}",
        };
        lines.AddRange(
            frame
                .DrawCalls.GroupBy(call => (call.Renderer, call.IsLines))
                .OrderByDescending(group => group.Count())
                .Select(group =>
                    $"{group.Count()} by {group.Key.Renderer}: "
                    + $"{group.Sum(call => (long)call.Primitives * call.Instances)} "
                    + (group.Key.IsLines ? "lines" : "triangles")
                )
        );
        return lines;
    }

    private Frame CopyFrame(bool isCrash)
    {
        lock (_lock)
        {
            var frame = isCrash && _current.DrawCalls.Count == 0 ? _previous : _current;
            return new Frame
            {
                Number = frame.Number,
                DrawCalls = [.. frame.DrawCalls],
                OmittedCount = frame.OmittedCount,
            };
        }
    }

    private static JsonObject Describe(DrawCall call)
    {
        var result = new JsonObject { ["renderer"] = call.Renderer };
        if (call.MeshId != 0)
            result["mesh"] = call.MeshId;
        if (call.Texture is not null)
            result["texture"] = call.Texture;
        result[call.IsLines ? "lines" : "triangles"] = call.Primitives;
        if (call.Instances != 1)
            result["instances"] = call.Instances;
        return result;
    }

    private sealed class Frame
    {
        public int Number { get; set; }
        public List<DrawCall> DrawCalls { get; init; } = [];
        public int OmittedCount { get; set; }
        public int TotalCount => DrawCalls.Count + OmittedCount;
    }
}
