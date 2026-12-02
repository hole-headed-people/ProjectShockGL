using System.Numerics;
using ProjectShockGL.Rendering;
using Silk.NET.Input;

namespace ProjectShockGL.UI;

internal sealed class GameConsole : IDisposable
{
    private readonly Canvas _canvas = new();
    
    private readonly ConsoleLogView _view;
    private readonly Pointer _pointer;
    
    private readonly Text _heading;
    private readonly Text _input;
    
    private readonly ConsoleCommandLine _commandLine = new();
    
    private CursorMode _previousCursor;
    
    public bool IsOpen { get; private set; }

    public GameConsole()
    {
        _canvas.Initialize();
        
        var background = _canvas.Add<Image>();
        
        background.FillCanvas = true;
        background.Color = new Color(0, 0, 0, .94f);
        
        _heading = _canvas.Add<Text>();
        
        _heading.Content = "Console";
        _heading.Rect.Position = new Vector2(12, 10);
        
        _view = _canvas.Add<ConsoleLogView>();
        
        _input = _canvas.Add<Text>();
        _input.WordWrap = false;
        
        _pointer = new Pointer(_canvas);
    }

    public void HandleInput()
    {
        if (Input.ConsoleTogglePressed)
        {
            SetOpen(!IsOpen);
        }

        if (IsOpen)
        {
            Input.SetCursorMode(CursorMode.Normal);
            
            foreach (var entry in Input.ConsoleInput)
            {
                if (entry.Key is { } key)
                {
                    _commandLine.Key(key);
                }
                else
                {
                    _commandLine.Insert(entry.Character);
                }
            }
            
            Input.ConsoleInput.Clear();
        }
    }

    internal void SetOpen(bool open)
    {
        if (open == IsOpen)
        {
            return;
        }
        
        Input.ConsoleInput.Clear();
        
        if (open)
        {
            _previousCursor = Input.GetCursorMode();
            
            Input.ConsoleCapturesInput = true;
            Input.SetCursorMode(CursorMode.Normal);

        }
        else
        {
            Input.ConsoleCapturesInput = false;
            Input.SuppressGameplayThisFrame = true;
            
            Input.SetCursorMode(_previousCursor);
            
            _pointer.Reset();
        }
        
        IsOpen = open;
    }

    public void Update(float deltaSeconds)
    {
        if (!IsOpen)
        {
            return;
        }
        
        Resize(Application.WindowSize);
        
        _heading.Font = _view.ConsoleFont;
        
        _input.Font = _view.ConsoleFont;
        _input.Content = "> " + _commandLine.Value.Insert(_commandLine.Cursor, "|");
        _canvas.Update(deltaSeconds);
        _pointer.Update();
    }

    public void Resize(Vector2 size)
    {
        _canvas.Resize(size);
        
        _input.Rect.Position = new Vector2(12, Math.Max(0, size.Y - 32));
        _input.Rect.Size = new Vector2(Math.Max(0, size.X - 24), 26);
        _heading.Rect.Size = new Vector2(Math.Max(0, size.X - 24), 24);
        
        _view.Rect.Position = new Vector2(12, 40);
        _view.Rect.Size = new Vector2(Math.Max(0, size.X - 24), Math.Max(0, size.Y - 88));
    }

    public void Draw(Graphics graphics)
    {
        if (!IsOpen || _canvas.Size.X <= 0 || _canvas.Size.Y <= 0)
        {
            return;
        }
        
        graphics.BeginUI(_canvas.Size);

        try
        {
            _canvas.Draw(graphics);
        }
        finally
        {
            graphics.EndUI();
        }
    }

    public void Dispose()
    {
        SetOpen(false);
        
        _pointer.Reset();
        _canvas.Destroy();
    }
}

internal sealed class ConsoleLogView : Widget
{
    private readonly List<(LogEntry Entry, Text Text, float Height)> _rows = [];
    
    private long _version = -1;
    
    private float _scroll;
    private float _height;
    
    private Vector2 _lastSize = new(-1);
    
    private Font? _font;
    
    private bool _fontRequested;
    
    internal override bool ClipsChildren => true;
    internal Font? ConsoleFont => _font;
    internal float ScrollOffset => _scroll;
    internal int MessageCount => _rows.Count;

    protected override void OnUpdate(float deltaSeconds)
    {
        Refresh();
    }

    private void Refresh()
    {
        if (!_fontRequested)
        {
            _fontRequested = true;
            _font = Content.LoadFont("NotoSans-Regular", 16);
        }
        
        var entries = Log.ReadHistory(ref _version);
        
        var size = Rect.Size;
        
        if (entries == null && size == _lastSize)
        {
            return;
        }
        
        var followTail = _scroll >= Math.Max(0, _height - _lastSize.Y) - 1;
        var removedHeight = 0f;
        
        if (entries != null)
        {
            var first = entries.Length > 0 ? entries[0].Sequence : long.MaxValue;
            
            while (_rows.Count > 0 && _rows[0].Entry.Sequence < first)
            {
                removedHeight += _rows[0].Height;
                
                _rows[0].Text.Destroy();
                _rows.RemoveAt(0);
            }
            
            var last = _rows.Count > 0 ? _rows[^1].Entry.Sequence : 0;
            
            foreach (var entry in entries)
            {
                if (entry.Sequence <= last)
                {
                    continue;
                }
                
                var text = Add<Text>();
                
                text.Font = _font;
                text.Content = $"[{entry.Timestamp:HH:mm:ss.fff}] [{entry.Level}] {entry.Message}";
                text.Color = entry.Level switch
                {
                    "Error" => new Color(1, .35f, .35f),
                    "Warning" => new Color(1, .8f, .25f),
                    _ => Color.White
                };
                
                _rows.Add((entry, text, 0));
            }
        }
        
        _height = 0;
        
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            row.Text.Rect.Size = new Vector2(size.X, 0);
            
            var height = Math.Max(20, row.Text.MeasureText().Y) + 4;
            
            row.Text.Rect.Size = new Vector2(size.X, height);
            
            _rows[i] = (row.Entry, row.Text, height);
            _height += height;
        }
        
        _scroll = followTail ? Math.Max(0, _height - size.Y) : Math.Clamp(_scroll - removedHeight, 0, Math.Max(0, _height - size.Y));
        _lastSize = size;
        
        PositionRows();
    }

    private void PositionRows()
    {
        var y = -_scroll;
        
        foreach (var row in _rows)
        {
            row.Text.Rect.Position = new Vector2(0, y);
            row.Text.Visible = y + row.Height > 0 && y < Rect.Size.Y;
            
            y += row.Height;
        }
    }

    internal override bool Scroll(float delta)
    {
        var previous = _scroll;
        
        _scroll = Math.Clamp(_scroll - delta * 60, 0, Math.Max(0, _height - Rect.Size.Y));
        
        PositionRows();
        
        return previous != _scroll;
    }

    protected override void OnDraw(Graphics graphics)
    {
        // The heading belongs to the console canvas; logs are clipped by this viewport.
    }
}
