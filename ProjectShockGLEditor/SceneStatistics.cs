using System.Diagnostics;
using System.Numerics;
using ImGuiNET;
using ProjectShockGL.Rendering;

namespace ProjectShockGLEditor;

internal static class SceneStatistics
{
    internal static bool Show { get; set; }
    private static string _text = "";
    private static long _lastRefresh;

    internal static void Draw(RenderStatistics statistics, Vector2 windowSize, Vector2 sceneMin, Vector2 sceneMax)
    {
        if (!Show || UIEditor.Open || ParticleEditor.Open || ShaderEditor.Open || sceneMax.X <= sceneMin.X || sceneMax.Y <= sceneMin.Y)
        {
            return;
        }
        
        if (_text.Length == 0 || Stopwatch.GetElapsedTime(_lastRefresh).TotalSeconds >= .25)
        {
            _lastRefresh = Stopwatch.GetTimestamp();
            _text = statistics.ToDisplayText(windowSize);
        }
        
        var size = ImGui.CalcTextSize(_text);
        var position = new Vector2(sceneMin.X + 10, Math.Max(sceneMin.Y + 100, sceneMax.Y - size.Y - 20));
        
        var draw = ImGui.GetBackgroundDrawList();
        
        draw.PushClipRect(sceneMin, sceneMax, true);
        
        draw.AddRectFilled(position - new Vector2(6), position + size + new Vector2(6), 0xCC000000, 3);
        draw.AddText(position, 0xFFFFFFFF, _text);
        
        draw.PopClipRect();
    }
}