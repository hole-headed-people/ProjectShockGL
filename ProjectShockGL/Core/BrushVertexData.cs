using System.Numerics;

namespace ProjectShockGL.Core;

/// <summary>A vertex in brush-local space. Its identity survives array reordering and edits.</summary>
public sealed record BrushVertexData
{
    public Guid Id { get; init; }
    public Vector3 Position { get; init; }
}