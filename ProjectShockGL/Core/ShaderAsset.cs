using System.Numerics;
using ProjectShockGL.Rendering;

namespace ProjectShockGL.Core;

public enum ShaderSurface
{
    Lit, 
    Unlit
}

public enum ShaderAssetParameterType
{
    Bool, 
    Int, 
    Float, 
    Color, 
    Vector2, 
    Vector3, 
    Texture
}

public enum ShaderAssetOutput
{
    BaseColor, 
    Emission, 
    Alpha, 
    VertexPosition
}

public enum ShaderFogMode
{
    On, 
    Off, 
    Parameter
}

/// <summary>Texture defaults are asset names, not loaded GPU textures.</summary>
public sealed record ShaderAssetParameter(ShaderAssetParameterType Type, object? DefaultValue);
public sealed record ShaderFogSettings(ShaderFogMode Mode = ShaderFogMode.On, string? Parameter = null);

/// <summary>Editable surface description. Expressions are parsed and type-checked, but are not executed or compiled to GLSL.</summary>
public sealed class ShaderAsset
{
    internal ShaderFunctionLibraries FunctionLibraries { get; init; } = ShaderFunctionLibraries.Empty;
    internal string SourceName { get; init; } = "<shader>";
    internal Dictionary<ShaderAssetOutput, ShaderExpressionSource> ExpressionSources { get; init; } = new();

    internal Dictionary<string, ShaderFunctionSource> FunctionSources { get; init; } = new(StringComparer.Ordinal);
    /// <summary>Function name to complete typed function declaration, including its body.</summary>
    public Dictionary<string, string> Functions { get; init; } = new(StringComparer.Ordinal);

    public int Version { get; init; } = 1;
    
    public ShaderSurface Surface { get; init; } = ShaderSurface.Lit;
    
    public ShaderFogSettings Fog { get; init; } = new();
    
    public Dictionary<string, ShaderAssetParameter> Parameters { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<ShaderAssetOutput, string> Outputs { get; init; } = new();

    public static ShaderAsset Parse(string text, string sourceName = "<shader>", ShaderFunctionLibraries? libraries = null)
    {
        return ShaderAssetFormat.Parse(text, sourceName, libraries ?? ShaderFunctionLibraries.Empty);
    }

    public static ShaderAsset Read(string path, ShaderFunctionLibraries? libraries = null)
    {
        return Parse(File.ReadAllText(path), path, libraries);
    }

    public string ToSource()
    {
        return ShaderAssetFormat.Write(this);
    }

    public IReadOnlyDictionary<ShaderAssetOutput, ShaderExpression> ParseExpressions()
    {
        return ParseProgram().Outputs;
    }

    internal ShaderParsedProgram ParseProgram()
    {
        ValidateStructure();
        
        var functions = new ShaderFunctionCompiler(this);
        functions.ValidateAll();
        
        var result = new Dictionary<ShaderAssetOutput, ShaderExpression>();
        
        foreach (var (output, text) in Outputs)
        {
            if (text.Length > 16384)
            {
                throw new ShaderAssetException(new(SourceName, 1, 1), "Expression is too long (maximum 16384 characters).");
            }

            result[output] = new ShaderExpressionParser(text, this, output, Location, functions).Parse();
            continue;

            ShaderSourceLocation Location(int offset)
            {
                if (ExpressionSources.TryGetValue(output, out var source) && source.Text == text)
                {
                    var segment = source.Lines.Last(line => line.Offset <= offset);
                    return new(SourceName, segment.Line, segment.Column + offset - segment.Offset);
                }
                
                var prefix = text[..Math.Min(offset, text.Length)];
                var newline = prefix.LastIndexOf('\n');
                
                return new(SourceName + ":" + output, prefix.Count(c => c == '\n') + 1, offset - newline);
            }
        }
        
        return new(new System.Collections.ObjectModel.ReadOnlyDictionary<ShaderAssetOutput, ShaderExpression>(result), functions.ReferencedBy(result.Values));
    }

    internal ShaderAsset WithLibraries(ShaderFunctionLibraries libraries) => new()
    {
        SourceName = SourceName, ExpressionSources = ExpressionSources, FunctionSources = FunctionSources,
        Version = Version, Surface = Surface, Fog = Fog, Parameters = Parameters, Outputs = Outputs,
        Functions = Functions, FunctionLibraries = libraries
    };
    
    public void Write(string path)
    {
        var text = ToSource();
        path = Path.GetFullPath(path);
        
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";

        try
        {
            File.WriteAllText(temporary, text);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    public void Validate()
    {
        _ = ParseExpressions();
    }

    private void ValidateStructure()
    {
        if (Version != 1)
        {
            throw new InvalidDataException("Unsupported ShaderAsset version. Expected 1.");
        }

        if (!Enum.IsDefined(Surface))
        {
            throw new InvalidDataException("Unknown surface. Use Lit or Unlit.");
        }

        if (Parameters == null || Outputs == null || Functions == null || Fog == null)
        {
            throw new InvalidDataException("Shader sections cannot be null.");
        }
        
        foreach (var (name, parameter) in Parameters)
        {
            ShaderAssetFormat.ValidateName(name);

            if (parameter == null || !Enum.IsDefined(parameter.Type))
            {
                throw new InvalidDataException($"Invalid parameter '{name}'.");
            }
           
            var value = parameter.DefaultValue;
            
            var valid = parameter.Type switch
            {
                ShaderAssetParameterType.Bool => value is bool,
                ShaderAssetParameterType.Int => value is int,
                ShaderAssetParameterType.Float => value is float f && float.IsFinite(f),
                ShaderAssetParameterType.Color => value is Color c && Finite(c.R, c.G, c.B, c.A),
                ShaderAssetParameterType.Vector2 => value is Vector2 v && Finite(v.X, v.Y),
                ShaderAssetParameterType.Vector3 => value is Vector3 v && Finite(v.X, v.Y, v.Z),
                ShaderAssetParameterType.Texture => value == null || value is string texture && ShaderAssetFormat.ValidTexture(texture),
                _ => false
            };

            if (!valid)
            {
                throw new InvalidDataException($"Parameter '{name}' needs a finite {parameter.Type} default value.");
            }
        }

        if (!Enum.IsDefined(Fog.Mode))
        {
            throw new InvalidDataException("Unknown fog mode.");
        }
        
        if (Fog.Mode == ShaderFogMode.Parameter)
        {
            if (Fog.Parameter == null || !Parameters.TryGetValue(Fog.Parameter, out var parameter) ||
                parameter.Type != ShaderAssetParameterType.Bool)
            {
                throw new InvalidDataException("Fog must refer to an existing Bool parameter.");
            }
        }
        else if (Fog.Parameter != null)
        {
            throw new InvalidDataException("Only parameter-controlled fog can reference a parameter.");
        }
        
        foreach (var (output, expression) in Outputs)
        {
            if (!Enum.IsDefined(output) || string.IsNullOrWhiteSpace(expression) || expression.Contains('\0'))
            {
                throw new InvalidDataException($"Invalid or empty output '{output}'.");
            }
        }
    }

    private static bool Finite(params float[] values)
    {
        return values.All(float.IsFinite);
    }
}

internal sealed record ShaderExpressionSource(string Text, (int Offset, int Line, int Column)[] Lines);
