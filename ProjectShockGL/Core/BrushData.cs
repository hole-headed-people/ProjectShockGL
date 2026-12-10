using System.Numerics;
using ProjectShockGL.Rendering;

namespace ProjectShockGL.Core;

/// <summary>CPU-only description of a closed convex brush. Does not create render or physics resources.</summary>
public sealed record BrushData
{
    public BrushVertexData[] Vertices { get; init; } = [];
    public BrushPolygonData[] Faces { get; init; } = [];

    public bool Movable { get; init; }
    public bool SimulatePhysics { get; init; }

    public string Texture { get; init; } = "WhitePixel";
    public TextureFormat TextureFormat { get; init; } = TextureFormat.Jpeg;
    public Vector2 TextureScale { get; init; } = Vector2.One;
    public Color Color { get; init; } = Color.White;
    public bool Lit { get; init; } = true;
    public bool BackfaceCulling { get; init; } = true;
    public SurfaceMode SurfaceMode { get; init; } = SurfaceMode.Opaque;
    public float AlphaCutoff { get; init; } = 0.5f;

    /// <summary>Checks geometry and surface settings without changing data or generating missing identities.</summary>
    public void Validate()
    {
        BrushGeometryValidation.Validate(this);
    }

    public static BrushData CreateBox()
    {
        return CreateBox(Vector3.One);
    }

    /// <summary>Creates a centered box with eight shared vertices and six outward-facing quads.</summary>
    public static BrushData CreateBox(Vector3 size)
    {
        if (!Finite(size) || size.X <= 0f || size.Y <= 0f || size.Z <= 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(size), "Brush box dimensions must be finite and positive.");
        }
        
        var half = size * .5f;

        if (half.X == 0f || half.Y == 0f || half.Z == 0f)
        {
            throw new ArgumentOutOfRangeException(nameof(size), "Brush box dimensions are too small to represent.");
        }

        Vector3[] corners =
        [
            new(-half.X, -half.Y, -half.Z), new(half.X, -half.Y, -half.Z),
            new(half.X, half.Y, -half.Z), new(-half.X, half.Y, -half.Z),
            new(-half.X, -half.Y, half.Z), new(half.X, -half.Y, half.Z),
            new(half.X, half.Y, half.Z), new(-half.X, half.Y, half.Z)
        ];
        
        var vertices = corners.Select(point => new BrushVertexData { Id = Guid.NewGuid(), Position = point }).ToArray();
        int[][] loops = [[1, 2, 6, 5], [0, 4, 7, 3], [3, 7, 6, 2], [0, 1, 5, 4], [4, 5, 6, 7], [0, 3, 2, 1]];
        
        var result = new BrushData
        {
            Vertices = vertices,
            Faces = loops.Select(loop => new BrushPolygonData
            {
                Id = Guid.NewGuid(), VertexIds = loop.Select(index => vertices[index].Id).ToArray()
            }).ToArray()
        };
        
        result.Validate();
        
        return result;
    }

    internal static bool Finite(Vector3 point)
    {
        return float.IsFinite(point.X) && float.IsFinite(point.Y) && float.IsFinite(point.Z);
    }
}