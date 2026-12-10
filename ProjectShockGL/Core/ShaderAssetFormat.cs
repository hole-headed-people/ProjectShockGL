using System.Globalization;
using System.Numerics;
using System.Text;
using ProjectShockGL.Rendering;

namespace ProjectShockGL.Core;

internal static class ShaderAssetFormat
{
    private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
    
    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "Surface", "Fog", "Version", "Parameters", "Functions", "Outputs", "return",
        "On", "Off", "true", "false", "None"
    };

    internal static void ValidateName(string name)
    {
        if (string.IsNullOrEmpty(name) || !(char.IsAsciiLetter(name[0]) || name[0] == '_') ||
            name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_') || Reserved.Contains(name) || ShaderBuiltinCatalog.Data.ContainsKey(name) || ShaderProgram.IsEngineUniform(name))
        {
            throw new InvalidDataException($"Invalid or reserved parameter name '{name}'.");
        }
    }

    internal static bool ValidTexture(string name)
    {
        return !string.IsNullOrWhiteSpace(name) &&
               name == name.Trim() && !name.Any(char.IsControl) && !name.Contains('=') && !name.Contains('\\') &&
               !Path.IsPathRooted(name) && !name.Contains(':') &&
               name.Split('/').All(p => p.Length > 0 && p != "." && p != "..") && name != "None";
    }

    internal static ShaderAsset Parse(string text, string source, ShaderFunctionLibraries libraries)
    {
        ArgumentNullException.ThrowIfNull(text);
        
        var parameters = new Dictionary<string, ShaderAssetParameter>(StringComparer.Ordinal);
        var outputs = new Dictionary<ShaderAssetOutput, string>();
        var functions = new Dictionary<string, string>(StringComparer.Ordinal);
        var functionSources = new Dictionary<string, ShaderFunctionSource>(StringComparer.Ordinal);
        
        var sourceLines = new Dictionary<ShaderAssetOutput, List<(int Offset, int Line, int Column)>>();
        
        var headers = new Dictionary<string, (string Value, int Line)>(StringComparer.Ordinal);
        var section = "";
        
        var seenSections = new HashSet<string>();
        
        ShaderAssetOutput? previous = null;
        
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').TrimStart('\uFEFF').Split('\n');
        
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].Trim();

            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith('#'))
            {
                continue;
            }
            
            try
            {
                if (line is "Parameters" or "Functions" or "Outputs")
                {
                    if (!seenSections.Add(line) || line == "Parameters" && section is "Functions" or "Outputs" || line == "Functions" && section == "Outputs")
                    {
                        throw new InvalidDataException("Sections must occur once, Parameters before Functions before Outputs.");
                    }
                    
                    if (line == "Functions")
                        functions = ShaderFunctionCompiler.ReadSection(lines, ref i, source, functionSources);
                    section = line;
                    previous = null;
                    
                    continue;
                }
                
                if (section == "")
                {
                    var (name, value) = Assignment(line);

                    if (name is not ("Version" or "Surface" or "Fog"))
                    {
                        throw new InvalidDataException($"Unknown header '{name}'.");
                    }

                    if (!headers.TryAdd(name, (value, i + 1)))
                    {
                        throw new InvalidDataException($"Duplicate header '{name}'.");
                    }
                }
                else if (section == "Parameters")
                {
                    var colon = line.IndexOf(':');
                    
                    if (colon < 1)
                    {
                        throw new InvalidDataException("Expected Name: Type = Default.");
                    }
                    
                    var name = line[..colon].Trim();
                    
                    ValidateName(name);
                    
                    var declaration = line[(colon + 1)..].Trim();
                    
                    var equal = declaration.IndexOf('=');
                    
                    var typeName = equal < 0 ? declaration : declaration[..equal].Trim();
                    var type = Named<ShaderAssetParameterType>(typeName);
                    
                    var value = equal < 0 && type == ShaderAssetParameterType.Texture ? null :
                        equal < 0 ? throw new InvalidDataException("A default value is required.") : Value(type, declaration[(equal + 1)..].Trim());

                    if (!parameters.TryAdd(name, new(type, value)))
                    {
                        throw new InvalidDataException($"Duplicate parameter '{name}'.");
                    }
                }
                else
                {
                    if (!line.Contains('='))
                    {
                        if (previous == null || lines[i].Length == lines[i].TrimStart().Length)
                        {
                            throw new InvalidDataException("Expected Output = Expression, or an indented continuation.");
                        }
                        
                        sourceLines[previous.Value].Add((outputs[previous.Value].Length + 1, i + 1, lines[i].Length - lines[i].TrimStart().Length + 1));
                        outputs[previous.Value] += "\n" + line;
                        
                        continue;
                    }
                    
                    var (name, expression) = Assignment(line);
                    var output = Named<ShaderAssetOutput>(name);

                    if (!outputs.TryAdd(output, expression))
                    {
                        throw new InvalidDataException($"Duplicate output '{name}'.");
                    }
                    
                    var column = lines[i].IndexOf('=') + 1;

                    while (column < lines[i].Length && char.IsWhiteSpace(lines[i][column]))
                    {
                        column++;
                    }
                    
                    sourceLines[output] = [(0, i + 1, column + 1)];
                    previous = output;
                }
            }
            
            catch (Exception error) when (error is InvalidDataException or FormatException or OverflowException or ArgumentException)
            {
                throw Error(source, i + 1, error.Message, error);
            }
        }

        if (!headers.TryGetValue("Surface", out var surface))
        {
            throw Error(source, 1, "Surface = Lit or Unlit is required.");
        }
        
        var version = 1;
        
        if (headers.TryGetValue("Version", out var versionHeader))
        {
            if (!int.TryParse(versionHeader.Value, NumberStyles.Integer, Culture, out version) || version != 1)
            {
                throw Error(source, versionHeader.Line, "Unsupported version. Expected 1.");
            }
        }
        
        ShaderSurface surfaceMode;

        try
        {
            surfaceMode = Named<ShaderSurface>(surface.Value);
        }
        catch (InvalidDataException error)
        {
            throw Error(source, surface.Line, error.Message);
        }
        
        var fog = new ShaderFogSettings();
        
        if (headers.TryGetValue("Fog", out var fogHeader))
        {
            fog = fogHeader.Value switch
            {
                "On" or "true" => new(ShaderFogMode.On),
                "Off" or "false" => new(ShaderFogMode.Off),
                _ => new(ShaderFogMode.Parameter, fogHeader.Value)
            };

            if (fog.Mode == ShaderFogMode.Parameter && (!parameters.TryGetValue(fog.Parameter!, out var p) ||
                                                        p.Type != ShaderAssetParameterType.Bool))
            {
                throw Error(source, fogHeader.Line, "Fog must be On, Off, or an existing Bool parameter name.");
            }
        }
        
        var asset = new ShaderAsset
        {
            Version = version, Surface = surfaceMode, Fog = fog, Parameters = parameters, Outputs = outputs,
            SourceName = source, Functions = functions, FunctionSources = functionSources, FunctionLibraries = libraries,
            ExpressionSources = sourceLines.ToDictionary(pair => pair.Key, pair => new ShaderExpressionSource(outputs[pair.Key], pair.Value.ToArray()))
        };

        try
        {
            asset.Validate();
        }
        catch (InvalidDataException error)
        {
            throw Error(source, 1, error.Message);
        }
        
        return asset;
    }

    private static InvalidDataException Error(string source, int line, string message, Exception? inner = null)
    {
        return new InvalidDataException($"{source}({line},1): {message}", inner);
    }

    private static T Named<T>(string text) where T : struct, Enum
    {
        return Enum.GetNames<T>().Contains(text, StringComparer.Ordinal)
            ? Enum.Parse<T>(text)
            : throw new InvalidDataException($"Unknown {typeof(T).Name} '{text}'.");
    }

    private static (string Name, string Value) Assignment(string text)
    {
        var equal = text.IndexOf('=');

        if (equal < 1 || string.IsNullOrWhiteSpace(text[(equal + 1)..]))
        {
            throw new InvalidDataException("Expected Name = Value.");
        }
        
        return (text[..equal].Trim(), text[(equal + 1)..].Trim());
    }

    private static float Number(string text)
    {
        var value = float.Parse(text, NumberStyles.Float, Culture);

        if (!float.IsFinite(value))
        {
            throw new InvalidDataException("Numbers must be finite.");
        }
        
        return value;
    }

    private static object? Value(ShaderAssetParameterType type, string text)
    {
        switch (type)
        {
            case ShaderAssetParameterType.Bool:
                return text switch { "true" => true, "false" => false, _ => throw new InvalidDataException("Use true or false.") };
            case ShaderAssetParameterType.Int: return int.Parse(text, NumberStyles.Integer, Culture);
            case ShaderAssetParameterType.Float: return Number(text);
            case ShaderAssetParameterType.Texture:
                if (text == "None")
                {
                    return null;
                }

                if (!ValidTexture(text))
                {
                    throw new InvalidDataException("Use a relative Content texture name with /, or None.");
                }
                
                return text;
            case ShaderAssetParameterType.Color:
                var property = typeof(Color).GetProperty(text, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
                if (property?.PropertyType == typeof(Color))
                {
                    return property.GetValue(null)!;
                }
                
                break;
        }
        
        var prefix = type + "(";

        if (!text.StartsWith(prefix, StringComparison.Ordinal) || !text.EndsWith(')'))
        {
            throw new InvalidDataException($"Expected {type}(components). Colors also accept names such as White.");
        }
        
        var values = text[prefix.Length..^1].Split(',').Select(v => Number(v.Trim())).ToArray();
        
        return type switch
        {
            ShaderAssetParameterType.Vector2 when values.Length == 2 => new Vector2(values[0], values[1]),
            ShaderAssetParameterType.Vector3 when values.Length == 3 => new Vector3(values[0], values[1], values[2]),
            ShaderAssetParameterType.Color when values.Length is 3 or 4 => new Color(values[0], values[1], values[2], values.Length == 4 ? values[3] : 1),
            _ => throw new InvalidDataException($"Wrong component count for {type}.")
        };
    }

    internal static string Write(ShaderAsset asset)
    {
        asset.Validate();
        
        var result = new StringBuilder();
        
        result.AppendLine("Version = 1").AppendLine($"Surface = {asset.Surface}");
        result.AppendLine("Fog = " + (asset.Fog.Mode == ShaderFogMode.Parameter ? asset.Fog.Parameter : asset.Fog.Mode.ToString()));
        result.AppendLine().AppendLine("Parameters");

        foreach (var (name, parameter) in asset.Parameters)
        {
            result.AppendLine($"    {name}: {parameter.Type} = {Format(parameter.DefaultValue)}");
        }
        
        if (asset.Functions.Count > 0)
        {
            result.AppendLine().AppendLine("Functions");
            
            foreach (var function in asset.Functions.Values)
            {
                var lines = function.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
                var margin = lines.Where(l => !string.IsNullOrWhiteSpace(l))
                    .Min(l => l.Length - l.TrimStart().Length);

                foreach (var line in lines)
                {
                    result.AppendLine("    " + (line.Length >= margin ? line[margin..] : "").TrimEnd());
                }
            }
        }
        
        result.AppendLine().AppendLine("Outputs");
        
        foreach (var (name, expression) in asset.Outputs)
        {
            var lines = expression.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            result.AppendLine($"    {name} = {lines[0].Trim()}");

            foreach (var line in lines.Skip(1))
            {
                result.AppendLine("        " + line.Trim());
            }
        }
        
        // Ensure programmatically constructed source is representable by the same format.
        _ = Parse(result.ToString(), "<serialized shader>", asset.FunctionLibraries);
        
        return result.ToString();
    }

    private static string F(float value)
    {
        return value.ToString("R", Culture);
    }

    private static string Format(object? value)
    {
        return value switch
        {
            null => "None",
            bool b => b ? "true" : "false",
            int i => i.ToString(Culture),
            float f => F(f),
            Color c => $"Color({F(c.R)}, {F(c.G)}, {F(c.B)}, {F(c.A)})",
            Vector2 v => $"Vector2({F(v.X)}, {F(v.Y)})",
            Vector3 v => $"Vector3({F(v.X)}, {F(v.Y)}, {F(v.Z)})",
            string name => name,
            _ => throw new InvalidDataException("Unsupported parameter default.")
        };
    }
}
