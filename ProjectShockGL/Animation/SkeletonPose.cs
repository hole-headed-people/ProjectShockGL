using System.Numerics;

namespace ProjectShockGL.Animation;

/// <summary>Mutable pose belonging to one instance of a shared skeleton. Not thread-safe.</summary>
public sealed class SkeletonPose
{
    private readonly BoneTransform[] _local;
    private readonly Matrix4x4[] _model;

    private readonly PoseBone[] _bones;

    private bool _dirty = true;

    public Skeleton Skeleton { get; }
    public IReadOnlyList<PoseBone> Bones { get; }

    public SkeletonPose(Skeleton skeleton)
    {
        ArgumentNullException.ThrowIfNull(skeleton);

        Skeleton = skeleton;

        _local = skeleton.Bones.Select(b => b.InitialTransform).ToArray();
        _model = new Matrix4x4[skeleton.BoneCount];
        _bones = Enumerable.Range(0, skeleton.BoneCount).Select(i => new PoseBone(this, i)).ToArray();

        Bones = Array.AsReadOnly(_bones);
    }

    public PoseBone GetBone(string name)
    {
        return _bones[Skeleton.GetBoneIndex(name)];
    }

    public bool TryGetBone(string name, out PoseBone? bone)
    {
        var found = Skeleton.TryGetBoneIndex(name, out var index);
        bone = found ? _bones[index] : null;

        return found;
    }

    public void Reset()
    {
        for (var i = 0; i < _local.Length; i++)
        {
            _local[i] = Skeleton.Bones[i].InitialTransform;
        }

        _dirty = true;
    }

    private void Evaluate()
    {
        if (!_dirty)
        {
            return;
        }

        foreach (var index in Skeleton.EvaluationOrder)
        {
            var parent = Skeleton.Bones[index].ParentIndex;
            var local = _local[index].ToMatrix();

            _model[index] = parent < 0 ? local : local * _model[parent];
        }

        _dirty = false;
    }

    /// <summary>A stable handle into this pose, not an Entity. ModelMatrix excludes the scene object's transform.</summary>
    public sealed class PoseBone
    {
        private readonly SkeletonPose _pose;

        public int Index { get; }
        public string Name => _pose.Skeleton.Bones[Index].Name;
        public PoseBone? Parent => _pose.Skeleton.Bones[Index].ParentIndex is var parent && parent >= 0
            ? _pose._bones[parent] : null;

        internal PoseBone(SkeletonPose pose, int index)
        {
            _pose = pose;

            Index = index;
        }

        public BoneTransform LocalTransform
        {
            get => _pose._local[Index];
            set { _pose._local[Index] = value.Validated(); _pose._dirty = true; }
        }

        public Vector3 LocalPosition
        {
            get => LocalTransform.Position;
            set => LocalTransform = LocalTransform with { Position = value };
        }

        public Quaternion LocalRotation
        {
            get => LocalTransform.Rotation;
            set => LocalTransform = LocalTransform with { Rotation = value };
        }

        public Vector3 LocalScale
        {
            get => LocalTransform.Scale;
            set => LocalTransform = LocalTransform with { Scale = value };
        }

        public Matrix4x4 ModelMatrix
        {
            get
            {
                _pose.Evaluate();

                return _pose._model[Index];
            }
        }
    }
}
