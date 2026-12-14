namespace ProjectShockGL.Animation;

/// <summary>Optional local transform channels for one case-sensitive bone name.</summary>
public sealed class BoneAnimationTrack
{
    public string BoneName { get; }

    public Vector3AnimationTrack? Position { get; }
    public QuaternionAnimationTrack? Rotation { get; }
    public Vector3AnimationTrack? Scale { get; }

    public BoneAnimationTrack(string boneName, Vector3AnimationTrack? position = null,
        QuaternionAnimationTrack? rotation = null, Vector3AnimationTrack? scale = null)
    {
        if (string.IsNullOrWhiteSpace(boneName))
        {
            throw new ArgumentException("A bone name is required.", nameof(boneName));
        }

        if (position == null && rotation == null && scale == null)
        {
            throw new ArgumentException("At least one transform channel is required.");
        }

        BoneName = boneName;

        Position = position;
        Rotation = rotation;
        Scale = scale;
    }
}

/// <summary>Shared immutable clip data. Playback time, looping and speed belong to the player.</summary>
public sealed class AnimationClip
{
    public string Name { get; }
    public float Duration { get; }
    public IReadOnlyList<BoneAnimationTrack> Tracks { get; }

    private readonly Dictionary<string, BoneAnimationTrack> _byName = new(StringComparer.Ordinal);

    public AnimationClip(string name, float duration, IEnumerable<BoneAnimationTrack> tracks)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("A clip name is required.", nameof(name));
        }

        if (!float.IsFinite(duration) || duration < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(duration));
        }

        ArgumentNullException.ThrowIfNull(tracks);

        var copy = tracks.ToArray();

        foreach (var track in copy)
        {
            if (track == null || !_byName.TryAdd(track.BoneName, track))
            {
                throw new ArgumentException("Bone tracks must be nonnull and have unique names.", nameof(tracks));
            }

            if ((track.Position != null && track.Position.Keys[^1].Time > duration)
                || (track.Rotation != null && track.Rotation.Keys[^1].Time > duration)
                || (track.Scale != null && track.Scale.Keys[^1].Time > duration))
            {
                throw new ArgumentException($"Keys for bone '{track.BoneName}' exceed the clip duration.", nameof(tracks));
            }
        }

        Name = name;
        Duration = duration;
        Tracks = Array.AsReadOnly(copy);
    }

    public bool TryGetTrack(string boneName, out BoneAnimationTrack? track)
    {
        ArgumentNullException.ThrowIfNull(boneName);
        return _byName.TryGetValue(boneName, out track);
    }

    /// <summary>Checks compatibility without binding the shared clip to a particular pose.</summary>
    public void ValidateSkeleton(Skeleton skeleton)
    {
        ArgumentNullException.ThrowIfNull(skeleton);

        foreach (var track in Tracks)
        {
            if (!skeleton.TryGetBoneIndex(track.BoneName, out _))
            {
                throw new ArgumentException($"Skeleton has no bone named '{track.BoneName}'.", nameof(skeleton));
            }
        }
    }
}
