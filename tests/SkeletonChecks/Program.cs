using System.Numerics;
using ProjectShockGL.Animation;

static void Check(bool value) { if (!value) throw new Exception("Check failed"); }
static void Near(Vector3 a, Vector3 b) => Check(Vector3.Distance(a, b) < .0001f);
static void Reject(Action action) { try { action(); } catch (ArgumentException) { return; } throw new Exception("Expected rejection"); }
var input = new[] {
    new SkeletonBone("Tip", 1, BoneTransform.Identity with { Position = Vector3.UnitX }),
    new SkeletonBone("Root", -1, BoneTransform.Identity with { Position = new Vector3(3, 0, 0) }) };
var skeleton = new Skeleton(input);
input[0] = new SkeletonBone("Changed", -1, BoneTransform.Identity);
var a = skeleton.CreatePose();
var b = skeleton.CreatePose();
Check(a.GetBone("Tip").Parent == a.GetBone("Root"));
Check(!a.TryGetBone("missing", out var missing) && missing == null);
Check(!skeleton.TryGetBoneIndex("tip", out _));
try { a.GetBone("missing"); throw new Exception("Expected missing bone"); } catch (KeyNotFoundException) { }
Near(a.GetBone("Tip").ModelMatrix.Translation, new Vector3(4, 0, 0));
a.GetBone("Root").LocalRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
Near(a.GetBone("Tip").ModelMatrix.Translation, new Vector3(3, 1, 0));
Near(b.GetBone("Tip").ModelMatrix.Translation, new Vector3(4, 0, 0));
a.GetBone("Root").LocalScale = new Vector3(2);
Near(a.GetBone("Tip").ModelMatrix.Translation, new Vector3(3, 2, 0));
a.Reset();
Near(a.GetBone("Tip").ModelMatrix.Translation, new Vector3(4, 0, 0));
Check(skeleton.Bones[1].InitialTransform.Rotation == Quaternion.Identity);
Reject(() => a.GetBone("Root").LocalRotation = default);
Reject(() => a.GetBone("Root").LocalPosition = new Vector3(float.NaN));
Near(a.GetBone("Tip").ModelMatrix.Translation, new Vector3(4, 0, 0));
Reject(() => new Skeleton([new("A", 1, BoneTransform.Identity), new("B", 0, BoneTransform.Identity)]));
Reject(() => new Skeleton([new("A", 2, BoneTransform.Identity)]));
Reject(() => new Skeleton([new("A", 0, BoneTransform.Identity)]));
Reject(() => new Skeleton([new("A", -1, BoneTransform.Identity), new("A", -1, BoneTransform.Identity)]));
Reject(() => new Skeleton([new(" ", -1, BoneTransform.Identity)]));
Check(new Skeleton([]).CreatePose().Bones.Count == 0);
Check(new Skeleton([new("A", -1, BoneTransform.Identity), new("B", -1, BoneTransform.Identity)]).CreatePose().GetBone("B").Parent == null);
Console.WriteLine("All skeleton checks passed.");
