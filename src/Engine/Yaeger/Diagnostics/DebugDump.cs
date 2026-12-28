using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Silk.NET.OpenGL;
using Yaeger.ECS;
using Yaeger.Graphics;
using Yaeger.Platform;
using Yaeger.Rendering;
using Yaeger.Windowing;

namespace Yaeger.Diagnostics;

/// <summary>
/// Writes a folder describing the running game at one moment — a screenshot, every entity and
/// component, and frame/OpenGL details — so a person or a coding agent can debug from files.
/// </summary>
/// <remarks>
/// Call <see cref="AfterRender"/> last in <see cref="Window.OnRender"/>, and bind a key to
/// <see cref="Request"/>. Setting the <c>YAEGER_DUMP</c> environment variable to
/// <c>&lt;directory&gt;</c> or <c>&lt;directory&gt;@frame:&lt;n&gt;</c> dumps that frame (default
/// 60) straight into the directory and then closes the window. See docs/debug-dumps.md.
/// </remarks>
public sealed class DebugDump
{
    private const string EnvironmentVariable = "YAEGER_DUMP";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly Window _window;
    private readonly World _world;
    private readonly string _outputDirectory;
    private DebugDumpSchedule? _schedule;
    private bool _isRequested;
    private int _frame;
    private double _elapsedSeconds;
    private double _lastFrameSeconds;

    /// <param name="window">The window whose frame is captured.</param>
    /// <param name="world">The world whose entities are written.</param>
    /// <param name="outputDirectory">
    /// Where <see cref="Request"/> creates its timestamped folders, relative to the current
    /// directory. Not used by <c>YAEGER_DUMP</c>, which names its own directory.
    /// </param>
    /// <exception cref="FormatException"><c>YAEGER_DUMP</c> is set to an invalid value.</exception>
    public DebugDump(Window window, World world, string outputDirectory = "dumps")
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(world);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputDirectory);

        _window = window;
        _world = world;
        _outputDirectory = outputDirectory;
        _schedule = DebugDumpSchedule.Parse(
            Environment.GetEnvironmentVariable(EnvironmentVariable)
        );
    }

    /// <summary>
    /// Asks for a dump of the current frame. It is written by the next <see cref="AfterRender"/>,
    /// because the framebuffer is only complete once the frame has been drawn.
    /// </summary>
    public void Request() => _isRequested = true;

    /// <summary>
    /// Counts the frame and writes any dump that is due. Call last in
    /// <see cref="Window.OnRender"/> with that event's delta.
    /// </summary>
    public void AfterRender(double deltaSeconds)
    {
        _frame++;
        _elapsedSeconds += deltaSeconds;
        _lastFrameSeconds = deltaSeconds;

        if (_isRequested)
        {
            _isRequested = false;
            var name =
                "dump-"
                + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            CaptureAndReport(Path.Combine(_outputDirectory, name));
        }

        if (_schedule is { } schedule && _frame >= schedule.Frame)
        {
            _schedule = null;
            CaptureAndReport(schedule.Directory);
            _window.Close();
        }
    }

    /// <summary>
    /// Writes a dump into <paramref name="directory"/>, creating it if needed and replacing any
    /// earlier dump there. Call it once the frame has been drawn.
    /// </summary>
    /// <returns>
    /// One message per part that could not be written; empty when the dump is complete. The other
    /// parts are still written, and the same messages appear in <c>summary.md</c>.
    /// </returns>
    public IReadOnlyList<string> Capture(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Directory.CreateDirectory(directory);

        var problems = new List<string>();
        // Diagnostics go first so the pending OpenGL error is the game's, not the screenshot's.
        WritePart("diagnostics.json", path => File.WriteAllText(path, DescribeRuntime()));
        WritePart("world.json", path => File.WriteAllText(path, WorldDump.Serialize(_world)));
        WritePart("screenshot.png", path => ScreenshotCapture.SaveFramebufferPng(_window, path));
        // Last, because it lists what went wrong with the others.
        WritePart("summary.md", path => File.WriteAllText(path, DescribeDump(problems)));
        return problems;

        void WritePart(string fileName, Action<string> write)
        {
            var path = Path.Combine(directory, fileName);
            try
            {
                // Otherwise a failed part would leave an older dump's file looking current.
                File.Delete(path);
                write(path);
            }
            catch (Exception ex)
            {
                // The game is often already misbehaving when it is dumped, so one failing part
                // must not cost the others. It is reported in the summary and to the caller.
                problems.Add($"{fileName}: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    private void CaptureAndReport(string directory)
    {
        var fullPath = Path.GetFullPath(directory);
        try
        {
            foreach (var problem in Capture(fullPath))
                Console.Error.WriteLine($"Yaeger: debug dump is incomplete: {problem}");
            Console.WriteLine($"Yaeger: debug dump written to {fullPath}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // An unwritable folder shouldn't end the session someone is trying to debug.
            Console.Error.WriteLine($"Yaeger: debug dump to {fullPath} failed: {ex.Message}");
        }
    }

    private string DescribeRuntime()
    {
        var gl = _window.Gl;
        var size = _window.Size;
        return new JsonObject
        {
            ["capturedAtUtc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            ["frame"] = _frame,
            ["elapsedSeconds"] = _elapsedSeconds,
            ["lastFrameSeconds"] = _lastFrameSeconds,
            ["window"] = new JsonObject
            {
                ["title"] = _window.Title,
                ["width"] = size.X,
                ["height"] = size.Y,
                ["pixelRatio"] = _window.PixelRatio,
            },
            // The render systems draw through the first camera found, so with several cameras this
            // says which one the screenshot was taken through.
            ["activeCamera2D"] = FindFirstEntity<Camera2D>(),
            ["activeCamera3D"] = FindFirstEntity<Camera3D>(),
            ["openGl"] = new JsonObject
            {
                ["vendor"] = gl.GetStringS(StringName.Vendor),
                ["renderer"] = gl.GetStringS(StringName.Renderer),
                ["version"] = gl.GetStringS(StringName.Version),
                ["pendingError"] = gl.GetError().ToString(),
            },
            ["audioSilent"] = _window.AudioContext.IsSilent,
            ["runtime"] = RuntimeInformation.FrameworkDescription,
            ["os"] = RuntimeInformation.OSDescription,
        }.ToJsonString(JsonOptions);
    }

    private int? FindFirstEntity<T>()
        where T : struct
    {
        foreach (var (entity, _) in _world.GetStore<T>())
            return entity.Id;
        return null;
    }

    private string DescribeDump(List<string> problems)
    {
        var summary = new StringBuilder();
        summary.AppendLine("# Yaeger debug dump").AppendLine();
        summary.AppendLine(
            CultureInfo.InvariantCulture,
            $"Frame {_frame}, {_elapsedSeconds:F2} s after start, {_world.Entities.Count()} entities."
        );
        summary.AppendLine();
        summary.AppendLine("- `screenshot.png`: the frame as drawn");
        summary.AppendLine(
            "- `world.json`: every entity and component, one entity per line; search for `\"id\":5,` or a tag"
        );
        summary.AppendLine("- `diagnostics.json`: frame timing, window, active cameras, OpenGL");

        AppendSection("Possible problems", WorldInspection.FindProblems(_world));
        AppendSection(
            "In view",
            WorldInspection.DescribeView(_world, ((IViewport)_window).AspectRatio)
        );
        AppendSection("Parts that could not be written", problems);
        return summary.ToString();

        void AppendSection(string title, IReadOnlyList<string> lines)
        {
            if (lines.Count == 0)
                return;
            summary
                .AppendLine()
                .AppendLine(CultureInfo.InvariantCulture, $"## {title}")
                .AppendLine();
            foreach (var line in lines)
                summary.AppendLine(CultureInfo.InvariantCulture, $"- {line}");
        }
    }
}
