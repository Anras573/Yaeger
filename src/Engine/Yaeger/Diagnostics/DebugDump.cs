using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Silk.NET.OpenGL;
using Yaeger.ECS;
using Yaeger.Graphics;
using Yaeger.Physics;
using Yaeger.Physics.Systems;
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
/// 60) straight into the directory and then closes the window. An unhandled exception writes a dump
/// too. Crashes and console output are only recorded from construction onwards, so construct this
/// early. See docs/debug-dumps.md.
/// </remarks>
public sealed class DebugDump
{
    private const string EnvironmentVariable = "YAEGER_DUMP";
    private const int MaxErrorsInSummary = 10;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly Window _window;
    private readonly World _world;
    private readonly string _outputDirectory;
    private readonly int _windowThreadId = Environment.CurrentManagedThreadId;
    private readonly ConsoleLog _log;
    private readonly DrawCallLog _drawCalls;
    private bool _isClosing;
    private DebugDumpSchedule? _schedule;
    private bool _isRequested;
    private int _frame;
    private double _elapsedSeconds;
    private double _lastFrameSeconds;

    /// <param name="window">The window whose frame is captured.</param>
    /// <param name="world">The world whose entities are written.</param>
    /// <param name="outputDirectory">
    /// Where <see cref="Request"/> and crashes create their timestamped folders, relative to the current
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

        _log = ConsoleLog.Attach();
        _drawCalls = DrawCallLog.Attach();
        _window.OnClosing += () => _isClosing = true;
        // Raised where the exception was thrown, before any using or finally block has run, so the
        // world and window are still as the crash left them.
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            CaptureCrash(args.ExceptionObject);
    }

    /// <summary>
    /// The game's physics world, if it has one. Set it, or <see cref="CharacterControllers"/>, to
    /// include <c>physics.json</c>: every contact of the last step and what was done with it, and the
    /// pairs that overlap without one.
    /// </summary>
    public PhysicsWorld2D? Physics { get; set; }

    /// <summary>The game's character controllers, if it has any. See <see cref="Physics"/>.</summary>
    public CharacterControllerSystem? CharacterControllers { get; set; }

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
        WriteDueDumps();
        // What is printed or drawn from here on belongs to the next frame.
        _log.Frame = _frame + 1;
        _drawCalls.EndFrame();
    }

    private void WriteDueDumps()
    {
        if (_isRequested)
        {
            _isRequested = false;
            CaptureAndReport(CreateTimestampedPath("dump"));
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
    public IReadOnlyList<string> Capture(string directory) => Capture(directory, crash: null);

    private List<string> Capture(string directory, object? crash)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Directory.CreateDirectory(directory);

        var problems = new List<string>();
        // Diagnostics go first so the pending OpenGL error is the game's, not the screenshot's.
        WritePart("diagnostics.json", path => File.WriteAllText(path, DescribeRuntime()));
        WritePart("log.txt", path => File.WriteAllText(path, _log.Serialize()));
        WritePart("world.json", path => File.WriteAllText(path, WorldDump.Serialize(_world)));
        WritePart(
            "draw-calls.json",
            path => File.WriteAllText(path, _drawCalls.Serialize(crash is not null))
        );
        PhysicsInspection? physics = null;
        // Goes through WritePart even without physics, so that an earlier dump's file is removed.
        WritePart(
            "physics.json",
            path =>
            {
                if (Physics is null && CharacterControllers is null)
                    return;
                physics = new PhysicsInspection(_world, Physics, CharacterControllers);
                File.WriteAllText(path, physics.Serialize());
            }
        );
        WritePart("screenshot.png", path => SaveScreenshot(path, crash is not null));
        // Last, because it lists what went wrong with the others.
        WritePart(
            "summary.md",
            path => File.WriteAllText(path, DescribeDump(problems, physics, crash))
        );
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

    // OpenGL calls made on another thread, or after the context is gone, can take the process down
    // before the rest of the dump is written.
    private bool CanUseWindow =>
        !_isClosing && Environment.CurrentManagedThreadId == _windowThreadId;

    private void SaveScreenshot(string path, bool isCrash)
    {
        if (!CanUseWindow)
        {
            throw new InvalidOperationException(
                "the window can't be read from another thread or once it is closing."
            );
        }

        // A crash while drawing can leave an offscreen target bound. Nothing draws after a crash,
        // so there is no need to restore it.
        if (isCrash)
            _window.Gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, 0);
        ScreenshotCapture.SaveFramebufferPng(_window, path);
    }

    private string CreateTimestampedPath(string prefix)
    {
        var time = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        return Path.Combine(_outputDirectory, $"{prefix}-{time}");
    }

    private void CaptureCrash(object exception)
    {
        // An unattended run looks in the directory it named, so a crash before its frame goes there.
        var directory = _schedule?.Directory ?? CreateTimestampedPath("crash");
        CaptureAndReport(directory, exception);
    }

    private void CaptureAndReport(string directory, object? crash = null)
    {
        var fullPath = Path.GetFullPath(directory);
        try
        {
            foreach (var problem in Capture(fullPath, crash))
                Console.Error.WriteLine($"Yaeger: debug dump is incomplete: {problem}");
            Console.WriteLine($"Yaeger: debug dump written to {fullPath}");
        }
        catch (Exception ex)
            when (crash is not null || ex is IOException or UnauthorizedAccessException)
        {
            // An unwritable folder shouldn't end the session someone is trying to debug, and nothing
            // that fails here may hide the crash being reported.
            Console.Error.WriteLine($"Yaeger: debug dump to {fullPath} failed: {ex.Message}");
        }
    }

    private string DescribeRuntime()
    {
        var description = new JsonObject
        {
            ["capturedAtUtc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            ["frame"] = _frame,
            ["elapsedSeconds"] = _elapsedSeconds,
            ["lastFrameSeconds"] = _lastFrameSeconds,
            // The render systems draw through the first camera found, so with several cameras this
            // says which one the screenshot was taken through.
            ["activeCamera2D"] = FindFirstEntity<Camera2D>(),
            ["activeCamera3D"] = FindFirstEntity<Camera3D>(),
            ["audioSilent"] = _window.AudioContext.IsSilent,
            ["runtime"] = RuntimeInformation.FrameworkDescription,
            ["os"] = RuntimeInformation.OSDescription,
        };

        if (CanUseWindow)
        {
            var gl = _window.Gl;
            var size = _window.Size;
            description["window"] = new JsonObject
            {
                ["title"] = _window.Title,
                ["width"] = size.X,
                ["height"] = size.Y,
                ["pixelRatio"] = _window.PixelRatio,
            };
            description["openGl"] = new JsonObject
            {
                ["vendor"] = gl.GetStringS(StringName.Vendor),
                ["renderer"] = gl.GetStringS(StringName.Renderer),
                ["version"] = gl.GetStringS(StringName.Version),
                ["pendingError"] = gl.GetError().ToString(),
            };
        }

        return description.ToJsonString(JsonOptions);
    }

    private int? FindFirstEntity<T>()
        where T : struct
    {
        foreach (var (entity, _) in _world.GetStore<T>())
            return entity.Id;
        return null;
    }

    private string DescribeDump(List<string> problems, PhysicsInspection? physics, object? crash)
    {
        var summary = new StringBuilder();
        summary.AppendLine("# Yaeger debug dump").AppendLine();
        summary.AppendLine(
            CultureInfo.InvariantCulture,
            $"{(crash is null ? "Frame" : "Crashed after frame")} {_frame}, {_elapsedSeconds:F2} s after start, {_world.Entities.Count()} entities."
        );
        summary.AppendLine();
        summary.AppendLine(
            crash is null
                ? "- `screenshot.png`: the frame as drawn"
                : "- `screenshot.png`: what was in the window's buffer; may be half drawn or an earlier frame"
        );
        summary.AppendLine(
            "- `world.json`: every entity and component, one entity per line; search for `\"id\":5,` or a tag"
        );
        if (physics is not null)
        {
            summary.AppendLine(
                "- `physics.json`: contacts of the last physics update, and overlaps without one"
            );
        }
        summary.AppendLine("- `draw-calls.json`: what the engine drew, in order");
        summary.AppendLine("- `log.txt`: console output, each line with its UTC time and frame");
        summary.AppendLine("- `diagnostics.json`: frame timing, window, active cameras, OpenGL");

        if (crash is not null)
        {
            summary.AppendLine().AppendLine("## Crash").AppendLine();
            summary.AppendLine("```").AppendLine(crash.ToString()).AppendLine("```");
        }

        AppendSection("Possible problems", WorldInspection.FindProblems(_world));
        if (CanUseWindow)
        {
            AppendSection(
                "In view",
                WorldInspection.DescribeView(_world, ((IViewport)_window).AspectRatio)
            );
        }
        if (physics is not null)
            AppendSection("Physics", physics.Summarize());
        AppendSection("Draw calls", _drawCalls.Summarize(crash is not null));
        AppendSection("Latest errors printed", _log.GetLatestErrors(MaxErrorsInSummary));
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
