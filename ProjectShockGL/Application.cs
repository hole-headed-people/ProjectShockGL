using AudioSystem = ProjectShockGL.Audio.Audio;
using ProjectShockGL.Rendering;
using Silk.NET.Input;
using Silk.NET.Core;
using StbImageSharp;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;
using Renderer = ProjectShockGL.Rendering.Renderer;
using Window = Silk.NET.Windowing.Window;

namespace ProjectShockGL;

public static class Application
{
    public static event Action<GL, IWindow, IInputContext>? LoadGl;

    public static event Action? Load;
    public static event Action<float>? Update;
    public static event Action<float>? BeforeRender;
    internal static event Action? RenderCaptures;
    public static event Action<Graphics>? Render;
    public static event Action<Graphics>? RenderOverlayBackground;
    public static event Action<Graphics>? RenderOverlay;
    public static event Action<Graphics>? RenderUI;
    public static event Action<float>? AfterRender;
    public static event Action<Vector2D<int>>? Resized;
    public static event Action? Unload;
    public static event Func<bool>? Closing;
    
    private static IWindow _window = null!;
    private static GL _gl = null!;
    
    private static IInputContext _inputContext = null!;
    
    private static Renderer _renderer = null!;
    private static Graphics _graphics = null!;
    
    private static readonly DebugStatisticsOverlay DebugStatistics = new();
    
    private static string _title = "";
    
    private static int _frameCount;
    
    private static double _fpsTimer;
    
    private static bool _quitRequested;
    private static bool _closeApproved;
    private static bool _hasUnloaded;

    private static bool _isShowingOverlayStatistics;
    
    public static RenderStatistics RenderStatistics => _graphics?.Statistics ?? default;
    public static double UpdateTimeMs { get; private set; }
    public static double RenderTimeMs { get; private set; }
    public static double Fps { get; private set; }
    public static double FrameTimeMs { get; private set; }
    public static bool IsEditor { get; private set; }
    public static bool IsDebug { get; private set; }
    public static RenderPreviewSettings EditorPreview { get; } = new();
    public static bool IsFocused { get; private set; } = true;
    public static System.Numerics.Vector2 WindowSize { get; private set; }
    
    public static void Run()
    {
        try
        {
            RunWindow();
        }
        catch (Exception error)
        {
            Log.PrintError("Application stopped with an error.", error);
            
            throw;
        }
    }

    private static void RunWindow()
    {
        _title = Settings.GetString("Game", "Name", "ProjectShockGL");
        
        var options = CreateWindowOptions();
        
        IsEditor = Settings.IsEditor;
        IsDebug = Settings.GetBool("Application", "IsDebug", false);
        
        _isShowingOverlayStatistics = Settings.GetBool("Application", "ShowOverlayStatistics", false);
        
        _window = Window.Create(options);
        
        _window.Load += OnLoad;
        _window.Update += OnUpdate;
        _window.Render += OnRender;
        _window.Resize += OnResize;
        _window.FramebufferResize += OnFramebufferResize;
        _window.Closing += OnClosing;
        _window.FocusChanged += focused => IsFocused = focused;
        
        _window.Run();
    }

    private static WindowOptions CreateWindowOptions()
    {
        var mode = Settings.GetString("Window", "Mode", "Windowed").Trim();
        var options = WindowOptions.Default with
        {
            VSync = Settings.GetBool("Window", "VSync", true),
            Title = _title, 
            WindowState = WindowState.Normal
        };
        
        if (mode.Equals("Borderless", StringComparison.OrdinalIgnoreCase))
        {
            var monitor = Silk.NET.Windowing.Monitor.GetMainMonitor(null);
            
            var resolution = monitor.VideoMode.Resolution
                ?? throw new InvalidOperationException("Cannot determine the primary monitor resolution.");

            if (resolution.X <= 0 || resolution.Y <= 0)
            {
                throw new InvalidOperationException("The primary monitor has an invalid resolution.");
            }
            
            options.Size = resolution;
            options.Position = OperatingSystem.IsWindows() ? Vector2D<int>.Zero : monitor.Bounds.Origin;
            options.WindowBorder = WindowBorder.Hidden;
            
            return options;
        }

        if (mode.Length > 0 && !mode.Equals("Windowed", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Unknown Window.Mode '{mode}'. Use Windowed or Borderless.");
        }

        var width = Settings.GetInt("Window", "Width", 1024);
        var height = Settings.GetInt("Window", "Height", 768);

        if (width <= 0 || height <= 0)
        {
            throw new InvalidDataException("Window.Width and Window.Height must be positive.");
        }
        
        options.Size = new Vector2D<int>(width, height);
        
        options.WindowState = Settings.GetBool("Window", "StartMaximized", false)
            ? WindowState.Maximized : WindowState.Normal;
        
        options.WindowBorder = Settings.GetBool("Window", "CanResize", false)
            ? WindowBorder.Resizable : WindowBorder.Fixed;
        
        return options;
    }

    private static void OnLoad()
    {
        ApplyWindowIcon();
        
        WindowSize = new System.Numerics.Vector2(_window.Size.X, _window.Size.Y);
        
        _gl = _window.CreateOpenGL();
        _inputContext = _window.CreateInput();
        
        Input.Initialize(_inputContext);
        Content.Initialize(_gl);
        if (!IsEditor && !string.IsNullOrWhiteSpace(Settings.GetString("Game", "UserSettingsDefaultProfile", string.Empty)))
        {
            UserSettings.Initialize();
        }
        
        _renderer = new Renderer(_gl, _window.FramebufferSize.X, _window.FramebufferSize.Y,
            IsEditor ? EditorPreview : null);
        
        _graphics = new Graphics(_renderer);
        
        Camera.Initialize(_window);
        
        LoadGl?.Invoke(_gl, _window, _inputContext);
        Load?.Invoke();
    }
    
    private static void ApplyWindowIcon()
    {
        var icon = Settings.GetString("Window", "Icon", string.Empty).Trim();

        if (string.IsNullOrEmpty(icon))
        {
            return;
        }
        
        try
        {
            var path = Settings.GetPath("Window", "Icon", string.Empty);
            
            using var stream = File.OpenRead(path);
            var image = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
            
            _window.SetWindowIcon(new[] { new RawImage(image.Width, image.Height, image.Data) });
        }
        catch (Exception exception)
        {
            Log.PrintWarning($"Cannot set window icon '{icon}': {exception.Message}");
        }
    }

    private static void OnUpdate(double deltaTime)
    {
        if (_quitRequested)
        {
            _quitRequested = false;
            
            if (CanClose())
            {
                _closeApproved = true;
                _window.Close();
                
                return;
            }
        }

        var updateStart = System.Diagnostics.Stopwatch.GetTimestamp();
        
        AdvanceTime(deltaTime);
        Update?.Invoke((float)deltaTime);
        
        Input.Update();
        UpdateTimeMs = System.Diagnostics.Stopwatch.GetElapsedTime(updateStart).TotalMilliseconds;
    }

    private static void AdvanceTime(double deltaTime)
    {
        if (!double.IsFinite(deltaTime) || deltaTime < 0 || deltaTime > float.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(deltaTime));
        }

        var scaled = deltaTime * Time.TimeScale;

        if (scaled > float.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(deltaTime));
        }
        
        Time.UnscaledDeltaSeconds = (float)deltaTime;
        Time.DeltaSeconds = (float)scaled;
        Time.UnscaledElapsedTime += deltaTime;
        Time.ElapsedTime += scaled;
    }

    private static void OnRender(double deltaTime)
    {
        if (_window.FramebufferSize.X <= 0 || _window.FramebufferSize.Y <= 0)
        {
            return;
        }
        
        _frameCount++;
        _fpsTimer += deltaTime;

        if (_fpsTimer >= 1.0)
        {
            Fps = _frameCount / _fpsTimer;
            FrameTimeMs = 1000.0 / Fps;

            _frameCount = 0;
            _fpsTimer = 0;
        }
        
        var renderStart = System.Diagnostics.Stopwatch.GetTimestamp();
        
        Camera.SynchronizeComponents();
        AudioSystem.SynchronizeSpatialAudio((float)deltaTime);
        
        RenderCaptures?.Invoke();
        _graphics.BeginDraw(Camera.Active);

        BeforeRender?.Invoke((float)deltaTime);
        
        _graphics.BeginWorld();
        
        try
        {
            Render?.Invoke(_graphics);
        }
        finally
        {
            _graphics.EndWorld();
        }

        RenderOverlayBackground?.Invoke(_graphics);
        RenderOverlay?.Invoke(_graphics);

        RenderUI?.Invoke(_graphics);

        AfterRender?.Invoke((float)deltaTime);
        
        RenderTimeMs = System.Diagnostics.Stopwatch.GetElapsedTime(renderStart).TotalMilliseconds;
        
        if (_isShowingOverlayStatistics && !IsEditor)
        {
            DebugStatistics.Draw(_graphics, WindowSize);
        }

        _graphics.EndDraw();
        
    }

    private static void OnResize(Vector2D<int> size)
    {
        WindowSize = new System.Numerics.Vector2(size.X, size.Y);
        Resized?.Invoke(size);
    }
    
    private static void OnFramebufferResize(Vector2D<int> size)
    {
        _gl.Viewport(size);
        _renderer.OnResize(size.X, size.Y);
    }
    
    private static void OnClosing()
    {
        if (_hasUnloaded)
        {
            return;
        }
        
        if (!_closeApproved && !CanClose())
        {
            _window.IsClosing = false;
            
            return;
        }
        
        _hasUnloaded = true;

        Cleanup.Run(
            () => Cleanup.Run(Unload?.GetInvocationList().Cast<Action>().ToArray() ?? []),
            _renderer.Dispose,
            Content.UnloadAll,
            AudioSystem.Shutdown,
            _inputContext.Dispose,
            _gl.Dispose);
    }

    private static bool CanClose()
    {
        return Closing == null || Closing.GetInvocationList().Cast<Func<bool>?>().All(handler => handler != null && handler());
    }
    
    [UI.UIAction("Application/Quit")]
    public static void Quit()
    {
        _quitRequested = true;
    }
}
