using System.Numerics;
using ProjectShockGL.Animation;

namespace ProjectShockGL.Core;

/// <summary>Clip playback and cross-fades with one independent pose. Update receives the engine's already scaled delta time.</summary>
public sealed class AnimationPlayerComponent : Component
{
    /// <summary>Once per natural completion, after any cross-fade finishes. Zero-duration clips complete even with Loop. Never raised by Stop.</summary>
    public event Action<AnimationClip>? Completed;

    private readonly record struct BoundTrack(int BoneIndex, BoneAnimationTrack Track);
    private readonly record struct RotationOverride(Quaternion Rotation, bool Additive);

    private readonly record struct Transition(AnimationClip? SourceClip, BoundTrack[] Tracks, double Time,
        bool Loop, BoneTransform[]? Snapshot, double Elapsed, float Duration);

    private Transition? _transition;

    private BoneTransform[] _basePose = [];
    private BoneTransform[] _sourceScratch = [];
    private BoneTransform[] _result = [];

    private SkeletalMesh? _mesh;

    private BoundTrack[] _tracks = [];

    private BoneTransform[] _scratch = [];
    private RotationOverride?[] _rotations = [];

    private double _time;
    private float _speed = 1;
    private bool _loop;

    /// <summary>Assigning a different resource creates a new pose and clears playback and manual overrides.</summary>
    public SkeletalMesh? Mesh
    {
        get => _mesh;
        set
        {
            ObjectDisposedException.ThrowIf(IsDestroyed, this);

            if (ReferenceEquals(value, _mesh))
            {
                return;
            }

            var pose = value?.Skeleton.CreatePose();
            var scratch = new BoneTransform[value?.Skeleton.BoneCount ?? 0];
            var rotations = new RotationOverride?[scratch.Length];

            _mesh = value;

            Pose = pose;

            _scratch = scratch;
            _basePose = pose?.Bones.Select(b => b.LocalTransform).ToArray() ?? [];

            _sourceScratch = new BoneTransform[scratch.Length];
            _result = new BoneTransform[scratch.Length];

            _transition = null;
            _rotations = rotations;

            _tracks = [];

            CurrentClip = null;

            _time = 0;

            State = AnimationPlaybackState.Stopped;
        }
    }

    public SkeletonPose? Pose { get; private set; }
    public AnimationClip? CurrentClip { get; private set; }

    public double CurrentTime => _time;
    public float Duration => CurrentClip?.Duration ?? 0;

    public AnimationPlaybackState State { get; private set; } = AnimationPlaybackState.Stopped;

    public bool IsPlaying => State == AnimationPlaybackState.Playing;
    public bool IsPaused => State == AnimationPlaybackState.Paused;

    public bool IsFading => _transition.HasValue;

    /// <summary>0..1 during a transition; 1 when no transition is active.</summary>
    public float FadeProgress => _transition is { } fade ? (float)(fade.Elapsed / fade.Duration) : 1;

    public float Speed
    {
        get => _speed;
        set
        {
            ObjectDisposedException.ThrowIf(IsDestroyed, this);

            if (!float.IsFinite(value) || value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            _speed = value;
        }
    }

    public bool Loop
    {
        get => _loop;
        set { ObjectDisposedException.ThrowIf(IsDestroyed, this); _loop = value; }
    }

    public void Play(string name, bool loop = false)
    {
        ObjectDisposedException.ThrowIf(IsDestroyed, this);

        if (_mesh == null)
        {
            throw new InvalidOperationException("Assign Mesh before playing an animation.");
        }

        Play(_mesh.GetClip(name), loop);
    }

    /// <summary>Also accepts clips created in code. All targeted bone names must exist in the assigned mesh.</summary>
    public void Play(AnimationClip clip, bool loop = false)
    {
        ObjectDisposedException.ThrowIf(IsDestroyed, this);
        ArgumentNullException.ThrowIfNull(clip);

        if (_mesh == null)
        {
            throw new InvalidOperationException("Assign Mesh before playing an animation.");
        }

        // Validate and sample before changing playback. Invalid clips leave the current state/pose intact.
        clip.ValidateSkeleton(_mesh.Skeleton);

        var tracks = clip.Tracks.Select(t => new BoundTrack(_mesh.Skeleton.GetBoneIndex(t.BoneName), t)).ToArray();
        Evaluate(tracks, 0, true);

        _transition = null;
        _tracks = tracks;

        CurrentClip = clip;

        _time = 0;
        _loop = loop;

        State = clip.Duration == 0 ? AnimationPlaybackState.Completed : AnimationPlaybackState.Playing;

        if (State == AnimationPlaybackState.Completed)
        {
            Completed?.Invoke(clip);
        }
    }

    public void CrossFade(string name, float duration, bool loop = false)
    {
        ObjectDisposedException.ThrowIf(IsDestroyed, this);
        ValidateFadeDuration(duration);

        if (_mesh == null)
        {
            throw new InvalidOperationException("Assign Mesh before playing an animation.");
        }

        CrossFade(_mesh.GetClip(name), duration, loop);
    }

    /// <summary>Starts the target at zero. Speed scales both clip clocks and the transition duration.</summary>
    public void CrossFade(AnimationClip clip, float duration, bool loop = false)
    {
        ObjectDisposedException.ThrowIf(IsDestroyed, this);
        ValidateFadeDuration(duration);

        ArgumentNullException.ThrowIfNull(clip);

        if (_mesh == null)
        {
            throw new InvalidOperationException("Assign Mesh before playing an animation.");
        }

        if (duration == 0)
        {
            Play(clip, loop);
            return;
        }

        clip.ValidateSkeleton(_mesh.Skeleton);

        var tracks = clip.Tracks.Select(t => new BoundTrack(_mesh.Skeleton.GetBoneIndex(t.BoneName), t)).ToArray();
        // Interruptions and inactive sources blend from a snapshot of the last valid RAW pose,
        // so manual rotation overrides remain outside the blend and are never applied twice.
        var transition = !IsFading && State == AnimationPlaybackState.Playing && CurrentClip != null
            ? new Transition(CurrentClip, _tracks, _time, _loop, null, 0, duration)
            : new Transition(null, [], 0, false, _basePose.ToArray(), 0, duration);

        Evaluate(tracks, 0, true, transition);

        _tracks = tracks;

        CurrentClip = clip;

        _time = 0;

        _loop = loop;
        _transition = transition;

        // Even a zero-length target completes only after its pose has been fully faded in.
        State = AnimationPlaybackState.Playing;
    }

    private static void ValidateFadeDuration(float duration)
    {
        if (!float.IsFinite(duration) || duration < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(duration));
        }
    }
    public void Pause()
    {
        ObjectDisposedException.ThrowIf(IsDestroyed, this);

        if (State == AnimationPlaybackState.Playing)
        {
            State = AnimationPlaybackState.Paused;
        }
    }

    public void Resume()
    {
        ObjectDisposedException.ThrowIf(IsDestroyed, this);

        if (State == AnimationPlaybackState.Paused)
        {
            State = AnimationPlaybackState.Playing;
        }
    }

    /// <summary>Returns to the initial pose plus persistent manual overrides. Keeps the selected clip for inspection.</summary>
    public void Stop()
    {
        ObjectDisposedException.ThrowIf(IsDestroyed, this);

        Evaluate(_tracks, 0, false);

        _transition = null;
        _time = 0;

        State = AnimationPlaybackState.Stopped;
    }

    public override void Update(float deltaSeconds)
    {
        if (!float.IsFinite(deltaSeconds) || deltaSeconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
        }

        if (IsDestroyed || !IsEnabled || Owner is { IsDestroyed: true } or { IsActive: false }
            || State != AnimationPlaybackState.Playing || CurrentClip == null)
        {
            return;
        }

        var clip = CurrentClip;

        var step = (double)deltaSeconds * _speed;
        var next = Advance(clip, _time, _loop, step);

        var transition = _transition;

        if (transition is { } fade)
        {
            transition = fade with
            {
                Elapsed = Math.Min(fade.Elapsed + step, fade.Duration),
                Time = fade.SourceClip == null ? 0 : Advance(fade.SourceClip, fade.Time, fade.Loop, step)
            };
        }

        Evaluate(_tracks, (float)next, true, transition);

        _time = next;
        _transition = transition is { } active && active.Elapsed < active.Duration ? active : null;

        var completed = !IsFading && (clip.Duration == 0 || (!_loop && next >= clip.Duration));

        if (completed)
        {
            State = AnimationPlaybackState.Completed;
            // No state writes after the callback: a listener may Play, CrossFade, Stop or destroy the owner.
            Completed?.Invoke(clip);
        }
    }

    private static double Advance(AnimationClip clip, double time, bool loop, double step)
    {
        if (clip.Duration == 0)
        {
            return 0;
        }

        var next = time + step;

        return loop ? next % clip.Duration : Math.Min(next, clip.Duration);
    }
    /// <summary>Persistent parent-local rotation replacement or offset. Additive rotates in the bone's local frame.</summary>
    public void SetBoneRotation(string boneName, Quaternion rotation, bool additive = false)
    {
        ObjectDisposedException.ThrowIf(IsDestroyed, this);

        if (_mesh == null)
        {
            throw new InvalidOperationException("Assign Mesh before changing bones.");
        }

        var index = _mesh.Skeleton.GetBoneIndex(boneName);

        var validated = (BoneTransform.Identity with { Rotation = rotation }).Validated().Rotation;
        var previous = _rotations[index];

        _rotations[index] = new RotationOverride(validated, additive);

        try
        {
            EvaluateCurrent();
        }
        catch
        {
            _rotations[index] = previous; throw;
        }
    }

    public void ClearBoneOverride(string boneName)
    {
        ObjectDisposedException.ThrowIf(IsDestroyed, this);

        if (_mesh == null)
        {
            throw new InvalidOperationException("Assign Mesh before changing bones.");
        }

        var index = _mesh.Skeleton.GetBoneIndex(boneName);
        var previous = _rotations[index];

        _rotations[index] = null;

        try
        {
            EvaluateCurrent();
        }
        catch
        {
            _rotations[index] = previous; throw;
        }
    }

    public void ClearBoneOverrides()
    {
        ObjectDisposedException.ThrowIf(IsDestroyed, this);

        // Removing rotations cannot invalidate the underlying sampled clip at its current valid time.
        Array.Clear(_rotations);
        EvaluateCurrent();
    }

    private void EvaluateCurrent()
    {
        Evaluate(_tracks, (float)_time, State != AnimationPlaybackState.Stopped, _transition);
    }

    private void Sample(BoundTrack[] tracks, float time, bool applyClip, BoneTransform[] destination)
    {
        var bones = _mesh!.Skeleton.Bones;

        for (var i = 0; i < destination.Length; i++)
        {
            destination[i] = bones[i].InitialTransform;
        }

        if (!applyClip)
        {
            return;
        }

        foreach (var binding in tracks)
        {
            var initial = destination[binding.BoneIndex];
            var track = binding.Track;

            destination[binding.BoneIndex] = new BoneTransform(
                track.Position?.Sample(time) ?? initial.Position,
                track.Rotation?.Sample(time) ?? initial.Rotation,
                track.Scale?.Sample(time) ?? initial.Scale);
        }
    }

    private void Evaluate(BoundTrack[] tracks, float time, bool applyClip, Transition? transition = null)
    {
        if (Pose == null || _mesh == null)
        {
            return;
        }

        Sample(tracks, time, applyClip, _scratch);

        if (transition is { } fade && fade.Elapsed < fade.Duration)
        {
            if (fade.Snapshot != null)
            {
                fade.Snapshot.CopyTo(_sourceScratch, 0);
            }
            else
            {
                Sample(fade.Tracks, (float)fade.Time, true, _sourceScratch);
            }

            var weight = (float)(fade.Elapsed / fade.Duration);

            for (var i = 0; i < _scratch.Length; i++)
            {
                var source = _sourceScratch[i];
                var target = _scratch[i];

                // Preserve the exact source at weight zero, including on an interrupted fade.
                _scratch[i] = weight == 0 ? source : new BoneTransform(
                    Blend(source.Position, target.Position, weight),
                    Quaternion.Normalize(Quaternion.Slerp(source.Rotation, target.Rotation, weight)),
                    Blend(source.Scale, target.Scale, weight));
            }
        }

        for (var i = 0; i < _scratch.Length; i++)
        {
            var sampled = _scratch[i].Validated();

            _scratch[i] = sampled;

            if (_rotations[i] is { } manual)
            {
                var rotation = manual.Additive ? Quaternion.Concatenate(manual.Rotation, sampled.Rotation) : manual.Rotation;

                sampled = sampled with { Rotation = rotation };
            }

            _result[i] = sampled.Validated();
        }

        // Commit raw pose, final pose and (in the caller) clocks only after both samples are valid.
        // Buffers and bindings are reused; there are no per-frame array allocations or name lookups.
        for (var i = 0; i < _scratch.Length; i++)
        {
            _basePose[i] = _scratch[i];

            Pose.Bones[i].LocalTransform = _result[i];
        }
    }

    private static Vector3 Blend(Vector3 a, Vector3 b, float weight)
    {
        // Double intermediates keep a convex blend finite even for very large opposite values.
        var inverse = 1.0 - weight;

        return new Vector3((float)(a.X * inverse + (double)b.X * weight),
            (float)(a.Y * inverse + (double)b.Y * weight), (float)(a.Z * inverse + (double)b.Z * weight));
    }
    public override void Destroy()
    {
        if (IsDestroyed)
        {
            return;
        }

        base.Destroy();

        _mesh = null;

        Pose = null;
        CurrentClip = null;

        _tracks = [];
        _scratch = [];
        _basePose = [];

        _sourceScratch = [];
        _result = [];

        _transition = null;
        _rotations = [];

        _time = 0;

        State = AnimationPlaybackState.Stopped;

        Completed = null;
    }
}
