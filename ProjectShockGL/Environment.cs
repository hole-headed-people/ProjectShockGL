using ProjectShockGL.Rendering;

namespace ProjectShockGL;

public static class Environment
{
    private static float _skyLightingIntensity = 1f;
    
    public static bool SkyLightingEnabled { get; set; }
    public static float SkyLightingIntensity
    {
        get => _skyLightingIntensity;
        set
        {
            if (!float.IsFinite(value) || value < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
            
            _skyLightingIntensity = value;
        }
    }

    public static bool SkyColorEnabled { get; set; }
    public static Color SkyColor { get; set; } = Color.Black;

    public static Color AmbientColor { get; set; } = Color.White;
    public static bool DynamicAmbientColorEnabled { get; set; }
    public static Color DynamicAmbientColor { get; set; } = Color.White;

    public static bool IsFogEnabled { get; set; } = false;
    public static Color FogColor { get; set; } = Color.Gray;

    public static float FogNear { get; set; } = 1f;
    public static float FogFar { get; set; } = 10f;
    
    public static Core.EnvironmentData Capture() => new()
    {
        SkyColorEnabled = SkyColorEnabled,
        SkyLightingEnabled = SkyLightingEnabled,
        SkyLightingIntensity = SkyLightingIntensity,
        SkyColor = SkyColor,
        AmbientColor = AmbientColor,
        DynamicAmbientColorEnabled = DynamicAmbientColorEnabled,
        DynamicAmbientColor = DynamicAmbientColor,
        IsFogEnabled = IsFogEnabled,
        FogColor = FogColor,
        FogNear = FogNear,
        FogFar = FogFar
    };

    public static void Apply(Core.EnvironmentData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        
        data.Validate();
        
        SkyColorEnabled = data.SkyColorEnabled;
        SkyLightingEnabled = data.SkyLightingEnabled;
        SkyLightingIntensity = data.SkyLightingIntensity;
        SkyColor = data.SkyColor;
        AmbientColor = data.AmbientColor;
        DynamicAmbientColorEnabled = data.DynamicAmbientColorEnabled;
        DynamicAmbientColor = data.DynamicAmbientColor;
        IsFogEnabled = data.IsFogEnabled;
        FogColor = data.FogColor;
        FogNear = data.FogNear;
        FogFar = data.FogFar;
    }

    public static void Reset()
    {
        Apply(new Core.EnvironmentData());
    }
}
