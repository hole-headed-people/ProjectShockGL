namespace ProjectShockGL.Rendering;

internal static class NoDrawPreview
{
    private static string? _content;
    private static long _checkedAt = long.MinValue;
    private static Texture? _marker;

    internal static void Reset()
    {
        _content = null;
        _checkedAt = long.MinValue;
        _marker = null;
    }

    internal static (Texture Texture, Color Color) Resolve()
    {
        var now = System.Environment.TickCount64;
        if (_content != Content.Path || _checkedAt == long.MinValue || now - _checkedAt >= 1000 || _marker?.Handle == 0)
        {
            _content = Content.Path;
            _checkedAt = now;
            _marker = null;
            if (File.Exists(Path.Combine(Content.Path, "Textures", "Editor", "NoDraw.jpg")))
            {
                try { _marker = Content.LoadTexture("Editor/NoDraw", TextureFormat.Jpeg); }
                catch { /* Invalid editor art must not prevent drawing the scene. */ }
            }
        }
        return _marker != null ? (_marker, Color.White) : (Content.GetWhitePixel(), Color.Red);
    }
}