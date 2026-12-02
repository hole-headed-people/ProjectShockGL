using ProjectShockGL.Core;

namespace ProjectShockGL.Rendering;

public static class PostProcessSettings
{
    public static PostProcessMode Mode { get; private set; }
    public static bool Enabled { get; set; }
    public static PostProcessEffects Effects { get; private set; } = new();
    public static ShaderProgram? Shader { get; set; }
    public static ShaderParameters Parameters { get; } = new();

    public static void Apply(string name)
    {
        var profile = Content.LoadPostProcessProfile(name)
            ?? throw new FileNotFoundException($"Postprocess profile '{name}' was not found.");
        
        Apply(profile);
    }

    public static void Apply(PostProcessProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        if (!Enum.IsDefined(profile.Mode)) throw new InvalidDataException("Unknown postprocess profile mode.");
        if (profile.Mode == PostProcessMode.Shader && (string.IsNullOrWhiteSpace(profile.VertexShader) || string.IsNullOrWhiteSpace(profile.FragmentShader) ||
            profile.Parameters == null))
        {
            throw new InvalidDataException("A postprocess profile needs shader names and a Parameters dictionary.");
        }

        var effects = profile.Effects?.Copy()
            ?? throw new InvalidDataException("A postprocess profile needs effect settings.");
        var shader = profile.Mode == PostProcessMode.Effects
            ? Content.LoadShaderProgram("PostProcess", "PostProcessEffects")
            : Content.LoadShaderProgram(profile.VertexShader, profile.FragmentShader);
        var parameters = profile.Mode == PostProcessMode.Effects ? new ShaderParameters() : shader.ConvertParameters(profile.Parameters);
        
        Parameters.CopyFrom(parameters);
        Shader = shader;
        Effects = effects;
        Mode = profile.Mode;
        Enabled = profile.Enabled;
    }

    public static IDisposable BeginPreview(PostProcessProfile profile)
    {
        var previous = new PreviewState();
        Apply(profile);
        return previous;
    }

    private sealed class PreviewState : IDisposable
    {
        private readonly bool _enabled = Enabled;
        private readonly PostProcessMode _mode = Mode;
        private readonly ShaderProgram? _shader = Shader;
        private readonly PostProcessEffects _effects = Effects;
        private readonly ShaderParameters _parameters = Parameters.Snapshot();
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Enabled = _enabled;
            Mode = _mode;
            Shader = _shader;
            Effects = _effects;
            Parameters.CopyFrom(_parameters);
        }
    }

    public static void Reset()
    {
        Enabled = false;
        Mode = PostProcessMode.Shader;
        Shader = null;
        Parameters.Clear();
        Effects = new PostProcessEffects();
    }
}
