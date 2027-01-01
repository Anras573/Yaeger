using System.Numerics;
using Silk.NET.Input;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;
using Yaeger.Audio;
using Yaeger.Input;
using Yaeger.Platform;

namespace Yaeger.Windowing;

public sealed class Window : IViewport, IDisposable
{
    private readonly IWindow _innerWindow;
    private readonly IInputContext _inputContext;
    private bool _isInFrame;
    private bool _isCloseRequested;

    /// <summary>
    /// Gets the OpenGL context for this window.
    /// Owned and disposed by <see cref="Window"/>. Do not dispose this instance directly.
    /// </summary>
    public GL Gl { get; }
    internal IView InnerView => _innerWindow;
    internal IInputContext InputContext => _inputContext;

    /// <summary>
    /// Gets the audio context for this window. Never <c>null</c>: when no audio device is
    /// available (or <see cref="WindowSettings.EnableAudio"/> is <c>false</c>) it is a silent
    /// context (<see cref="Audio.AudioContext.IsSilent"/>) whose operations all succeed without
    /// producing sound, so games run unchanged.
    /// </summary>
    public AudioContext AudioContext { get; }

    private Window(IWindow window, bool enableAudio)
    {
        _innerWindow = window;

        // Forward Silk.NET events to public events
        _innerWindow.Resize += size => Resize?.Invoke(new Vector2(size.X, size.Y));
        _innerWindow.Update += delta => Update?.Invoke(delta);
        _innerWindow.Closing += () => Closing?.Invoke();
        _innerWindow.Render += delta =>
        {
            Render?.Invoke(delta);
            // EndFrame must run after Render so any consumer reading Mouse.PositionDelta or
            // Mouse.ScrollDelta during Update/Render for this frame sees the live values; they
            // reset only once the frame is fully consumed.
            Mouse.EndFrame();
            Keyboard.EndFrame();
        };

        _innerWindow.Initialize();

        Gl = _innerWindow.CreateOpenGL();
        Gl.Viewport(0, 0, (uint)_innerWindow.Size.X, (uint)_innerWindow.Size.Y);
        _innerWindow.Resize += size => Gl.Viewport(0, 0, (uint)size.X, (uint)size.Y);

        // Initialize keyboard, mouse, and gamepad. Mouse needs the window size to expose NDC
        // coords; seed it now and update on resize.
        _inputContext = _innerWindow.CreateInput();
        Keyboard.Initialize(_inputContext);
        Mouse.Initialize(_inputContext);
        Gamepad.Initialize(_inputContext);
        Mouse.SetWindowSize(new Vector2(_innerWindow.Size.X, _innerWindow.Size.Y));
        _innerWindow.Resize += size => Mouse.SetWindowSize(new Vector2(size.X, size.Y));
        // Note: _inputContext lifecycle is managed by _innerWindow, which will dispose it

        // Audio is optional: a missing device (CI, containers, Xvfb, VMs) must not stop the game,
        // so fall back to a silent context that accepts every call.
        AudioContext = enableAudio
            ? CreateAudioContextOrSilent()
            : Audio.AudioContext.CreateSilent();
    }

    private static AudioContext CreateAudioContextOrSilent()
    {
        try
        {
            return Audio.AudioContext.Create();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                $"Yaeger: audio unavailable, continuing without sound ({ex.Message})"
            );
            return Audio.AudioContext.CreateSilent();
        }
    }

    /// <summary>
    /// Creates a window. Pass <paramref name="settings"/> to configure title, size, VSync,
    /// resizability, fullscreen and update/render rates; <c>null</c> uses Silk.NET's defaults.
    /// </summary>
    public static Window Create(WindowSettings? settings = null) =>
        new(
            Silk.NET.Windowing.Window.Create(settings?.ToWindowOptions() ?? WindowOptions.Default),
            settings?.EnableAudio ?? true
        );

    /// <summary>Gets or sets the window title.</summary>
    public string Title
    {
        get => _innerWindow.Title;
        set => _innerWindow.Title = value;
    }

    /// <summary>Gets or sets whether the window is fullscreen (restores to normal when cleared).</summary>
    public bool Fullscreen
    {
        get => _innerWindow.WindowState == WindowState.Fullscreen;
        set => _innerWindow.WindowState = value ? WindowState.Fullscreen : WindowState.Normal;
    }

    /// <summary>Gets or sets whether presentation is synchronised to the display refresh.</summary>
    public bool VSync
    {
        get => _innerWindow.VSync;
        set => _innerWindow.VSync = value;
    }

    /// <summary>Resizes the window's client area, in pixels.</summary>
    public void SetSize(int width, int height) =>
        _innerWindow.Size = new Silk.NET.Maths.Vector2D<int>(width, height);

    public Vector2 Size => new(_innerWindow.Size.X, _innerWindow.Size.Y);

    /// <summary>Framebuffer-to-window size ratio (e.g. 2 on a Retina display).</summary>
    public float PixelRatio =>
        _innerWindow.Size.X > 0 ? (float)_innerWindow.FramebufferSize.X / _innerWindow.Size.X : 1f;

    #region "Events"
    // Backing fields for public events
    private event Action? Load;
    private event Action<Vector2>? Resize;
    private event Action<double>? Update;
    private event Action? Closing;
    private event Action<double>? Render;

    public event Action? OnLoad
    {
        add => Load += value;
        remove => Load -= value;
    }
    public event Action<Vector2>? OnResize
    {
        add => Resize += value;
        remove => Resize -= value;
    }
    public event Action<double>? OnUpdate
    {
        add => Update += value;
        remove => Update -= value;
    }

    /// <summary>
    /// Fires once, while the GL context is still alive — at the end of the frame in which
    /// <see cref="Close"/> is called (or when the OS window is closed), but before the native
    /// window/context is torn down.
    /// Dispose any GL-owning object here (see <c>Samples/FeatureGallery/Scenes/TextRendering</c>) rather than via
    /// a top-level <c>using var</c> declared before <see cref="Run"/>: those dispose after
    /// <see cref="Run"/> returns, by which point the context is already gone and the first
    /// not-yet-resolved GL call in that object's <c>Dispose()</c> throws
    /// <c>Silk.NET.Core.Loader.SymbolLoadingException</c> instead of cleaning up.
    /// </summary>
    public event Action? OnClosing
    {
        add => Closing += value;
        remove => Closing -= value;
    }
    public event Action<double>? OnRender
    {
        add => Render += value;
        remove => Render -= value;
    }
    #endregion

    public void Run()
    {
        // Invoke the Load event
        Load?.Invoke();

        // The same loop as Silk.NET's parameterless Run, with RunFrame added so that Close can wait
        // for the frame to end.
        _innerWindow.Run(RunFrame);
        _innerWindow.DoEvents();
        _innerWindow.Reset();
    }

    private void RunFrame()
    {
        // While a window is being resized, Silk.NET runs whole frames from inside DoEvents. Only the
        // outer frame may close, because handlers further up the stack are still running.
        var isOuterFrame = !_isInFrame;
        _isInFrame = true;
        try
        {
            _innerWindow.DoEvents();
            if (!_innerWindow.IsClosing)
                _innerWindow.DoUpdate();
            if (!_innerWindow.IsClosing)
                _innerWindow.DoRender();
        }
        finally
        {
            if (isOuterFrame)
                _isInFrame = false;
        }

        if (isOuterFrame && _isCloseRequested)
            CloseNow();
    }

    /// <summary>
    /// Closes the window and ends <see cref="Run"/>. Called during a frame (from an update, render or
    /// input handler), it takes effect once that frame has finished, so the rest of the frame can
    /// still use what <see cref="OnClosing"/> disposes. Otherwise it closes immediately.
    /// </summary>
    public void Close()
    {
        if (_isInFrame)
            _isCloseRequested = true;
        else
            CloseNow();
    }

    private void CloseNow()
    {
        // The OS may have closed the window in the same frame, and OnClosing must only fire once.
        if (!_innerWindow.IsClosing)
            _innerWindow.Close();
    }

    public void Dispose()
    {
        // Dispose order: AudioContext → Gl → _innerWindow.
        // AudioContext is independent of the window lifecycle.
        // Gl must be released before the native window is destroyed.
        try
        {
            AudioContext.Dispose();
        }
        finally
        {
            try
            {
                Gl.Dispose();
            }
            finally
            {
                _innerWindow.Dispose();
            }
        }
    }
}
