using System.Numerics;
using ProjectShockGL.Animation;

var checks = 0;
void Check(bool v) { checks++; if (!v) throw new Exception($"Failed check {checks}"); }
void Near(Vector3 a, Vector3 b) => Check(Vector3.Distance(a, b) < .0001f);
void Reject(Action a) { try { a(); } catch (ArgumentException) { checks++; return; } throw new Exception("Expected validation error"); }
var keys = new[] { new AnimationKey<Vector3>(1, Vector3.Zero), new AnimationKey<Vector3>(3, new Vector3(2)) };
var linear = new Vector3AnimationTrack(keys);
Near(linear.Sample(-1), Vector3.Zero);
Near(linear.Sample(1), Vector3.Zero);
Near(linear.Sample(2), Vector3.One);
Near(linear.Sample(3), new Vector3(2));
Near(linear.Sample(99), new Vector3(2));
var step = new Vector3AnimationTrack(keys, AnimationInterpolation.Step);
Near(step.Sample(2.99f), Vector3.Zero);
Near(step.Sample(3), new Vector3(2));
var cubic = new Vector3AnimationTrack([
    new(0, Vector3.Zero, default, Vector3.UnitX),
    new(2, Vector3.Zero, Vector3.Zero, default)], AnimationInterpolation.Cubic);
Near(cubic.Sample(1), new Vector3(.25f, 0, 0)); // Hermite must multiply derivatives by two seconds.
Near(new Vector3AnimationTrack([new(0, new Vector3(-2, 0, 3))]).Sample(10), new Vector3(-2, 0, 3));
var end = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
var rotations = new QuaternionAnimationTrack([new(0, Quaternion.Identity), new(2, end)]);
Near(Vector3.Transform(Vector3.UnitX, rotations.Sample(1)), new Vector3(MathF.Sqrt(.5f), MathF.Sqrt(.5f), 0));
var opposite = new QuaternionAnimationTrack([new(0, Quaternion.Identity), new(1, -Quaternion.Identity)]);
Check(MathF.Abs(Quaternion.Dot(opposite.Sample(.5f), Quaternion.Identity)) > .9999f);
var cubicRotation = new QuaternionAnimationTrack([new(0, Quaternion.Identity), new(2, end)], AnimationInterpolation.Cubic);
Check(MathF.Abs(cubicRotation.Sample(1).Length() - 1) < .00001f);
Near(Vector3.Transform(Vector3.UnitX, cubicRotation.Sample(1)), new Vector3(MathF.Sqrt(.5f), MathF.Sqrt(.5f), 0));
var stepRotation = new QuaternionAnimationTrack([new(0, Quaternion.Identity), new(2, end)], AnimationInterpolation.Step);
Check(stepRotation.Sample(1) == Quaternion.Identity);
Check(stepRotation.Sample(2) == Quaternion.Normalize(end));
var boneTrack = new BoneAnimationTrack("Root", linear, rotations, cubic);
var source = new[] { boneTrack };
var clip = new AnimationClip("Sway", 3, source);
source[0] = new BoneAnimationTrack("Other", linear);
keys[0] = new(0, new Vector3(99));
Near(linear.Sample(1), Vector3.Zero);
Check(clip.Tracks[0] == boneTrack && clip.TryGetTrack("Root", out var found) && found == boneTrack);
Check(!clip.TryGetTrack("root", out _));
try { ((IList<BoneAnimationTrack>)clip.Tracks).Add(boneTrack); throw new Exception("Mutable tracks"); } catch (NotSupportedException) { checks++; }

clip.ValidateSkeleton(new Skeleton([new("Root", -1, BoneTransform.Identity)]));
Reject(() => clip.ValidateSkeleton(new Skeleton([])));
Reject(() => new AnimationClip("Sway", 2, [boneTrack]));
Reject(() => new AnimationClip("Sway", 3, [boneTrack, boneTrack]));
Reject(() => new AnimationClip(" ", 3, []));
Reject(() => new AnimationClip("Sway", float.NaN, []));
Reject(() => new AnimationClip("Sway", -1, []));
Check(new AnimationClip("Still", 0, [new("Root", new Vector3AnimationTrack([new(0, Vector3.Zero)]))]).Duration == 0);
Reject(() => new BoneAnimationTrack("Root"));
Reject(() => new BoneAnimationTrack("", linear));
Reject(() => new Vector3AnimationTrack([]));
Reject(() => new Vector3AnimationTrack([new(-1, Vector3.Zero)]));
Reject(() => new Vector3AnimationTrack([new(float.PositiveInfinity, Vector3.Zero)]));
Reject(() => new Vector3AnimationTrack([new(1, Vector3.Zero), new(1, Vector3.One)]));
Reject(() => new Vector3AnimationTrack([new(2, Vector3.Zero), new(1, Vector3.One)]));
Reject(() => new Vector3AnimationTrack([new(0, new Vector3(float.NaN))]));
Reject(() => new Vector3AnimationTrack([new(0, Vector3.Zero, new Vector3(float.NaN))], AnimationInterpolation.Cubic));
Reject(() => new Vector3AnimationTrack([new(0, Vector3.Zero)], (AnimationInterpolation)99));
Reject(() => linear.Sample(float.NaN));
Reject(() => rotations.Sample(float.PositiveInfinity));
Reject(() => new QuaternionAnimationTrack([new(0, default)]));
Reject(() => new QuaternionAnimationTrack([new(0, new Quaternion(0, 0, 0, 2))]));
Reject(() => new QuaternionAnimationTrack([new(0, Quaternion.Identity, new Quaternion(float.NaN, 0, 0, 0))]));
var singular = new QuaternionAnimationTrack([new(0, Quaternion.Identity), new(1, -Quaternion.Identity)], AnimationInterpolation.Cubic);
try { singular.Sample(.5f); throw new Exception("Expected singular cubic rejection"); } catch (InvalidOperationException) { checks++; }
Console.WriteLine($"All {checks} animation clip checks passed.");
