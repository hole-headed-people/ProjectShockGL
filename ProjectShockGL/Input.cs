using System.Numerics;
using Silk.NET.Input;

namespace ProjectShockGL;

public static class Input
{
    private static bool _isInitialized;
    private static IInputContext _context = null!;

    internal static readonly List<(Key? Key, char Character)> ConsoleInput = [];
    private static Vector2 _mouseLastPosition;
    
    private static HashSet<Key> CurrentKeys { get; } = [];
    private static HashSet<MouseButton> CurrentMouseButtons { get; } = [];
    
    private static HashSet<Key> PreviousKeys { get; } = [];
    private static HashSet<MouseButton> PreviousMouseButtons { get; } = [];
    
    private static Vector2 _mouseDeltaPosition;
    
    public static Vector2 MouseDeltaPosition
    {
        get => GameplayBlocked ? Vector2.Zero : _mouseDeltaPosition;
        private set => _mouseDeltaPosition = value;
    }
    public static bool GameplayBlocked => ConsoleCapturesInput || SuppressGameplayThisFrame;
    internal static bool ConsoleCapturesInput { get; set; }
    internal static bool SuppressGameplayThisFrame { get; set; }
    internal static bool ConsoleTogglePressed => _isInitialized && CurrentKeys.Contains(Key.GraveAccent) && !PreviousKeys.Contains(Key.GraveAccent);
    internal static float MouseScrollY { get; private set; }
    public static bool HasMouse => _isInitialized && _context.Mice.Count > 0;

    public static void Initialize(IInputContext context)
    {
        if (_isInitialized)
        {
            return;
        }
        
        _isInitialized = true;
        
        _context = context;
        _context.ConnectionChanged += OnConnectionChanged;

        if (_context.Keyboards.Count > 0)
        {
            OnKeyboardConnected(_context.Keyboards[0]);
        }

        if (_context.Mice.Count > 0)
        {
            OnMouseConnected(_context.Mice[0]);
        }
    }

    private static void OnConnectionChanged(IInputDevice device, bool status)
    {
        if (device is IKeyboard keyboard)
        {
            if (status)
            {
                OnKeyboardConnected(keyboard);
            }
            else
            {
                OnKeyboardDisconnected(keyboard);
            }
        }
        else if (device is IMouse mouse)
        {
            if (status)
            {
                OnMouseConnected(mouse);
            }
            else
            {
                OnMouseDisconnected(mouse);
            }
        }
    }

    private static void OnKeyboardConnected(IKeyboard keyboard)
    {
        keyboard.KeyChar += KeyboardOnKeyChar;
        keyboard.KeyDown += KeyboardOnKeyDown;
        keyboard.KeyUp += KeyboardOnKeyUp;
    }

    private static void OnKeyboardDisconnected(IKeyboard keyboard)
    {
        keyboard.KeyChar -= KeyboardOnKeyChar;
        keyboard.KeyDown -= KeyboardOnKeyDown;
        keyboard.KeyUp -= KeyboardOnKeyUp;
    }

    private static void OnMouseConnected(IMouse mouse)
    {
        mouse.MouseDown += MouseOnMouseDown;
        mouse.MouseUp += MouseOnMouseUp;
        mouse.MouseMove += MouseOnMouseMove;
        mouse.Scroll += MouseOnScroll;
    }

    private static void OnMouseDisconnected(IMouse mouse)
    {
        mouse.MouseDown -= MouseOnMouseDown;
        mouse.MouseUp -= MouseOnMouseUp;
        mouse.MouseMove -= MouseOnMouseMove;
        mouse.Scroll -= MouseOnScroll;
    }
    
    private static void KeyboardOnKeyDown(IKeyboard keyboard, Key key, int scancode)
    {
        CurrentKeys.Add(key);
        if (ConsoleCapturesInput && key != Key.GraveAccent) ConsoleInput.Add((key, '\0'));
    }
    
    private static void KeyboardOnKeyChar(IKeyboard keyboard, char character)
    {
        if (ConsoleCapturesInput && !CurrentKeys.Contains(Key.GraveAccent)) ConsoleInput.Add((null, character));
    }

    private static void KeyboardOnKeyUp(IKeyboard keyboard, Key key, int scancode)
    {
        CurrentKeys.Remove(key);
    }
    
    private static void MouseOnMouseDown(IMouse mouse, MouseButton button)
    {
        CurrentMouseButtons.Add(button);
    }
    
    private static void MouseOnMouseUp(IMouse mouse, MouseButton button)
    {
        CurrentMouseButtons.Remove(button);
    }
    
    private static void MouseOnMouseMove(IMouse mouse, Vector2 position)
    {
        _mouseDeltaPosition += position - _mouseLastPosition;
        _mouseLastPosition = position;
    }

    private static void MouseOnScroll(IMouse mouse, ScrollWheel wheel)
    {
        MouseScrollY += wheel.Y;
    }

    public static void Update()
    {
        SuppressGameplayThisFrame = false;
        ConsoleInput.Clear();
        PreviousKeys.Clear();
        PreviousMouseButtons.Clear();
        
        PreviousKeys.UnionWith(CurrentKeys);
        PreviousMouseButtons.UnionWith(CurrentMouseButtons);
        
        MouseDeltaPosition = Vector2.Zero;
        MouseScrollY = 0f;
    }
    
    public static bool IsKeyDown(Key key)
    {
        if (!_isInitialized || GameplayBlocked)
        {
            return false;
        }
        
        return CurrentKeys.Contains(key) && !PreviousKeys.Contains(key);
    }

    public static bool IsKeyUp(Key key)
    {
        if (!_isInitialized || GameplayBlocked)
        {
            return false;
        }
        
        return !CurrentKeys.Contains(key) && PreviousKeys.Contains(key);
    }

    public static bool IsKey(Key key)
    {
        return !GameplayBlocked && _isInitialized && CurrentKeys.Contains(key);
    }
    
    public static bool IsMouseButtonDown(MouseButton button)
    {
        if (!_isInitialized || GameplayBlocked)
        {
            return false;
        }
        
        return CurrentMouseButtons.Contains(button) && 
               !PreviousMouseButtons.Contains(button);
    }
    
    public static bool IsMouseButtonUp(MouseButton button)
    {
        if (!_isInitialized || GameplayBlocked)
        {
            return false;
        }
        
        return !CurrentMouseButtons.Contains(button) && PreviousMouseButtons.Contains(button);
    }

    public static bool IsMouseButton(MouseButton button)
    {
        return !GameplayBlocked && _isInitialized && CurrentMouseButtons.Contains(button);
    }

    public static Vector2 GetMousePosition()
    {
        if (!_isInitialized || _context.Mice.Count == 0)
        {
            return Vector2.Zero;
        }
        
        return _context.Mice[0].Position;
    }

    public static void SetCursorMode(CursorMode mode)
    {
        if (ConsoleCapturesInput)
        {
            mode = CursorMode.Normal;
        }
        
        if (_isInitialized && _context.Mice.Count > 0)
        {
            var mouse = _context.Mice[0];
            var previousMode = mouse.Cursor.CursorMode;
            
            mouse.Cursor.CursorMode = mode;

            if (mode == CursorMode.Normal && previousMode != CursorMode.Normal)
            {
                var center = Application.WindowSize * 0.5f;
                _mouseLastPosition = center;
                
                mouse.Position = center;
                MouseDeltaPosition = Vector2.Zero;
            }
        }
    }
    
    public static CursorMode GetCursorMode()
    {
        return HasMouse ? _context.Mice[0].Cursor.CursorMode : CursorMode.Normal;
    }
    
    internal static bool RawMouseButton(MouseButton button)
    {
        return _isInitialized && CurrentMouseButtons.Contains(button);
    }
}
