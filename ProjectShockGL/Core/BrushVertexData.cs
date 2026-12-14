using System.Numerics;

namespace ProjectShockGL.Core;

/// <summary>A vertex in brush-local space. Its identity survives array reordering and edits.</summary>
public sealed record BrushVertexData
{
    public Guid Id { get; init; }
    public Vector3 Position { get; init; }
    /// <summary>Authored slice control point: hull edits retain it on the surface or reject the edit.</summary>
    [Newtonsoft.Json.JsonProperty(DefaultValueHandling = Newtonsoft.Json.DefaultValueHandling.Ignore)]
    public bool PreserveOnEdit { get; init; }
}