namespace ProjectShockGL.Core;

/// <summary>A planar convex face, ordered counterclockwise when viewed from outside the brush.</summary>
public sealed record BrushPolygonData
{
    public Guid Id { get; init; }
    public Guid[] VertexIds { get; init; } = [];
    public BrushFaceData Settings { get; init; } = new();
}