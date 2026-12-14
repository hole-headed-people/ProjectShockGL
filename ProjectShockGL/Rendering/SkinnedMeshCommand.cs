using System.Numerics;

namespace ProjectShockGL.Rendering;

internal sealed class SkinnedMeshCommand : RenderCommand
{
    internal required Mesh Mesh { get; init; }
    internal required Matrix4x4[] Joints { get; init; }
    internal required Matrix4x4 Model { get; init; }
    internal required Texture Texture { get; init; }
    internal required Color Color { get; init; }
    internal bool Lit { get; init; }
    internal bool IgnoreDepth { get; init; }
    internal bool BackfaceCulling { get; init; }
    internal override bool IsOverlay => IgnoreDepth;
    internal override Vector3 SortPosition => Model.Translation;
    public override void Execute(Graphics graphics)
        => graphics.DrawSkinnedMesh(Mesh, Joints, Model, Texture, Color, Lit, IgnoreDepth, BackfaceCulling, SurfaceMode, AlphaCutoff);
}
