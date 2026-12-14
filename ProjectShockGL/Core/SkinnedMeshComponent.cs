using System.Numerics;
using ProjectShockGL.Animation;
using ProjectShockGL.Rendering;

namespace ProjectShockGL.Core;

/// <summary>Draws ordinary Lit/Unlit skeletal geometry using an AnimationPlayerComponent pose.</summary>
public sealed class SkinnedMeshComponent : RenderComponent
{
    private SkeletalMesh? _fallbackMesh;
    private SkeletonPose? _fallbackPose;
    public SkeletalMesh? Mesh { get; set; }
    public Texture? Texture { get; set; }
    /// <summary>Defaults to the AnimationPlayerComponent on the same owner.</summary>
    public AnimationPlayerComponent? AnimationPlayer { get; set; }
    public bool BackfaceCulling { get; set; } = true;
    public Quaternion LocalRotation { get; set; } = Quaternion.Identity;
    public SkinnedMeshComponent() { Lit = true; }

    public override void Render(RenderQueue queue)
    {
        var mesh = Mesh;
        if (mesh == null || mesh.Primitives.Count == 0) return;
        if (Shader != null || ShaderAsset != null)
            throw new NotSupportedException("SkinnedMeshComponent currently supports the ordinary Lit/Unlit shaders only.");
        var player = AnimationPlayer ?? Owner.GetComponent<AnimationPlayerComponent>();
        SkeletonPose pose;
        if (player != null)
        {
            if (player.IsDestroyed || !ReferenceEquals(player.Mesh, mesh) || player.Pose == null)
                throw new InvalidOperationException("SkinnedMeshComponent and AnimationPlayerComponent must use the same SkeletalMesh.");
            pose = player.Pose;
        }
        else
        {
            if (!ReferenceEquals(_fallbackMesh, mesh)) { _fallbackMesh = mesh; _fallbackPose = mesh.Skeleton.CreatePose(); }
            pose = _fallbackPose!;
        }
        var joints = new Matrix4x4[mesh.JointBoneIndices.Count];
        mesh.CopyJointMatrices(pose, joints);
        var model = Matrix4x4.CreateScale(UseParentScale ? Owner.Transform.Scale * Scale : new Vector3(Scale))
            * Matrix4x4.CreateFromQuaternion(Owner.Transform.Rotation * LocalRotation)
            * Matrix4x4.CreateTranslation(Owner.Transform.Position + Offset);
        var texture = Texture ?? Content.GetWhitePixel();
        foreach (var gpuMesh in Content.GetSkeletalMeshes(mesh))
            queue.Add(new SkinnedMeshCommand { Mesh = gpuMesh, Joints = joints, Model = model, Texture = texture,
                Color = Color, Lit = Lit, IgnoreDepth = IgnoreDepth, BackfaceCulling = BackfaceCulling,
                SurfaceMode = SurfaceMode, AlphaCutoff = AlphaCutoff, RenderOrder = RenderOrder, UseDynamicAmbient = true });
    }

    public override void Destroy()
    {
        Mesh = null;
        AnimationPlayer = null;
        Texture = null;
        _fallbackMesh = null;
        _fallbackPose = null;
        base.Destroy();
    }
}
