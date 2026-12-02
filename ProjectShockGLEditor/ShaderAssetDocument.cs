namespace ProjectShockGLEditor;

public sealed class ShaderAssetDocument
{
    public const int MaximumLength = 262143;

    private string _text = DefaultSource;
    private string _saved = DefaultSource;

    public string DirectoryPath { get; }
    public string? FilePath { get; private set; }
    public bool IsDirty => _text != _saved;

    public string Text
    {
        get => _text;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (value.Length > MaximumLength)
                throw new InvalidDataException("Shader source exceeds the editor limit of 262143 characters.");
            _text = value;
        }
    }

    public const string DefaultSource = """
                                        Version = 1
                                        Surface = Lit
                                        Fog = On

                                        Parameters
                                            MainTexture: Texture
                                            Tint: Color = White
                                            GlowColor: Color = Color(0.25, 1, 0.5, 1)
                                            Strength: Float = 0.5
                                            Power: Float = 3

                                        Functions
                                            GetGlow(normal: Vector3, view: Vector3): Vector3
                                            {
                                                edge: Float = Fresnel(normal, view, Power)
                                                intensity: Float = edge * Strength
                                                glow: Vector3 = RGB(GlowColor) * intensity

                                                return glow
                                            }

                                        Outputs
                                            BaseColor = Sample(MainTexture, UV) * Tint
                                            Emission = GetGlow(WorldNormal, ViewDirection)
                                        """;

    public ShaderAssetDocument(string directoryPath) => DirectoryPath = Path.GetFullPath(directoryPath);

    public void New()
    {
        _text = _saved = DefaultSource;
        
        FilePath = null;
    }

    public void DiscardChanges()
    {
        _text = _saved;
    }

    private string CheckedPath(string path)
    {
        path = Path.GetFullPath(path);
        
        var relative = Path.GetRelativePath(DirectoryPath, path);

        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith("../") ||
            relative.StartsWith(@"..\") ||
            !Path.GetExtension(path).Equals(".shader", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Choose a .shader file inside Content/Shaders.");
        }
        
        return path;
    }

    // Invalid source can be opened and saved as a draft; Compile is a separate operation.
    public void Open(string path)
    {
        path = CheckedPath(path);
        
        var text = File.ReadAllText(path);
        
        Text = text;
        FilePath = path;
        
        _saved = text;
    }

    public void Save(string path)
    {
        path = CheckedPath(path);
        
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        
        try
        {
            File.WriteAllText(temporary, _text);
            File.Move(temporary, path, true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }

        FilePath = path;
        
        _saved = _text;
    }
}
