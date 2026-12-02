using System.Collections.ObjectModel;
using T = ProjectShockGL.Core.ShaderAssetParameterType;

namespace ProjectShockGL.Core;

[Flags]
public enum ShaderStage { Vertex = 1, Pixel = 2 }

public sealed record ShaderBuiltinSignature(IReadOnlyList<ShaderAssetParameterType> Parameters, ShaderAssetParameterType ReturnType);

/// <summary>A complete, compilable example. Stage describes this example, not every possible use of the entry.</summary>
public sealed record ShaderBuiltinExample(ShaderStage Stage, string Source, string Description);

public sealed class ShaderBuiltinFunction
{
    public string Name { get; }
    public ShaderStage Stages { get; }
    public string Description { get; }
    public ShaderBuiltinExample Example { get; }
    public IReadOnlyList<ShaderBuiltinSignature> Signatures { get; }
    internal ShaderBuiltinOperation Operation { get; }
    internal ShaderBuiltinFunction(string name, ShaderStage stages, string description, IReadOnlyList<ShaderBuiltinSignature> signatures, ShaderBuiltinExample example)
    {
        Name = name; 
        Stages = stages; 
        Description = description;
        Example = example; 
        Signatures = signatures;
        Operation = Enum.Parse<ShaderBuiltinOperation>(name);
    }
}

public sealed class ShaderBuiltinData
{
    private readonly Func<bool, bool, string> _emit;
    
    public string Name { get; }
    public ShaderAssetParameterType Type { get; }
    public ShaderStage Stages { get; }
    public string Description { get; }
    public ShaderBuiltinExample Example { get; }
    
    internal ShaderBuiltinData(string name, T type, ShaderStage stages, string description, Func<bool, bool, string> emit, ShaderBuiltinExample example)
    {
        Name = name; 
        Type = type; 
        Stages = stages; 
        Description = description;
        Example = example; 
        
        _emit = emit;
    }
    
    internal string Emit(bool vertexStage, bool unlit)
    {
        return _emit(vertexStage, unlit);
    }
}

internal enum ShaderBuiltinOperation
{
    Sample, 
    RGB, 
    Sin, 
    Cos, 
    Normalize, 
    Dot, Fresnel, 
    Lerp, 
    Clamp, 
    Vector2, 
    Vector3, 
    Color
}

/// <summary>Immutable built-in definitions shared by validation, GLSL generation and tooling.
/// Asset Parameters remain local to each ShaderAsset.</summary>
public static class ShaderBuiltinCatalog
{
    public static IReadOnlyDictionary<T, IReadOnlyList<string>> Components { get; } =
        new ReadOnlyDictionary<T, IReadOnlyList<string>>(new Dictionary<T, IReadOnlyList<string>>
        {
            [T.Vector2] = Array.AsReadOnly(new[] { "x", "y" }),
            [T.Vector3] = Array.AsReadOnly(new[] { "x", "y", "z" }),
            [T.Color] = Array.AsReadOnly(new[] { "r", "g", "b", "a" })
        });

    public static IReadOnlyDictionary<string, ShaderBuiltinData> Data { get; }
    public static IReadOnlyDictionary<string, ShaderBuiltinFunction> Functions { get; }

    static ShaderBuiltinCatalog()
    {
        var data = new Dictionary<string, ShaderBuiltinData>(StringComparer.Ordinal);
        var functions = new Dictionary<string, ShaderBuiltinFunction>(StringComparer.Ordinal);
        var examples = new Dictionary<string, ShaderBuiltinExample>(StringComparer.Ordinal)
        {
            ["UV"] = Example("Vector3(UV.x, UV.y, 0)", "BaseColor"),
            ["LocalPosition"] = Example("LocalPosition", "VertexPosition"),
            ["WorldPosition"] = Example("WorldPosition * 0.1", "BaseColor"),
            ["LocalNormal"] = Example("LocalNormal * 0.5 + Vector3(0.5)", "BaseColor"),
            ["Normal"] = Example("Normal * 0.5 + Vector3(0.5)", "BaseColor"),
            ["WorldNormal"] = Example("WorldNormal * 0.5 + Vector3(0.5)", "BaseColor"),
            ["CameraPosition"] = Example("CameraPosition * 0.1", "BaseColor"),
            ["CameraForward"] = Example("CameraForward * 0.5 + Vector3(0.5)", "BaseColor"),
            ["CameraRight"] = Example("CameraRight * 0.5 + Vector3(0.5)", "BaseColor"),
            ["CameraUp"] = Example("CameraUp * 0.5 + Vector3(0.5)", "BaseColor"),
            ["ViewDirection"] = Example("ViewDirection * 0.5 + Vector3(0.5)", "BaseColor"),
            ["Time"] = Example("Vector3(Sin(Time) * 0.5 + 0.5)"),
            ["UnscaledTime"] = Example("Vector3(Sin(UnscaledTime) * 0.5 + 0.5)"),
            ["ScreenSize"] = Example("Vector3(ScreenSize * 0.001, 0)", "BaseColor"),
            ["ScreenUV"] = Example("Vector3(ScreenUV.x, ScreenUV.y, 0)", "BaseColor"),
            ["Sample"] = Example("Sample(MainTexture, UV)", "BaseColor", "    MainTexture: Texture"),
            ["RGB"] = Example("RGB(Color(0.2, 0.8, 1, 0.5))"),
            ["Sin"] = Example("Vector3(Sin(Time) * 0.5 + 0.5)"),
            ["Cos"] = Example("Vector3(Cos(Time) * 0.5 + 0.5)"),
            ["Normalize"] = Example("Normalize(Vector3(1, 2, 0)) * 0.5 + Vector3(0.5)", "BaseColor"),
            ["Dot"] = Example("Vector3(Clamp(Dot(WorldNormal, Vector3(0, 1, 0)), 0, 1))", "BaseColor"),
            ["Fresnel"] = Example("Vector3(Fresnel(WorldNormal, ViewDirection, 3))", note:
                "Fresnel supports Vertex and Pixel, but ViewDirection makes this particular example Pixel-only."),
            ["Lerp"] = Example("Lerp(Vector3(1, 0, 0), Vector3(0, 0, 1), 0.5)", "BaseColor"),
            ["Clamp"] = Example("Vector3(Clamp(Sin(Time), 0, 1))"),
            ["Vector2"] = Example("Vector3(Vector2(0.2, 0.8).x)", "BaseColor"),
            ["Vector3"] = Example("Vector3(LocalPosition.x, LocalPosition.y, LocalPosition.z)", "BaseColor"),
            ["Color"] = Example("Color(Tint.r, Tint.g, Tint.b, Tint.a)", "BaseColor", "    Tint: Color = Color(0.2, 0.8, 1, 0.5)")
        };
        
        AddData("UV", T.Vector2, ShaderStage.Vertex | ShaderStage.Pixel, "Surface texture coordinates.", (vertexStage, unlit) => vertexStage ? unlit ? "(uUvRect.xy + aTexCoord * uUvRect.zw)" : "aTexCoord" : "vTexCoord");
        AddData("LocalPosition", T.Vector3, ShaderStage.Vertex | ShaderStage.Pixel, "Local position: original mesh position in Vertex, deformed surface position in Pixel.", (vertexStage, unlit) => vertexStage ? "aPosition" : "saLocalPosition");
        AddData("WorldPosition", T.Vector3, ShaderStage.Vertex | ShaderStage.Pixel, "World position: original mesh position in Vertex, deformed surface position in Pixel.", (vertexStage, unlit) => vertexStage ? "(uModel * vec4(aPosition, 1.0)).xyz" : "vWorldPos");
        AddData("LocalNormal", T.Vector3, ShaderStage.Vertex | ShaderStage.Pixel, "Normalized local normal. Pixel flips the normal on back faces.", (vertexStage, unlit) => vertexStage ? "saNormalize(aNormal)" : "(saNormalize(saLocalNormalValue) * (gl_FrontFacing ? 1.0 : -1.0))");
        AddData("Normal", T.Vector3, ShaderStage.Vertex | ShaderStage.Pixel, "Alias for WorldNormal.", (vertexStage, unlit) => vertexStage ? "saNormalize(transpose(inverse(mat3(uModel))) * aNormal)" : "saNormal");
        AddData("WorldNormal", T.Vector3, ShaderStage.Vertex | ShaderStage.Pixel, "Normalized world normal. Pixel flips the normal on back faces.", (vertexStage, unlit) => vertexStage ? "saNormalize(transpose(inverse(mat3(uModel))) * aNormal)" : "saNormal");
        AddData("CameraPosition", T.Vector3, ShaderStage.Vertex | ShaderStage.Pixel, "Camera position for the current render pass, including camera captures.", (vertexStage, unlit) => "uCameraPos");
        AddData("CameraForward", T.Vector3, ShaderStage.Vertex | ShaderStage.Pixel, "Camera forward direction for the current render pass.", (vertexStage, unlit) => "uCameraForward");
        AddData("CameraRight", T.Vector3, ShaderStage.Vertex | ShaderStage.Pixel, "Camera right axis for the current render pass.", (vertexStage, unlit) => "uCameraRight");
        AddData("CameraUp", T.Vector3, ShaderStage.Vertex | ShaderStage.Pixel, "Camera up axis for the current render pass.", (vertexStage, unlit) => "uCameraUp");
        AddData("ViewDirection", T.Vector3, ShaderStage.Pixel, "Normalized direction from the surface to the camera.", (vertexStage, unlit) => "saViewDirection");
        AddData("Time", T.Float, ShaderStage.Vertex | ShaderStage.Pixel, "Time.ElapsedTime in seconds, affected by the time scale.", (vertexStage, unlit) => "uTime");
        AddData("UnscaledTime", T.Float, ShaderStage.Vertex | ShaderStage.Pixel, "Time.UnscaledElapsedTime in seconds, unaffected by the time scale.", (vertexStage, unlit) => "uUnscaledTime");
        AddData("ScreenSize", T.Vector2, ShaderStage.Vertex | ShaderStage.Pixel, "Render viewport size in pixels; respects captures and resolution scale.", (vertexStage, unlit) => "uScreenSize");
        AddData("ScreenUV", T.Vector2, ShaderStage.Pixel, "Pixel coordinates normalized to the render viewport; origin at bottom left.", (vertexStage, unlit) => "((gl_FragCoord.xy - uViewportOrigin) / max(uScreenSize, vec2(1.0)))");
        AddFunction("Sample", ShaderStage.Pixel, "Sample a texture at the supplied UV coordinates; returns RGBA.");
        AddFunction("RGB", ShaderStage.Vertex | ShaderStage.Pixel, "Extract the RGB components of a Color as Vector3, discarding alpha.");
        AddFunction("Sin", ShaderStage.Vertex | ShaderStage.Pixel, "Sine in radians, evaluated component by component for vectors.");
        AddFunction("Cos", ShaderStage.Vertex | ShaderStage.Pixel, "Cosine in radians, evaluated component by component for vectors.");
        AddFunction("Normalize", ShaderStage.Vertex | ShaderStage.Pixel, "Normalize a vector, protecting against division by zero for a zero-length vector.");
        AddFunction("Dot", ShaderStage.Vertex | ShaderStage.Pixel, "Dot product of two vectors of the same dimension.");
        AddFunction("Fresnel", ShaderStage.Vertex | ShaderStage.Pixel, "Edge factor from a normal, view direction and exponent. Stronger at grazing angles.");
        AddFunction("Lerp", ShaderStage.Vertex | ShaderStage.Pixel, "Linear interpolation between two values. The interpolation factor is not clamped.");
        AddFunction("Clamp", ShaderStage.Vertex | ShaderStage.Pixel, "Clamp a value between lower and upper bounds.");
        AddFunction("Vector2", ShaderStage.Vertex | ShaderStage.Pixel, "Construct Vector2 from one scalar repeated twice, or two scalar components.");
        AddFunction("Vector3", ShaderStage.Vertex | ShaderStage.Pixel, "Construct Vector3 from one scalar, three scalars, or Vector2 and a scalar.");
        AddFunction("Color", ShaderStage.Vertex | ShaderStage.Pixel, "Construct RGBA Color. A single scalar fills RGB; omitted alpha is 1.");
        
        Data = new ReadOnlyDictionary<string, ShaderBuiltinData>(data);
        Functions = new ReadOnlyDictionary<string, ShaderBuiltinFunction>(functions);
        
        return;

        void AddData(string name, T type, ShaderStage stages, string description, Func<bool, bool, string> emit)
        {
            data.Add(name, new(name, type, stages, description, emit, examples[name]));
        }

        void AddFunction(string name, ShaderStage stages, string description)
        {
            // Expand type families once. Parsing uses only the resulting exact signatures.
            var signatures = new List<ShaderBuiltinSignature>();
            var types = Enum.GetValues<T>();
            
            for (var count = 1; count <= 4; count++)
            {
                Expand(new T[count], 0);
            }
            
            functions.Add(name, new(name, stages, description, signatures.AsReadOnly(), examples[name]));
            
            return;

            void Expand(T[] arguments, int index)
            {
                if (index == arguments.Length)
                {
                    if (Resolve(name, arguments) is { } result)
                    {
                        signatures.Add(new(Array.AsReadOnly((T[])arguments.Clone()), result));
                    }
                    
                    return;
                }

                foreach (var type in types)
                {
                    arguments[index] = type; 
                    Expand(arguments, index + 1);
                }
            }
        }
    }

    private static ShaderBuiltinExample Example(string expression, string output = "Emission", string parameters = "", string note = "")
    {
        var source = "Surface = Unlit\nFog = Off\n";

        if (parameters.Length > 0)
        {
            source += "\nParameters\n" + parameters + "\n";
        }
        
        source += "\nOutputs\n    " + output + " = " + expression;
        
        return new(output == "VertexPosition" ? ShaderStage.Vertex : ShaderStage.Pixel, source, note);
    }
    
    private static bool Scalar(T type)
    {
        return type is T.Int or T.Float;
    }

    private static bool Numeric(T type)
    {
        return Scalar(type) || type is T.Vector2 or T.Vector3 or T.Color;
    }

    private static bool Compatible(T a, T b, out T result)
    {
        result = a;

        if (a == b && Numeric(a))
        {
            return true;
        }

        if (!Scalar(a) || !Scalar(b))
        {
            return false;
        }
        
        result = a == T.Float || b == T.Float ? T.Float : T.Int;
        
        return true;
    }
    
    private static T? Resolve(string name, T[] types)
    {
        T result;
        
        switch (name)
        {
            case "Sample":
                if (!Signature(T.Texture, T.Vector2))
                {
                    break;
                }

return T.Color;
            case "RGB":
                if (Signature(T.Color))
                {
                    return T.Vector3;
                } 
                
                break;
            case "Sin": case "Cos":
                if (types.Length == 1 && Numeric(types[0]) && types[0] != T.Color)
                {
                    return Scalar(types[0]) ? T.Float : types[0];
                }
                
                break;
            case "Normalize":
                if (types.Length == 1 && types[0] is T.Vector2 or T.Vector3)
                {
                    return types[0];
                }
                
                break;
            case "Dot":
                if (types.Length == 2 && types[0] == types[1] && types[0] is T.Vector2 or T.Vector3)
                {
                    return T.Float;
                }
                
                break;
            case "Fresnel":
                if (types.Length == 3 && types[0] == T.Vector3 && types[1] == T.Vector3 && Scalar(types[2]))
                {
                    return T.Float;
                }

                break;
            case "Lerp":
                if (types.Length == 3 && Scalar(types[2]) && Compatible(types[0], types[1], out result))
                {
                    return Scalar(result) ? T.Float : result;
                }
                
                break;
            case "Clamp":
                if (types.Length == 3 && Numeric(types[0]) &&
                    (types[1] == types[0] && types[2] == types[0] || Scalar(types[1]) && Scalar(types[2])))
                {
                    return Scalar(types[0]) ? (types.Contains(T.Float) ? T.Float : T.Int) : types[0];
                }
                
                break;
            case "Vector2":
                if (types.Length is 1 or 2 && AllScalars())
                {
                    return T.Vector2;
                }
                
                break;
            case "Vector3":
                if (types.Length is 1 or 3 && AllScalars() || Signature(T.Vector2, T.Float) ||
                    Signature(T.Vector2, T.Int))
                {
                    return T.Vector3;
                }
                
                break;
            case "Color":
                if (types.Length is 1 or 3 or 4 && AllScalars() || Signature(T.Vector3, T.Float) ||
                    Signature(T.Vector3, T.Int))
                {
                    return T.Color;
                }
                
                break;
}
        
        return null;

        bool AllScalars()
        {
            return types.All(Scalar);
        }

        bool Signature(params T[] expected)
        {
            return types.SequenceEqual(expected);
        }
    }
}