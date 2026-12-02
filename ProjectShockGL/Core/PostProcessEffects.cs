using ProjectShockGL.Rendering;

namespace ProjectShockGL.Core;

public abstract record PostProcessEffect
{
    public bool Enabled { get; set; }
}

public sealed record ColorAdjustmentEffect : PostProcessEffect
{
    public float Exposure { get; set; }
    public float Contrast { get; set; } = 1;
    public float Saturation { get; set; } = 1;
    public Color ColorFilter { get; set; } = Color.White;
}

public sealed record VignetteEffect : PostProcessEffect
{
    public float Intensity { get; set; }
    public float Radius { get; set; } = .3f;
    public float Softness { get; set; } = .5f;
    public Color Color { get; set; } = Color.Black;
}

public sealed record GrainEffect : PostProcessEffect
{
    public float Intensity { get; set; }
    public float Size { get; set; } = 1;
    public float Speed { get; set; } = 24;
}

public sealed record ChromaticAberrationEffect : PostProcessEffect
{
    public float Intensity { get; set; }
}

public sealed record BloomEffect : PostProcessEffect
{
    public float Threshold { get; set; } = .8f;
    public float Intensity { get; set; }
    public float Radius { get; set; } = 1;
}

public sealed record LiftGammaGainEffect : PostProcessEffect
{
    public Color Lift { get; set; } = Color.Black;
    public Color Gamma { get; set; } = Color.White;
    public Color Gain { get; set; } = Color.White;
}

public sealed class PostProcessEffects
{
    public ColorAdjustmentEffect ColorAdjustment { get; set; } = new();
    public VignetteEffect Vignette { get; set; } = new();
    public GrainEffect Grain { get; set; } = new();
    public ChromaticAberrationEffect ChromaticAberration { get; set; } = new();
    public BloomEffect Bloom { get; set; } = new();
    public LiftGammaGainEffect LiftGammaGain { get; set; } = new();

    internal void WriteParameters(ShaderParameters parameters)
    {
        var adjustment = ColorAdjustment;
        
        parameters.Set("uColorAdjustmentEnabled", adjustment.Enabled);
        parameters.Set("uExposure", Finite(adjustment.Exposure, 0, -16, 16));
        parameters.Set("uContrast", Finite(adjustment.Contrast, 1, 0, 10));
        parameters.Set("uSaturation", Finite(adjustment.Saturation, 1, 0, 10));
        parameters.Set("uColorFilter", Rgb(adjustment.ColorFilter));
        parameters.Set("uVignetteStrength", Vignette.Enabled ? Finite(Vignette.Intensity, 0, 0, 1) : 0);
        parameters.Set("uVignetteRadius", Finite(Vignette.Radius, .3f, 0, 1));
        parameters.Set("uVignetteSoftness", Finite(Vignette.Softness, .5f, .0001f, 1));
        parameters.Set("uVignetteColor", Rgb(Vignette.Color));
        parameters.Set("uGrainStrength", Grain.Enabled ? Finite(Grain.Intensity, 0, 0, 1) : 0);
        parameters.Set("uGrainSize", Finite(Grain.Size, 1, 1, 4096));
        parameters.Set("uGrainSpeed", Finite(Grain.Speed, 24, 0, 1000));
        parameters.Set("uChromaticAberrationPixels", ChromaticAberration.Enabled
            ? Finite(ChromaticAberration.Intensity, 0, 0, 4096) : 0);
        parameters.Set("uLiftGammaGainEnabled", LiftGammaGain.Enabled);
        parameters.Set("uLift", Rgb(LiftGammaGain.Lift));
        parameters.Set("uGamma", Rgb(LiftGammaGain.Gamma));
        parameters.Set("uGain", Rgb(LiftGammaGain.Gain));
    }

    private static float Finite(float value, float fallback, float min, float max) =>
        float.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    private static System.Numerics.Vector3 Rgb(Color color) => new(
        Finite(color.R, 0, 0, 16), Finite(color.G, 0, 0, 16), Finite(color.B, 0, 0, 16));

    internal PostProcessEffects Copy()
    {
        if (ColorAdjustment == null || Vignette == null || Grain == null ||
            ChromaticAberration == null || Bloom == null || LiftGammaGain == null)
        {
            throw new InvalidDataException("Postprocess effect settings cannot be null.");
        }

        return new PostProcessEffects
        {
            ColorAdjustment = ColorAdjustment with { },
            Vignette = Vignette with { },
            Grain = Grain with { },
            ChromaticAberration = ChromaticAberration with { },
            Bloom = Bloom with { },
            LiftGammaGain = LiftGammaGain with { }
        };
    }
}