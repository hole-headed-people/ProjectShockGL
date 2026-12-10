namespace ProjectShockGLEditor;

public enum ShaderDocumentKind { Shader, FunctionLibrary }

public sealed class ShaderAssetDocument
{
    public const int MaximumLength = 262143;

    private string _text = DefaultSource;
    private string _saved = DefaultSource;

    private Guid _unsavedLibraryId = Guid.NewGuid();
    public ShaderDocumentKind Kind { get; private set; }
    public bool IsFunctionLibrary => Kind == ShaderDocumentKind.FunctionLibrary;
    public string Extension => IsFunctionLibrary ? ".shaderfunctions" : ".shader";
    public string SourceName => FilePath ?? (IsFunctionLibrary
        ? Path.Combine(DirectoryPath, "New-" + _unsavedLibraryId.ToString("N") + Extension)
        : "New.shader");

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

                                        Functions

                                        Outputs
                                            BaseColor = Sample(MainTexture, UV) * Tint
                                        """;

    public const string DefaultLibrarySource = """
Functions
    MyFunction(value: Float): Float
    {
        return value
    }
""";

    public ShaderAssetDocument(string directoryPath) => DirectoryPath = Path.GetFullPath(directoryPath);

    public void New(ShaderDocumentKind kind = ShaderDocumentKind.Shader)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        Kind = kind;
        _unsavedLibraryId = Guid.NewGuid();
        _text = _saved = IsFunctionLibrary ? DefaultLibrarySource : DefaultSource;
        
        FilePath = null;
    }

    public void DiscardChanges()
    {
        _text = _saved;
    }

    private string CheckedPath(string path, string? requiredExtension = null)
    {
        path = Path.GetFullPath(path);
        
        var relative = Path.GetRelativePath(DirectoryPath, path);

        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith("../") ||
            relative.StartsWith(@"..\") ||
            !(requiredExtension != null
                ? Path.GetExtension(path).Equals(requiredExtension, StringComparison.OrdinalIgnoreCase)
                : Path.GetExtension(path).Equals(".shader", StringComparison.OrdinalIgnoreCase) ||
                  Path.GetExtension(path).Equals(".shaderfunctions", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException("Choose " + (requiredExtension ?? ".shader or .shaderfunctions") + " inside Content/Shaders.");
        }
        
        return path;
    }

    // Invalid source can be opened and saved as a draft; Compile is a separate operation.
    public void Open(string path)
    {
        path = CheckedPath(path);
        
        var text = File.ReadAllText(path);
        
        Text = text;
        Kind = Path.GetExtension(path).Equals(".shaderfunctions", StringComparison.OrdinalIgnoreCase) ? ShaderDocumentKind.FunctionLibrary : ShaderDocumentKind.Shader;
        FilePath = path;
        
        _saved = text;
    }

    public void Save(string path)
    {
        path = CheckedPath(path, Extension);
        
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
