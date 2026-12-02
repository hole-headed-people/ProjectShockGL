using System.Collections.ObjectModel;
using T = ProjectShockGL.Core.ShaderAssetParameterType;

namespace ProjectShockGL.Core;

[Flags]
public enum ShaderStage { Vertex = 1, Pixel = 2 }

public sealed record ShaderBuiltinSignature(IReadOnlyList<ShaderAssetParameterType> Parameters, ShaderAssetParameterType ReturnType);

public sealed class ShaderBuiltinFunction
{
    public string Name { get; }
    public ShaderStage Stages { get; }
    public string Description { get; }
    public IReadOnlyList<ShaderBuiltinSignature> Signatures { get; }
    internal ShaderBuiltinOperation Operation { get; }
    internal ShaderBuiltinFunction(string name, ShaderStage stages, string description, IReadOnlyList<ShaderBuiltinSignature> signatures)
    {
        Name = name; 
        Stages = stages; 
        Description = description; 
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
    
    internal ShaderBuiltinData(string name, T type, ShaderStage stages, string description, Func<bool, bool, string> emit)
    {
        Name = name; 
        Type = type; 
        Stages = stages; 
        Description = description; 
        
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
    public static IReadOnlyDictionary<string, ShaderBuiltinData> Data { get; }
    public static IReadOnlyDictionary<string, ShaderBuiltinFunction> Functions { get; }

    static ShaderBuiltinCatalog()
    {
        var data = new Dictionary<string, ShaderBuiltinData>(StringComparer.Ordinal);
        var functions = new Dictionary<string, ShaderBuiltinFunction>(StringComparer.Ordinal);
        
        AddData("UV", T.Vector2, ShaderStage.Vertex | ShaderStage.Pixel, "Текстурные координаты поверхности.", (vertexStage, unlit) => vertexStage ? unlit ? "(uUvRect.xy + aTexCoord * uUvRect.zw)" : "aTexCoord" : "vTexCoord");
        AddData("LocalPosition", T.Vector3, ShaderStage.Vertex | ShaderStage.Pixel, "Локальное положение: исходное в Vertex, деформированное в Pixel.", (vertexStage, unlit) => vertexStage ? "aPosition" : "saLocalPosition");
        AddData("WorldPosition", T.Vector3, ShaderStage.Vertex | ShaderStage.Pixel, "Мировое положение: исходное в Vertex, деформированное в Pixel.", (vertexStage, unlit) => vertexStage ? "(uModel * vec4(aPosition, 1.0)).xyz" : "vWorldPos");
        AddData("LocalNormal", T.Vector3, ShaderStage.Vertex | ShaderStage.Pixel, "Локальная нормаль; Pixel учитывает сторону грани.", (vertexStage, unlit) => vertexStage ? "saNormalize(aNormal)" : "(saNormalize(saLocalNormalValue) * (gl_FrontFacing ? 1.0 : -1.0))");
        AddData("Normal", T.Vector3, ShaderStage.Vertex | ShaderStage.Pixel, "Псевдоним WorldNormal.", (vertexStage, unlit) => vertexStage ? "saNormalize(transpose(inverse(mat3(uModel))) * aNormal)" : "saNormal");
        AddData("WorldNormal", T.Vector3, ShaderStage.Vertex | ShaderStage.Pixel, "Нормализованная мировая нормаль; Pixel учитывает сторону грани.", (vertexStage, unlit) => vertexStage ? "saNormalize(transpose(inverse(mat3(uModel))) * aNormal)" : "saNormal");
        AddData("CameraPosition", T.Vector3, ShaderStage.Vertex | ShaderStage.Pixel, "Положение камеры текущего прохода.", (vertexStage, unlit) => "uCameraPos");
        AddData("CameraForward", T.Vector3, ShaderStage.Vertex | ShaderStage.Pixel, "Направление камеры текущего прохода.", (vertexStage, unlit) => "uCameraForward");
        AddData("CameraRight", T.Vector3, ShaderStage.Vertex | ShaderStage.Pixel, "Правая ось камеры текущего прохода.", (vertexStage, unlit) => "uCameraRight");
        AddData("CameraUp", T.Vector3, ShaderStage.Vertex | ShaderStage.Pixel, "Верхняя ось камеры текущего прохода.", (vertexStage, unlit) => "uCameraUp");
        AddData("ViewDirection", T.Vector3, ShaderStage.Pixel, "Нормализованное направление от поверхности к камере.", (vertexStage, unlit) => "saViewDirection");
        AddData("Time", T.Float, ShaderStage.Vertex | ShaderStage.Pixel, "Time.ElapsedTime с учётом масштаба времени.", (vertexStage, unlit) => "uTime");
        AddData("UnscaledTime", T.Float, ShaderStage.Vertex | ShaderStage.Pixel, "Time.UnscaledElapsedTime без масштаба времени.", (vertexStage, unlit) => "uUnscaledTime");
        AddData("ScreenSize", T.Vector2, ShaderStage.Vertex | ShaderStage.Pixel, "Размер области рендера в пикселях.", (vertexStage, unlit) => "uScreenSize");
        AddData("ScreenUV", T.Vector2, ShaderStage.Pixel, "UV области рендера; начало снизу слева.", (vertexStage, unlit) => "((gl_FragCoord.xy - uViewportOrigin) / max(uScreenSize, vec2(1.0)))");
        AddFunction("Sample", ShaderStage.Pixel, "Выборка текстуры по UV.");
        AddFunction("RGB", ShaderStage.Vertex | ShaderStage.Pixel, "RGB без альфы.");
        AddFunction("Sin", ShaderStage.Vertex | ShaderStage.Pixel, "Синус в радианах, покомпонентно.");
        AddFunction("Cos", ShaderStage.Vertex | ShaderStage.Pixel, "Косинус в радианах, покомпонентно.");
        AddFunction("Normalize", ShaderStage.Vertex | ShaderStage.Pixel, "Нормализация с защитой нулевой длины.");
        AddFunction("Dot", ShaderStage.Vertex | ShaderStage.Pixel, "Скалярное произведение.");
        AddFunction("Fresnel", ShaderStage.Vertex | ShaderStage.Pixel, "Краевая подсветка по нормали, взгляду и степени.");
        AddFunction("Lerp", ShaderStage.Vertex | ShaderStage.Pixel, "Линейная интерполяция без ограничения коэффициента.");
        AddFunction("Clamp", ShaderStage.Vertex | ShaderStage.Pixel, "Ограничение нижней и верхней границами.");
        AddFunction("Vector2", ShaderStage.Vertex | ShaderStage.Pixel, "Создание двумерного вектора.");
        AddFunction("Vector3", ShaderStage.Vertex | ShaderStage.Pixel, "Создание трёхмерного вектора.");
        AddFunction("Color", ShaderStage.Vertex | ShaderStage.Pixel, "Создание цвета; без явной альфы она равна 1.");
        
        Data = new ReadOnlyDictionary<string, ShaderBuiltinData>(data);
        Functions = new ReadOnlyDictionary<string, ShaderBuiltinFunction>(functions);
        
        return;

        void AddData(string name, T type, ShaderStage stages, string description, Func<bool, bool, string> emit)
        {
            data.Add(name, new(name, type, stages, description, emit));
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
            
            functions.Add(name, new(name, stages, description, signatures.AsReadOnly()));
            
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