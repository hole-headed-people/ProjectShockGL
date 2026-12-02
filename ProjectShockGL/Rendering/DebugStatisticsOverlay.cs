using System.Numerics;
using System.Diagnostics;

namespace ProjectShockGL.Rendering;

internal sealed class DebugStatisticsOverlay
{
    private Font? _font;
    
    private TextLayout? _layout;
    
    private bool _fontRequested;
    private long _lastRefresh;

    internal void Draw(Graphics graphics, Vector2 windowSize)
    {
        if (!_fontRequested)
        {
            _fontRequested = true;
            _font = Content.LoadFont("NotoSans-Regular", 16);
        }

        if (_font == null || _font.IsDisposed)
        {
            return;
        }
        
        var stats = graphics.Statistics;
        
        if (_layout == null || Stopwatch.GetElapsedTime(_lastRefresh).TotalSeconds >= 0.25)
        {
            _lastRefresh = Stopwatch.GetTimestamp();
            
            var text = stats.ToDisplayText(windowSize);
            
            _layout = _font.Atlas.LayoutText(text, float.PositiveInfinity);
        }

        graphics.BeginUI(windowSize);
        
        try
        {
            var position = new Vector2(windowSize.X - _layout.Size.X - 30, 16);
            
            graphics.DrawUIRect(position, _layout.Size + new Vector2(16), new Color(0, 0, 0, 0.8f));
            
            foreach (var placed in _layout.Glyphs)
            {
                graphics.DrawUIRegion(position + new Vector2(8, 8) + placed.Position, placed.Glyph.Size,
                    _font.Texture, placed.Glyph.UvRect, Color.White);
            }
        }
        finally
        {
            graphics.EndUI();
        }
    }
}