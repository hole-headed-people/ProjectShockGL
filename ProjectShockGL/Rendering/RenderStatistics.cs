using System.Numerics;

namespace ProjectShockGL.Rendering;

public readonly record struct RenderStatistics(int DrawCalls, int WorldDrawCalls, int PostProcessDrawCalls,
    long Triangles, int WorldWidth, int WorldHeight)
{
    public string ToDisplayText(Vector2 windowSize)
    {
        var uiAndDebug = DrawCalls - WorldDrawCalls - PostProcessDrawCalls;
        return $"FPS: {Application.Fps:F0}   Frame: {Application.FrameTimeMs:F2} ms\n" +
               $"CPU Update: {Application.UpdateTimeMs:F2} ms   Render: {Application.RenderTimeMs:F2} ms\n" +
               $"Audio CPU: {ProjectShockGL.Audio.Audio.TotalUpdateTimeMs:F3} ms (Update {ProjectShockGL.Audio.Audio.UpdateTimeMs:F3} / Spatial {ProjectShockGL.Audio.Audio.SpatialUpdateTimeMs:F3})\n" +
               $"Draw calls (excl. stats): {DrawCalls}\n" +
               $"World: {WorldDrawCalls}   Post: {PostProcessDrawCalls}   UI/Debug: {uiAndDebug}\n" +
               $"Triangles (incl. UI): {Triangles:N0}\n" +
               $"World: {WorldWidth} x {WorldHeight}   Window: {windowSize.X:F0} x {windowSize.Y:F0}\n" +
               $"Managed memory: {GC.GetTotalMemory(false) / (1024.0 * 1024.0):F1} MB";
    }
}