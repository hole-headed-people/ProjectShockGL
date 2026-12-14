using System.Numerics;

namespace ProjectShockGL.Animation;

public enum AnimationInterpolation { Step, Linear, Cubic }

/// <summary>Time in seconds. Cubic tangents are derivatives per second, not control points.</summary>
public readonly record struct AnimationKey<T>(float Time, T Value, T InTangent = default!, T OutTangent = default!) where T : struct;

internal static class AnimationTrackUtility
{
    internal static AnimationKey<T>[] Copy<T>(IEnumerable<AnimationKey<T>> keys, AnimationInterpolation interpolation,
        Func<T, bool> finite) where T : struct
    {
        ArgumentNullException.ThrowIfNull(keys);

        if (!Enum.IsDefined(interpolation))
        {
            throw new ArgumentOutOfRangeException(nameof(interpolation));
        }

        var copy = keys.ToArray();

        if (copy.Length == 0)
        {
            throw new ArgumentException("An animation track must contain at least one key.", nameof(keys));
        }

        for (var i = 0; i < copy.Length; i++)
        {
            var key = copy[i];

            if (!float.IsFinite(key.Time) || key.Time < 0 || (i > 0 && key.Time <= copy[i - 1].Time))
            {
                throw new ArgumentException("Key times must be finite, nonnegative and strictly increasing.", nameof(keys));
            }

            if (!finite(key.Value) || !finite(key.InTangent) || !finite(key.OutTangent))
            {
                throw new ArgumentException("Key values and tangents must be finite.", nameof(keys));
            }
        }

        return copy;
    }

    internal static int Segment<T>(AnimationKey<T>[] keys, float time) where T : struct
    {
        if (!float.IsFinite(time))
        {
            throw new ArgumentOutOfRangeException(nameof(time));
        }

        var low = 0;
        var high = keys.Length - 1;

        while (low < high)
        {
            var middle = low + (high - low + 1) / 2;

            if (keys[middle].Time <= time)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }

        return low;
    }

    internal static Vector4 Hermite(Vector4 a, Vector4 outgoing, Vector4 b, Vector4 incoming, float t, float duration)
    {
        var t2 = t * t;
        var t3 = t2 * t;

        return (2 * t3 - 3 * t2 + 1) * a + (t3 - 2 * t2 + t) * (duration * outgoing)
            + (-2 * t3 + 3 * t2) * b + (t3 - t2) * (duration * incoming);
    }

    internal static bool Finite(Vector4 v)
    {
        return float.IsFinite(v.X) && float.IsFinite(v.Y)
                                   && float.IsFinite(v.Z) && float.IsFinite(v.W);
    }
}

/// <summary>Immutable local position or scale track. Sampling clamps to the first/last key.</summary>
public sealed class Vector3AnimationTrack
{
    private readonly AnimationKey<Vector3>[] _keys;

    public IReadOnlyList<AnimationKey<Vector3>> Keys { get; }
    public AnimationInterpolation Interpolation { get; }

    public Vector3AnimationTrack(IEnumerable<AnimationKey<Vector3>> keys, AnimationInterpolation interpolation = AnimationInterpolation.Linear)
    {
        _keys = AnimationTrackUtility.Copy(keys, interpolation, v => AnimationTrackUtility.Finite(new Vector4(v, 0)));

        Keys = Array.AsReadOnly(_keys);
        Interpolation = interpolation;
    }

    public Vector3 Sample(float time)
    {
        var index = AnimationTrackUtility.Segment(_keys, time);
        var a = _keys[index];

        if (time <= a.Time || index == _keys.Length - 1 || Interpolation == AnimationInterpolation.Step)
        {
            return a.Value;
        }

        var b = _keys[index + 1];

        var duration = b.Time - a.Time;
        var t = (time - a.Time) / duration;

        if (Interpolation == AnimationInterpolation.Linear)
        {
            return Vector3.Lerp(a.Value, b.Value, t);
        }

        var result = AnimationTrackUtility.Hermite(new Vector4(a.Value, 0), new Vector4(a.OutTangent, 0),
            new Vector4(b.Value, 0), new Vector4(b.InTangent, 0), t, duration);

        if (!AnimationTrackUtility.Finite(result))
        {
            throw new InvalidOperationException("Cubic animation sample overflowed.");
        }

        return new Vector3(result.X, result.Y, result.Z);
    }
}

/// <summary>Immutable local rotation track: shortest-path slerp for Linear, normalized component Hermite for Cubic.</summary>
public sealed class QuaternionAnimationTrack
{
    private readonly AnimationKey<Quaternion>[] _keys;

    public IReadOnlyList<AnimationKey<Quaternion>> Keys { get; }
    public AnimationInterpolation Interpolation { get; }

    private static Vector4 Vector(Quaternion q) => new(q.X, q.Y, q.Z, q.W);

    public QuaternionAnimationTrack(IEnumerable<AnimationKey<Quaternion>> keys, AnimationInterpolation interpolation = AnimationInterpolation.Linear)
    {
        _keys = AnimationTrackUtility.Copy(keys, interpolation, q => AnimationTrackUtility.Finite(Vector(q)));

        for (var i = 0; i < _keys.Length; i++)
        {
            var q = _keys[i].Value;

            if (!float.IsFinite(q.LengthSquared()) || MathF.Abs(q.LengthSquared() - 1) > .001f)
            {
                throw new ArgumentException("Rotation keys must be unit quaternions.", nameof(keys));
            }

            // Do not flip signs or normalize cubic values: their tangents describe the authored curve.
        }

        Keys = Array.AsReadOnly(_keys);
        Interpolation = interpolation;
    }

    public Quaternion Sample(float time)
    {
        var index = AnimationTrackUtility.Segment(_keys, time);

        var a = _keys[index];

        if (time <= a.Time || index == _keys.Length - 1 || Interpolation == AnimationInterpolation.Step)
        {
            return Quaternion.Normalize(a.Value);
        }

        var b = _keys[index + 1];

        var duration = b.Time - a.Time;
        var t = (time - a.Time) / duration;

        if (Interpolation == AnimationInterpolation.Linear)
        {
            return Quaternion.Normalize(Quaternion.Slerp(a.Value, b.Value, t));
        }

        var v = AnimationTrackUtility.Hermite(Vector(a.Value), Vector(a.OutTangent), Vector(b.Value), Vector(b.InTangent), t, duration);
        var length = v.LengthSquared();

        if (!AnimationTrackUtility.Finite(v) || !float.IsFinite(length) || length <= 0)
        {
            throw new InvalidOperationException("Cubic rotation produced an invalid zero or non-finite quaternion.");
        }

        return Quaternion.Normalize(new Quaternion(v.X, v.Y, v.Z, v.W));
    }
}
