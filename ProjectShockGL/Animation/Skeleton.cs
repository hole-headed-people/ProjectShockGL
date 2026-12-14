using System.Numerics;

namespace ProjectShockGL.Animation;

/// <summary>A bone transform relative to its parent, using the engine's S * R * T convention.</summary>
public readonly record struct BoneTransform(Vector3 Position, Quaternion Rotation, Vector3 Scale)
{
    public static BoneTransform Identity => new(Vector3.Zero, Quaternion.Identity, Vector3.One);
    public Matrix4x4 ToMatrix()
    {
        return Matrix4x4.CreateScale(Scale)
               * Matrix4x4.CreateFromQuaternion(Rotation) * Matrix4x4.CreateTranslation(Position);
    }

    internal BoneTransform Validated()
    {
        var length = Rotation.LengthSquared();

        if (!Finite(Position) || !Finite(Scale) || !float.IsFinite(length) || length <= 0)
        {
            throw new ArgumentException("Bone transforms must be finite and have a nonzero rotation quaternion.");
        }

        return this with { Rotation = Quaternion.Normalize(Rotation) };

        static bool Finite(Vector3 v)
        {
            return float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
        }
    }
}

/// <summary>Immutable bone definition. ParentIndex is -1 for a root.</summary>
public sealed record SkeletonBone(string Name, int ParentIndex, BoneTransform InitialTransform);

/// <summary>Shared hierarchy and initial pose. Bones are data, not scene objects.</summary>
public sealed class Skeleton
{
    private readonly Dictionary<string, int> _indices = new(StringComparer.Ordinal);

    internal readonly int[] EvaluationOrder;

    public IReadOnlyList<SkeletonBone> Bones { get; }
    public int BoneCount => Bones.Count;

    public Skeleton(IEnumerable<SkeletonBone> bones)
    {
        ArgumentNullException.ThrowIfNull(bones);

        var copy = bones.ToArray();

        for (var i = 0; i < copy.Length; i++)
        {
            var bone = copy[i] ?? throw new ArgumentException("A bone cannot be null.", nameof(bones));

            if (string.IsNullOrWhiteSpace(bone.Name) || !_indices.TryAdd(bone.Name, i))
            {
                throw new ArgumentException("Bone names must be nonempty and unique (case-sensitive).", nameof(bones));
            }

            if (bone.ParentIndex < -1 || bone.ParentIndex >= copy.Length || bone.ParentIndex == i)
            {
                throw new ArgumentException($"Invalid parent of bone '{bone.Name}'.", nameof(bones));
            }

            copy[i] = bone with { InitialTransform = bone.InitialTransform.Validated() };
        }

        // Kahn traversal supports input in any order, multiple roots and deep skeletons.
        var children = Enumerable.Range(0, copy.Length).Select(_ => new List<int>()).ToArray();
        var queue = new Queue<int>();

        for (var i = 0; i < copy.Length; i++)
        {
            if (copy[i].ParentIndex < 0)
            {
                queue.Enqueue(i);
            }
            else
            {
                children[copy[i].ParentIndex].Add(i);
            }
        }

        var order = new List<int>(copy.Length);

        while (queue.TryDequeue(out var index))
        {
            order.Add(index);

            foreach (var child in children[index])
            {
                queue.Enqueue(child);
            }
        }

        if (order.Count != copy.Length)
        {
            throw new ArgumentException("Skeleton hierarchy contains a cycle.", nameof(bones));
        }

        Bones = Array.AsReadOnly(copy);
        EvaluationOrder = order.ToArray();
    }

    public bool TryGetBoneIndex(string name, out int index)
    {
        ArgumentNullException.ThrowIfNull(name);

        return _indices.TryGetValue(name, out index);
    }

    public int GetBoneIndex(string name) => TryGetBoneIndex(name, out var index)
        ? index
        : throw new KeyNotFoundException($"Skeleton has no bone named '{name}'.");

    public SkeletonPose CreatePose()
    {
        return new SkeletonPose(this);
    }
}
