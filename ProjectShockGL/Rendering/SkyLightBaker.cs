using System.Numerics;

namespace ProjectShockGL.Rendering;

public static partial class DirectLightBaker
{
    private static Vector3 EvaluateSky(DirectLightBakeInput input, LightmapOcclusion scene,
        Vector3 position, Vector3 normal, int triangle, float bias)
    {
        if (input.SkyLighting == Vector3.Zero || normal.Y <= -0.999999f)
        {
            return Vector3.Zero;
        }
        
        const int samples = 64;
        
        var tangent = Vector3.Normalize(Vector3.Cross(MathF.Abs(normal.Y) < .99f ? Vector3.UnitY : Vector3.UnitX, normal));
        var bitangent = Vector3.Cross(normal, tangent);
        
        var origin = position + normal * bias;
        
        var visible = 0;
        
        for (var i = 0; i < samples; i++)
        {
            var u = (i + .5f) / samples;
            var angle = RadicalInverse((uint)i) * MathF.Tau;
            var radius = MathF.Sqrt(u);
            var direction = Vector3.Normalize(tangent * (radius * MathF.Cos(angle)) +
                bitangent * (radius * MathF.Sin(angle)) + normal * MathF.Sqrt(1f - u));
            // The sky occupies the upper world hemisphere; there is no implicit light below the horizon.

            if (direction.Y > 0f && !scene.Blocked(origin, direction, float.PositiveInfinity, triangle, bias * .1f))
            {
                visible++;
            }
        }
        
        // Cosine-weighted sampling uses the same diffuse normalization as the GI path tracer.
        return input.SkyLighting * ((float)visible / samples);
    }
}