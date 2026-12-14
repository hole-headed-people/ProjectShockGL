using System.Numerics;

namespace ProjectShockGL.Animation;

/// <summary>Shared immutable glTF geometry and rig data. No GPU objects or playback state.</summary>
public sealed class SkeletalMesh
{
    public IReadOnlyList<SkeletalMeshPrimitive> Primitives { get; }
    public Skeleton Skeleton { get; }
    public IReadOnlyList<AnimationClip> Clips { get; }
    /// <summary>glTF node index for each bone (including helper/ancestor nodes).</summary>
    public IReadOnlyList<int> SourceNodeIndices { get; }
    /// <summary>Bone indices in glTF skin.joints order, used by JOINTS vertex attributes.</summary>
    public IReadOnlyList<int> JointBoneIndices { get; }
    /// <summary>Inverse bind matrices in exactly the same order as JointBoneIndices.</summary>
    public IReadOnlyList<Matrix4x4> InverseBindMatrices { get; }
    /// <summary>Included bone indices of nodes referencing this skin. Not joint palette indices.</summary>
    public IReadOnlyList<int> SkinnedMeshBoneIndices { get; }
    private readonly Dictionary<string, AnimationClip> _clips = new(StringComparer.Ordinal);

    internal SkeletalMesh(Skeleton skeleton, AnimationClip[] clips, int[] sourceNodes, int[] joints,
        Matrix4x4[] inverseBindMatrices, int[] meshNodes, SkeletalMeshPrimitive[] primitives)
    {
        Skeleton = skeleton;
        Primitives = Array.AsReadOnly((SkeletalMeshPrimitive[])primitives.Clone());

        foreach (var clip in clips)
        {
            if (!_clips.TryAdd(clip.Name, clip))
            {
                throw new InvalidDataException($"Duplicate animation name '{clip.Name}'.");
            }

            clip.ValidateSkeleton(skeleton);
        }

        Clips = Array.AsReadOnly((AnimationClip[])clips.Clone());
        SourceNodeIndices = Array.AsReadOnly((int[])sourceNodes.Clone());
        JointBoneIndices = Array.AsReadOnly((int[])joints.Clone());
        InverseBindMatrices = Array.AsReadOnly((Matrix4x4[])inverseBindMatrices.Clone());
        SkinnedMeshBoneIndices = Array.AsReadOnly((int[])meshNodes.Clone());
    }

    public AnimationClip GetClip(string name)
    {
        return _clips.TryGetValue(name, out var clip)
            ? clip
            : throw new KeyNotFoundException($"Skeletal mesh has no clip named '{name}'.");
    }

    public bool TryGetClip(string name, out AnimationClip? clip)
    {
        return _clips.TryGetValue(name, out clip);
    }

    /// <summary>Joint palette in model space. The glTF skinned mesh node transform is intentionally not applied.</summary>
    public void CopyJointMatrices(SkeletonPose pose, Span<Matrix4x4> destination)
    {
        ArgumentNullException.ThrowIfNull(pose);
        if (!ReferenceEquals(pose.Skeleton, Skeleton)) throw new ArgumentException("Pose must belong to this mesh's skeleton.", nameof(pose));
        if (destination.Length < JointBoneIndices.Count) throw new ArgumentException("Joint palette destination is too small.", nameof(destination));
        for (var i = 0; i < JointBoneIndices.Count; i++)
            destination[i] = InverseBindMatrices[i] * pose.Bones[JointBoneIndices[i]].ModelMatrix;
    }
    public static SkeletalMesh Read(string path)
    {
        return GltfSkeletonLoader.Read(path);
    }
}
