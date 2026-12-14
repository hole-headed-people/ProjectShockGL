using System.Numerics;

namespace ProjectShockGL.Animation;

public readonly record struct JointIndices(uint X, uint Y, uint Z, uint W)
{
    public uint this[int index] => index switch { 0 => X, 1 => Y, 2 => Z, 3 => W, _ => throw new ArgumentOutOfRangeException(nameof(index)) };
}

public readonly record struct SkinnedVertex(Vector3 Position, Vector3 Normal, Vector2 TexCoord, JointIndices Joints, Vector4 Weights);

/// <summary>Immutable triangle geometry with four normalized skin influences per vertex.</summary>
public sealed class SkeletalMeshPrimitive
{
    public IReadOnlyList<SkinnedVertex> Vertices { get; }
    public IReadOnlyList<uint> Indices { get; }
    public int SourceNodeIndex { get; }
    public int MaterialIndex { get; }

    internal SkeletalMeshPrimitive(SkinnedVertex[] vertices, uint[] indices, int sourceNode, int material)
    {
        Vertices = Array.AsReadOnly((SkinnedVertex[])vertices.Clone());
        Indices = Array.AsReadOnly((uint[])indices.Clone());
        SourceNodeIndex = sourceNode;
        MaterialIndex = material;
    }
}
