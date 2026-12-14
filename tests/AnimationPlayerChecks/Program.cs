using System.Numerics;
using ProjectShockGL;
using ProjectShockGL.Animation;
using ProjectShockGL.Core;
using GameObject = ProjectShockGL.Core.Object;

var count = 0;
void Check(bool condition) { count++; if (!condition) throw new Exception($"Failed check {count}"); }
void Near(double a, double b) => Check(Math.Abs(a - b) < .00001);
void Vector(Vector3 a, Vector3 b) => Check(Vector3.Distance(a, b) < .0001f);
void Rotation(Quaternion a, Quaternion b) => Check(MathF.Abs(Quaternion.Dot(a, b)) > .9999f);
void Reject<T>(Action action) where T : Exception
{
    try { action(); } catch (T) { count++; return; }
    throw new Exception($"Expected {typeof(T).Name}");
}
var directory = Path.Combine(Path.GetTempPath(), "ShockGL-Player-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try
{
    using var bytes = new MemoryStream();
    using (var writer = new BinaryWriter(bytes, System.Text.Encoding.UTF8, leaveOpen: true))
        foreach (var value in new float[] { 0, 2, 3, 0, 0, 5, 0, 0 }) writer.Write(value);
    var base64 = Convert.ToBase64String(bytes.ToArray());
    var path = Path.Combine(directory, "Rig.gltf");
    File.WriteAllText(path, $$$"""
    {"asset":{"version":"2.0"},"nodes":[
      {"name":"Root","translation":[3,0,0],"children":[1]},
      {"name":"Tip","translation":[0,1,0]}],"skins":[{"joints":[0,1]}],
      "buffers":[{"byteLength":32,"uri":"data:application/octet-stream;base64,{{{base64}}}"}],
      "bufferViews":[{"buffer":0,"byteOffset":0,"byteLength":8},{"buffer":0,"byteOffset":8,"byteLength":24}],
      "accessors":[{"bufferView":0,"componentType":5126,"count":2,"type":"SCALAR","min":[0],"max":[2]},
        {"bufferView":1,"componentType":5126,"count":2,"type":"VEC3"}],
      "animations":[{"name":"Move","samplers":[{"input":0,"output":1}],
        "channels":[{"sampler":0,"target":{"node":0,"path":"translation"}}]}]}
    """);
    var mesh = SkeletalMesh.Read(path);
    AnimationPlayerComponent NewPlayer() => new() { Mesh = mesh };
    var player = NewPlayer();
    var pose = player.Pose!;
    Check(player.State == AnimationPlaybackState.Stopped && player.CurrentClip == null);
    Vector(pose.GetBone("Tip").ModelMatrix.Translation, new Vector3(3, 1, 0));
    var completed = 0;
    player.Completed += clip => { Check(clip == player.CurrentClip); completed++; };
    player.Play("Move");
    Check(player.IsPlaying && player.CurrentTime == 0 && player.Duration == 2);
    player.Update(.5f);
    Near(player.CurrentTime, .5);
    Vector(pose.GetBone("Root").LocalPosition, new Vector3(3.5f, 0, 0));
    player.Pause();
    player.Pause();
    player.Update(1);
    Check(player.IsPaused);
    Near(player.CurrentTime, .5);
    player.Resume();
    player.Speed = 2;
    player.Update(.25f);
    Near(player.CurrentTime, 1);
    player.Speed = 0;
    player.Update(100);
    Near(player.CurrentTime, 1);
    Check(player.IsPlaying);
    player.Speed = 1;
    player.Update(10);
    Check(player.State == AnimationPlaybackState.Completed && completed == 1);
    Near(player.CurrentTime, 2);
    Vector(pose.GetBone("Root").LocalPosition, new Vector3(5, 0, 0));
    player.Update(1);
    player.Resume();
    Check(player.State == AnimationPlaybackState.Completed && completed == 1);
    player.Stop();
    Check(player.State == AnimationPlaybackState.Stopped && completed == 1);
    Near(player.CurrentTime, 0);
    Vector(pose.GetBone("Root").LocalPosition, new Vector3(3, 0, 0));
    player.Resume();
    Check(!player.IsPlaying);

    player.Play("Move", loop: true);
    player.Update(6.5f);
    Near(player.CurrentTime, .5);
    player.Update(1.5f);
    Near(player.CurrentTime, 0);
    Check(player.IsPlaying && completed == 1);
    player.Play("Move");
    Near(player.CurrentTime, 0);
    Check(!player.Loop && ReferenceEquals(pose, player.Pose));
    player.Update(.5f);
    var before = pose.GetBone("Root").LocalTransform;
    Reject<KeyNotFoundException>(() => player.Play("Missing"));
    Reject<ArgumentException>(() => player.Play(new AnimationClip("Bad", 1, [new("Missing", position: new([new(0, Vector3.Zero)]))])));
    Check(player.IsPlaying && player.CurrentTime == .5 && pose.GetBone("Root").LocalTransform == before);

    // Missing channels and bones start from the skeleton, never from a previous clip.
    var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
    var turnClip = new AnimationClip("Turn", 2, [new("Root", rotation: new([new(0, turn)]))]);
    player.Play(turnClip);
    Rotation(pose.GetBone("Root").LocalRotation, turn);
    Vector(pose.GetBone("Tip").ModelMatrix.Translation, new Vector3(2, 0, 0));
    player.Play("Move");
    Rotation(pose.GetBone("Root").LocalRotation, Quaternion.Identity);
    Vector(pose.GetBone("Root").LocalPosition, new Vector3(3, 0, 0));
    Vector(pose.GetBone("Tip").LocalPosition, Vector3.UnitY);

    // Overrides persist and are applied immediately, including while paused/stopped.
    player.SetBoneRotation("Root", turn);
    player.Update(.5f);
    Rotation(pose.GetBone("Root").LocalRotation, turn);
    player.Pause();
    player.SetBoneRotation("Root", Quaternion.Identity);
    Rotation(pose.GetBone("Root").LocalRotation, Quaternion.Identity);
    player.SetBoneRotation("Root", turn);
    player.Stop();
    Rotation(pose.GetBone("Root").LocalRotation, turn);
    player.ClearBoneOverrides();
    Rotation(pose.GetBone("Root").LocalRotation, Quaternion.Identity);
    var localOffset = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2);
    player.Play(turnClip);
    player.SetBoneRotation("Root", localOffset, additive: true);
    var expectedMatrix = Matrix4x4.CreateFromQuaternion(localOffset) * Matrix4x4.CreateFromQuaternion(turn);
    var actualMatrix = Matrix4x4.CreateFromQuaternion(pose.GetBone("Root").LocalRotation);
    Vector(Vector3.TransformNormal(Vector3.UnitY, actualMatrix), Vector3.TransformNormal(Vector3.UnitY, expectedMatrix));
    player.ClearBoneOverride("Root");
    Rotation(pose.GetBone("Root").LocalRotation, turn);
    Reject<ArgumentException>(() => player.SetBoneRotation("Root", default));
    Reject<KeyNotFoundException>(() => player.SetBoneRotation("missing", turn));
    Rotation(pose.GetBone("Root").LocalRotation, turn);

    // A second instance shares the asset but never its pose or playback time.
    var second = NewPlayer();
    second.Play("Move");
    second.Update(1);
    Check(!ReferenceEquals(second.Pose, pose));
    Vector(second.Pose!.GetBone("Root").LocalPosition, new Vector3(4, 0, 0));
    Vector(pose.GetBone("Root").LocalPosition, new Vector3(3, 0, 0));
    var samePose = second.Pose;
    second.Mesh = mesh;
    Check(ReferenceEquals(samePose, second.Pose) && second.CurrentTime == 1);
    second.Mesh = SkeletalMesh.Read(path);
    Check(second.State == AnimationPlaybackState.Stopped && second.CurrentClip == null && !ReferenceEquals(samePose, second.Pose));
    second.Mesh = null;
    Check(second.Pose == null);
    Reject<InvalidOperationException>(() => second.Play("Move"));
    second.Stop();

    foreach (var value in new[] { -1f, float.NaN, float.PositiveInfinity })
    {
        Reject<ArgumentOutOfRangeException>(() => player.Speed = value);
        Reject<ArgumentOutOfRangeException>(() => player.Update(value));
    }
    var zero = new AnimationClip("Zero", 0, [new("Root", position: new([new(0, Vector3.One)]))]);
    var zeroPlayer = NewPlayer();
    var zeroCompleted = 0;
    zeroPlayer.Completed += _ => zeroCompleted++;
    zeroPlayer.Play(zero, loop: true);
    zeroPlayer.Update(100);
    Check(zeroPlayer.State == AnimationPlaybackState.Completed && zeroPlayer.CurrentTime == 0 && zeroCompleted == 1);
    Vector(zeroPlayer.Pose!.GetBone("Root").LocalPosition, Vector3.One);
    zeroPlayer.Play(zero);
    Check(zeroCompleted == 2);

    // A completion callback can start a different playback without a stale state write afterwards.
    var reentrant = NewPlayer();
    reentrant.Completed += _ => reentrant.Play("Move", loop: true);
    reentrant.Play("Move");
    reentrant.Update(2);
    Check(reentrant.IsPlaying && reentrant.Loop && reentrant.CurrentTime == 0);
    reentrant.Update(.25f);
    Near(reentrant.CurrentTime, .25);

    // Invalid intermediate cubic samples leave the last valid time and entire pose intact.
    var singular = new AnimationClip("Singular", 1, [new("Root", rotation: new([
        new(0, Quaternion.Identity), new(1, -Quaternion.Identity)], AnimationInterpolation.Cubic))]);
    player.Play(singular);
    var valid = pose.GetBone("Root").LocalTransform;
    Reject<InvalidOperationException>(() => player.Update(.5f));
    Check(player.CurrentTime == 0 && pose.GetBone("Root").LocalTransform == valid && player.IsPlaying);
    player.Stop();
    player.Play("Move", loop: true);
    player.Speed = float.MaxValue;
    player.Update(float.MaxValue);
    Check(double.IsFinite(player.CurrentTime) && player.CurrentTime >= 0 && player.CurrentTime < 2);

    // Live source and target clocks both advance during the fade.
    var fader = NewPlayer();
    var far = new AnimationClip("Far", 4, [new("Root", position: new([new(0, new Vector3(10, 0, 0))]))]);
    var farther = new AnimationClip("Farther", 4, [new("Root", position: new([new(0, new Vector3(20, 0, 0))]))]);
    var fadePose = fader.Pose!;
    fader.Play("Move"); fader.Update(.5f);
    fader.CrossFade(far, 1);
    Check(fader.IsFading && fader.FadeProgress == 0 && fader.CurrentClip == far && fader.CurrentTime == 0);
    Vector(fadePose.GetBone("Root").LocalPosition, new Vector3(3.5f, 0, 0));
    fader.Update(.5f);
    Near(fader.FadeProgress, .5); Near(fader.CurrentTime, .5);
    Vector(fadePose.GetBone("Root").LocalPosition, new Vector3(7, 0, 0)); // source=4, target=10
    fader.Pause(); fader.Update(1);
    Near(fader.FadeProgress, .5); Near(fader.CurrentTime, .5);
    fader.Resume(); fader.Speed = 0; fader.Update(1);
    Near(fader.FadeProgress, .5);
    fader.Speed = 2; fader.Update(.25f);
    Check(!fader.IsFading && fader.IsPlaying && ReferenceEquals(fadePose, fader.Pose));
    Near(fader.CurrentTime, 1);
    Vector(fadePose.GetBone("Root").LocalPosition, new Vector3(10, 0, 0));

    // Interrupt from the current mixed pose, not from either clip's endpoint.
    fader.Speed = 1; fader.Play("Move"); fader.Update(.5f); fader.CrossFade(far, 1); fader.Update(.5f);
    fader.CrossFade(farther, 1);
    Vector(fadePose.GetBone("Root").LocalPosition, new Vector3(7, 0, 0));
    fader.Update(.5f);
    Vector(fadePose.GetBone("Root").LocalPosition, new Vector3(13.5f, 0, 0));
    fader.CrossFade(far, 1);
    Vector(fadePose.GetBone("Root").LocalPosition, new Vector3(13.5f, 0, 0));
    fader.Stop();
    Check(!fader.IsFading && fader.State == AnimationPlaybackState.Stopped && fader.CurrentTime == 0);
    Vector(fadePose.GetBone("Root").LocalPosition, new Vector3(3, 0, 0));
    fader.Resume(); Check(!fader.IsPlaying);

    // Position, shortest-path rotation and scale are blended; missing channels use the initial pose.
    var shape = new AnimationClip("Shape", 4, [new("Root", rotation: new([new(0, turn)]), scale: new([new(0, new Vector3(3))]))]);
    fader.CrossFade(shape, 1); fader.Update(.5f);
    Rotation(fadePose.GetBone("Root").LocalRotation, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 4));
    Vector(fadePose.GetBone("Root").LocalScale, new Vector3(2));
    Vector(fadePose.GetBone("Root").LocalPosition, new Vector3(3, 0, 0));
    fader.Update(.5f);
    Rotation(fadePose.GetBone("Root").LocalRotation, turn);
    fader.CrossFade(far, 1); fader.Update(.5f);
    Vector(fadePose.GetBone("Root").LocalScale, new Vector3(2));
    Rotation(fadePose.GetBone("Root").LocalRotation, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 4));
    var negativeTurn = new AnimationClip("Negative", 4, [new("Root", rotation: new([new(0, -turn)]))]);
    fader.Play(turnClip); fader.CrossFade(negativeTurn, 1); fader.Update(.5f);
    Rotation(fadePose.GetBone("Root").LocalRotation, turn);

    // Overrides are applied once AFTER blending, including interrupted fades and paused edits.
    fader.ClearBoneOverrides(); fader.Play(turnClip); fader.SetBoneRotation("Root", localOffset, additive: true);
    var beforeFadeRotation = fadePose.GetBone("Root").LocalRotation;
    fader.CrossFade(far, 1);
    Rotation(fadePose.GetBone("Root").LocalRotation, beforeFadeRotation);
    fader.Update(.5f);
    var expectedFadeRotation = Quaternion.Concatenate(localOffset, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 4));
    Rotation(fadePose.GetBone("Root").LocalRotation, expectedFadeRotation);
    fader.CrossFade(farther, 1);
    Rotation(fadePose.GetBone("Root").LocalRotation, expectedFadeRotation);
    fader.Pause(); fader.ClearBoneOverrides();
    Rotation(fadePose.GetBone("Root").LocalRotation, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 4));
    fader.SetBoneRotation("Root", turn);
    fader.Resume(); fader.Update(.5f);
    Rotation(fadePose.GetBone("Root").LocalRotation, turn);
    fader.Stop(); Rotation(fadePose.GetBone("Root").LocalRotation, turn);
    fader.ClearBoneOverrides(); Rotation(fadePose.GetBone("Root").LocalRotation, Quaternion.Identity);

    // Looping is retained independently on the outgoing source and incoming target.
    fader.Play("Move", loop: true); fader.Update(1.75f); fader.CrossFade(far, 1, loop: true); fader.Update(.5f);
    Vector(fadePose.GetBone("Root").LocalPosition, new Vector3(6.625f, 0, 0)); // source wraps to 3.25
    fader.CrossFade(mesh.GetClip("Move"), 4, loop: true); fader.Update(2.5f);
    Near(fader.CurrentTime, .5); Near(fader.FadeProgress, .625);
    fader.Update(2); Check(!fader.IsFading && fader.IsPlaying && fader.Loop);
    Near(fader.CurrentTime, .5);

    // A short target holds its endpoint until the blend finishes; the outgoing clip never completes publicly.
    var completionPlayer = NewPlayer(); var fadeCompletions = new List<AnimationClip>();
    completionPlayer.Completed += fadeCompletions.Add;
    var shortClip = new AnimationClip("Short", .25f, [new("Root", position: new([new(0, Vector3.One)]))]);
    completionPlayer.Play("Move"); completionPlayer.Update(1.9f);
    completionPlayer.CrossFade(shortClip, 1); completionPlayer.Update(.5f);
    Check(completionPlayer.IsFading && completionPlayer.IsPlaying && fadeCompletions.Count == 0);
    Near(completionPlayer.CurrentTime, .25);
    completionPlayer.Update(.5f); completionPlayer.Update(1);
    Check(!completionPlayer.IsFading && completionPlayer.State == AnimationPlaybackState.Completed
        && fadeCompletions.Count == 1 && fadeCompletions[0] == shortClip);
    completionPlayer.CrossFade(zero, .5f, loop: true);
    Check(completionPlayer.IsPlaying && completionPlayer.IsFading && fadeCompletions.Count == 1);
    completionPlayer.Update(.25f); Check(completionPlayer.IsPlaying);
    completionPlayer.Update(.25f); completionPlayer.Update(1);
    Check(completionPlayer.State == AnimationPlaybackState.Completed && fadeCompletions.Count == 2 && fadeCompletions[1] == zero);

    // From paused/stopped states CrossFade acts like Play, using the current pose as its source.
    fader.Play("Move"); fader.Update(.5f); fader.Pause(); fader.CrossFade(far, 1); fader.Update(.5f);
    Check(fader.IsPlaying);
    Vector(fadePose.GetBone("Root").LocalPosition, new Vector3(6.75f, 0, 0));
    fader.CrossFade("Move", 0, loop: true);
    Check(fader.IsPlaying && !fader.IsFading && fader.CurrentTime == 0 && fader.Loop);
    fader.CrossFade(far, 1); fader.Update(.25f);
    var preserved = fadePose.GetBone("Root").LocalTransform;
    foreach (var invalid in new[] { -1f, float.NaN, float.PositiveInfinity })
        Reject<ArgumentOutOfRangeException>(() => fader.CrossFade(far, invalid));
    Reject<KeyNotFoundException>(() => fader.CrossFade("Missing", 1));
    Reject<ArgumentException>(() => fader.CrossFade(new AnimationClip("Wrong", 1, [new("Missing", position: new([new(0, Vector3.Zero)]))]), 1));
    Check(fader.IsFading && fader.CurrentTime == .25 && fader.FadeProgress == .25 && fadePose.GetBone("Root").LocalTransform == preserved);
    fader.Play("Move"); Check(!fader.IsFading);

    // Sampling failures keep BOTH clocks, blend progress and the complete visible pose unchanged.
    fader.Play(singular); fader.CrossFade(far, 1);
    var validFadePose = fadePose.GetBone("Root").LocalTransform;
    Reject<InvalidOperationException>(() => fader.Update(.5f));
    Check(fader.CurrentTime == 0 && fader.FadeProgress == 0 && fadePose.GetBone("Root").LocalTransform == validFadePose);
    fader.Play(singular); fader.CrossFade(far, .25f); fader.Update(.5f);
    Check(!fader.IsFading && fader.IsPlaying); // Don't sample the already fully faded-out singular source.
    fader.CrossFade(singular, 1);
    validFadePose = fadePose.GetBone("Root").LocalTransform;
    Reject<InvalidOperationException>(() => fader.Update(.5f));
    Check(fader.CurrentTime == 0 && fader.FadeProgress == 0 && fadePose.GetBone("Root").LocalTransform == validFadePose);
    fader.Mesh = SkeletalMesh.Read(path); Check(!fader.IsFading && fader.State == AnimationPlaybackState.Stopped);
    fader.CrossFade(far, 1); fader.Destroy();
    Check(!fader.IsFading && fader.Pose == null);
    Reject<ObjectDisposedException>(() => fader.CrossFade(far, 1));
    var callbackFade = NewPlayer();
    callbackFade.Completed += _ => callbackFade.CrossFade(far, 1, loop: true);
    callbackFade.Play(shortClip); callbackFade.Update(1);
    Check(callbackFade.IsFading && callbackFade.IsPlaying && callbackFade.CurrentClip == far);
    // World supplies scaled delta: do not multiply by TimeScale a second time.
    var world = new World();
    var obj = world.Spawn<GameObject>();
    var attached = obj.AddComponent<AnimationPlayerComponent>();
    attached.Mesh = mesh;
    attached.Play("Move");
    var oldScale = Time.TimeScale;
    try
    {
        Time.TimeScale = .5f;
        world.Update(.5f);
        Near(attached.CurrentTime, .5);
        world.Update(0);
        Near(attached.CurrentTime, .5);
        attached.IsEnabled = false;
        world.Update(.5f);
        Near(attached.CurrentTime, .5);
        attached.IsEnabled = true;
        obj.SetActive(false);
        world.Update(.5f);
        Near(attached.CurrentTime, .5);
        obj.SetActive(true);
        world.Update(.5f);
        Near(attached.CurrentTime, 1);
    }
    finally { Time.TimeScale = oldScale; world.Clear(); }
    Check(attached.IsDestroyed && attached.Mesh == null && attached.Pose == null && attached.CurrentClip == null);
    Reject<ObjectDisposedException>(() => attached.Play("Move"));
    Reject<ObjectDisposedException>(() => attached.Speed = 1);
    player.Destroy();
    player.Destroy();
    Reject<ObjectDisposedException>(() => player.SetBoneRotation("Root", turn));
    Console.WriteLine($"All {count} animation player checks passed.");
}
finally { Directory.Delete(directory, recursive: true); }
