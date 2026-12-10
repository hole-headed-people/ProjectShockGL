using System.Collections.ObjectModel;
using System.Globalization;
using System.Numerics;
using ProjectShockGL.Core;
using T = ProjectShockGL.Core.ShaderAssetParameterType;

namespace ProjectShockGL.Rendering;

/// <summary>Generated text and name bindings only. No Content cache or GPU objects are created.</summary>
public sealed record ShaderAssetSources(string VertexSource, string FragmentSource, IReadOnlyDictionary<string, string> ParameterUniforms);

public static class ShaderAssetGenerator
{
    /// <summary>Supply the matching Lit or Unlit templates from Content/Shaders.</summary>
    public static ShaderAssetSources Generate(ShaderAsset asset, string vertexTemplate, string fragmentTemplate, bool instanced = false, bool ui = false)
    {
        ArgumentNullException.ThrowIfNull(asset);
        ArgumentNullException.ThrowIfNull(vertexTemplate);
        ArgumentNullException.ThrowIfNull(fragmentTemplate);
        
        if (instanced)
        {
            vertexTemplate = ReplaceOnce(vertexTemplate, "layout (location = 3) in mat4 aInstanceModel;", "layout (location = 3) in mat4 aInstanceModel;\n#define uModel aInstanceModel");
            // Generated vertex expressions use uModel; the macro selects the per-instance transform.
            vertexTemplate = vertexTemplate.Replace("aInstanceModel * vec4(aPosition, 1.0)", "uModel * vec4(aPosition, 1.0)", StringComparison.Ordinal);
        }
        var program = asset.ParseProgram();
        var expressions = program.Outputs;
        if (ui && (instanced || asset.Surface != ShaderSurface.Unlit)) throw new InvalidDataException("UI ShaderAsset must use Surface = Unlit without instancing.");

        var uniforms = asset.Parameters.Keys.Select((name, index) => (name, uniform: "saParameter" + index))
            .ToDictionary(pair => pair.name, pair => pair.uniform, StringComparer.Ordinal);
        
        var emitter = new Emitter(uniforms, program.Functions);
        var declarations = "uniform float uTime;\nuniform float uUnscaledTime;\nuniform vec2 uScreenSize;\nuniform vec2 uViewportOrigin;\n" +
            "uniform vec3 uCameraForward;\nuniform vec3 uCameraRight;\nuniform vec3 uCameraUp;\n";

foreach (var (name, parameter) in asset.Parameters)
        {
            declarations += $"uniform {TypeName(parameter.Type)} {uniforms[name]}";
            declarations += parameter.Type == T.Texture ? ";\n" : " = " + Default(parameter.DefaultValue!) + ";\n";
        }
        
        declarations += """
vec2 saNormalize(vec2 v) { return v / max(length(v), 0.000001); }
vec3 saNormalize(vec3 v) { return v / max(length(v), 0.000001); }
float saFresnel(vec3 n, vec3 v, float power) {
    return pow(clamp(1.0 - dot(saNormalize(n), saNormalize(v)), 0.0, 1.0), power);
}

""";
        var baseColor = expressions.TryGetValue(ShaderAssetOutput.BaseColor, out var color) ? emitter.Emit(color) : ui ? "texColor" : "texColor * uColor";

        if (color?.Type == T.Vector3)
        {
            baseColor = $"vec4({baseColor}, {(ui ? "texColor.a" : "texColor.a * uColor.a")})";
        }
        
        var alpha = expressions.TryGetValue(ShaderAssetOutput.Alpha, out var alphaExpression)
            ? emitter.As(alphaExpression, T.Float) : "saColor.a";
        
        if (ui) alpha = $"({alpha}) * uColor.a";
        var surface = """
    vec4 texColor = texture(uTexture, vTexCoord);
    vec3 saNormal = saNormalize(vNormal);
    if (!gl_FrontFacing) saNormal = -saNormal;
    vec3 saViewDirection = saNormalize(uCameraPos - vWorldPos);
""" + $"\n    vec4 saColor = {baseColor};\n    float saAlpha = {alpha};\n" +
            "    if (uSurfaceMode == 1 && saAlpha < uAlphaCutoff) discard;\n" +
            (asset.Surface == ShaderSurface.Lit ? "    vec3 baseColor = saColor.rgb;\n" : "    vec3 finalColor = saColor.rgb;\n");
        
        var fragment = ReplaceRange(fragmentTemplate, "/* SHADER_ASSET_SURFACE_BEGIN */", "/* SHADER_ASSET_SURFACE_END */", surface);
        fragment = ReplaceOnce(fragment, "/* SHADER_ASSET_DECLARATIONS */", declarations + emitter.FunctionDeclarations() +
            "in vec3 saLocalPosition;\nin vec3 saLocalNormalValue;\n" + (asset.Surface == ShaderSurface.Unlit ? "in vec3 vNormal;\n" : ""));
        
        var fog = ui ? " && false" : asset.Fog.Mode switch
        {
            ShaderFogMode.On => "",
            ShaderFogMode.Off => " && false",
            _ => " && " + uniforms[asset.Fog.Parameter!]
        };
        
        fragment = ReplaceOnce(fragment, "/* SHADER_ASSET_FOG */", fog);
        fragment = ReplaceOnce(fragment, "texColor.a * uColor.a /* SHADER_ASSET_ALPHA */", "saAlpha");
        
        var emission = expressions.TryGetValue(ShaderAssetOutput.Emission, out var glow) ? emitter.Emit(glow) : "vec3(0.0)";
        
        if (asset.Surface == ShaderSurface.Lit)
        {
            fragment = ReplaceOnce(fragment, "/* LIT_EMISSION */", "");
            fragment = ReplaceOnce(fragment, "void main()", "#define LIT_HAS_EMISSION\nvec3 GetEmission(vec3 saNormal, vec3 saViewDirection) { return " + emission + "; }\nvoid main()");
        }
        else
        {
            fragment = ReplaceOnce(fragment, "/* SHADER_ASSET_EMISSION */", ui ? "finalColor = (finalColor + " + emission + ") * uColor.rgb;" : "finalColor += " + emission + ";");
        }
        
        // Vertex expressions see original mesh coordinates. Fragment varyings carry the deformed surface.
        var vertexEmitter = new Emitter(uniforms, program.Functions, vertexStage: true, unlit: asset.Surface == ShaderSurface.Unlit);
        var position = expressions.TryGetValue(ShaderAssetOutput.VertexPosition, out var deformation)
            ? vertexEmitter.Emit(deformation) : "aPosition";
        var vertex = ReplaceOnce(vertexTemplate, "void main()", declarations + vertexEmitter.FunctionDeclarations() + "uniform vec3 uCameraPos;\nout vec3 saLocalPosition;\nout vec3 saLocalNormalValue;\nvoid main()");
                vertex = ReplaceOnce(vertex, "    vTexCoord =", "    vec3 saPosition = " + position + ";\n    saLocalPosition = saPosition;\n    saLocalNormalValue = aNormal;\n    vTexCoord =");
        vertex = ReplaceOnce(vertex, "    vec4 worldPos = uModel * vec4(aPosition, 1.0);", "    vec4 worldPos = uModel * vec4(saPosition, 1.0);");
        
        if (asset.Surface == ShaderSurface.Unlit)
        {
            vertex = ReplaceOnce(vertex, "out vec3 vWorldPos;", "out vec3 vWorldPos;\nout vec3 vNormal;");
            vertex = ReplaceOnce(vertex, "    vWorldPos = worldPos.xyz;", "    vWorldPos = worldPos.xyz;\n    vNormal = transpose(inverse(mat3(uModel))) * aNormal;");
        }
        
        return new(vertex, fragment, new ReadOnlyDictionary<string, string>(uniforms));
    }

    private static string ReplaceOnce(string source, string marker, string value)
    {
        var index = source.IndexOf(marker, StringComparison.Ordinal);

        if (index < 0 || source.IndexOf(marker, index + marker.Length, StringComparison.Ordinal) >= 0)
        {
            throw new InvalidDataException($"Shader template requires exactly one '{marker}' marker.");
        }
        
        return source[..index] + value + source[(index + marker.Length)..];
    }
    private static string ReplaceRange(string source, string begin, string end, string value)
    {
        var start = source.IndexOf(begin, StringComparison.Ordinal);
        var finish = source.IndexOf(end, StringComparison.Ordinal);

        if (start < 0 || finish < start || source.IndexOf(begin, start + begin.Length, StringComparison.Ordinal) >= 0 ||
            source.IndexOf(end, finish + end.Length, StringComparison.Ordinal) >= 0)
        {
            throw new InvalidDataException("Shader template is missing unique surface markers.");
        }
        
        return source[..start] + value + source[(finish + end.Length)..];
    }
    
    private static string TypeName(T type)
    {
        return type switch
        {
            T.Bool => "bool", T.Int => "int", T.Float => "float", T.Vector2 => "vec2", T.Vector3 => "vec3",
            T.Color => "vec4", T.Texture => "sampler2D",
            _ => throw new InvalidDataException("Unknown expression type.")
        };
    }

    private static string Float(float value)
    {
        var text = value.ToString("R", CultureInfo.InvariantCulture);
        
        return text.Contains('.') || text.Contains('E') ? text : text + ".0";
    }
    
    private static string Default(object value)
    {
        return value switch
        {
            bool b => b ? "true" : "false",
            int i => i == int.MinValue ? "(-2147483647 - 1)" : i.ToString(CultureInfo.InvariantCulture),
            float f => Float(f),
            Vector2 v => $"vec2({Float(v.X)}, {Float(v.Y)})",
            Vector3 v => $"vec3({Float(v.X)}, {Float(v.Y)}, {Float(v.Z)})",
            Color c => $"vec4({Float(c.R)}, {Float(c.G)}, {Float(c.B)}, {Float(c.A)})",
            _ => throw new InvalidDataException("Unsupported uniform default.")
        };
    }

    private sealed class Emitter(Dictionary<string, string> uniforms,
        IReadOnlyDictionary<string, ShaderFunctionDefinition> functions, bool vertexStage = false, bool unlit = false,
        IReadOnlyDictionary<string, string>? locals = null, IReadOnlyDictionary<string, string>? data = null)
    {
        private int _depth;
        
        public string As(ShaderExpression expression, T type)
        {
            var value = Emit(expression);
            return expression.Type == type ? value : $"{TypeName(type)}({value})";
        }
        
        public string Emit(ShaderExpression expression)
        {
            if (++_depth > 256)
            {
                throw new ShaderAssetException(expression.Location, "Generated expression tree is too deep (maximum 256).");
            }

            try
            {
                return EmitNode(expression);
            }
            finally
            {
                _depth--;
            }
        }
        
        private string EmitNode(ShaderExpression expression)
        {
            return expression switch
            {
                ShaderLiteralExpression literal => Default(literal.Value),
                ShaderNameExpression { IsParameter: true } name => uniforms[name.Name],
                ShaderNameExpression name => Data(name.Name),
                ShaderLocalExpression local => locals![local.Name],
                ShaderComponentExpression component => $"({Emit(component.Operand)}).{component.Component}",
                ShaderUserCallExpression call => UserCall(call),
                ShaderUnaryExpression unary => $"({unary.Operator}{Emit(unary.Operand)})",
                ShaderBinaryExpression binary => Binary(binary),
                ShaderCallExpression call => Call(call),
                _ => throw new InvalidDataException("Unknown expression node.")
            };
        }

        private string Data(string name) => data != null && data.TryGetValue(name, out var value)
            ? value : ShaderBuiltinCatalog.Data[name].Emit(vertexStage, unlit);

        private string FunctionName(string name) => "saFunction" + functions.Keys.ToList().IndexOf(name);

        private string UserCall(ShaderUserCallExpression call)
        {
            var definition = functions[call.Function];
            var arguments = call.Arguments.Select(Emit).Concat(definition.Data.Select(Data));
            return FunctionName(call.Function) + "(" + string.Join(", ", arguments) + ")";
        }

        public string FunctionDeclarations()
        {
            var result = new System.Text.StringBuilder();
            // The compiler inserts callees before callers, so GLSL needs no forward prototypes.
            foreach (var function in functions.Values)
            {
                if (vertexStage && !function.Stages.HasFlag(ShaderStage.Vertex)) continue;
                var localNames = function.Arguments.Select(a => a.Name).Concat(function.Values.Select(v => v.Name))
                    .Select((name, index) => (name, value: "saValue" + index))
                    .ToDictionary(p => p.name, p => p.value, StringComparer.Ordinal);
                var dataNames = function.Data.Select((name, index) => (name, value: "saData" + index))
                    .ToDictionary(p => p.name, p => p.value, StringComparer.Ordinal);
                var emitter = new Emitter(uniforms, functions, vertexStage, unlit, localNames, dataNames);
                var arguments = function.Arguments.Select(a => TypeName(a.Type) + " " + localNames[a.Name])
                    .Concat(function.Data.Select(n => TypeName(ShaderBuiltinCatalog.Data[n].Type) + " " + dataNames[n]));
                result.Append(TypeName(function.ReturnType)).Append(' ').Append(FunctionName(function.Name))
                    .Append('(').Append(string.Join(", ", arguments)).AppendLine(") {");
                foreach (var local in function.Values)
                    result.Append("    ").Append(TypeName(local.Type)).Append(' ').Append(localNames[local.Name])
                        .Append(" = ").Append(emitter.As(local.Expression, local.Type)).AppendLine(";");
                result.Append("    return ").Append(emitter.As(function.Result, function.ReturnType)).AppendLine(";")
                    .AppendLine("}");
            }
            return result.ToString();
        }
        private string Binary(ShaderBinaryExpression binary)
        {
            var scalar = binary.Type == T.Int ? T.Int : T.Float;
            
            return $"({Operand(binary.Left)} {binary.Operator} {Operand(binary.Right)})";
            
            string Operand(ShaderExpression value)
            {
                return As(value, value.Type is T.Int or T.Float ? scalar : value.Type);
            }
        }
        private string Call(ShaderCallExpression call)
        {
            var a = call.Arguments;

            return ShaderBuiltinCatalog.Functions[call.Function].Operation switch
            {
                ShaderBuiltinOperation.Sample => $"texture({E(0)}, {E(1)})",
                ShaderBuiltinOperation.RGB => $"({E(0)}).rgb",
                ShaderBuiltinOperation.Sin => $"sin({Numeric(0)})", ShaderBuiltinOperation.Cos => $"cos({Numeric(0)})",
                ShaderBuiltinOperation.Normalize => $"saNormalize({E(0)})", ShaderBuiltinOperation.Dot => $"dot({E(0)}, {E(1)})",
                ShaderBuiltinOperation.Fresnel => $"saFresnel({E(0)}, {E(1)}, {F(2)})",
                ShaderBuiltinOperation.Lerp => $"mix({As(a[0], call.Type)}, {As(a[1], call.Type)}, {F(2)})",
                ShaderBuiltinOperation.Clamp => $"clamp({As(a[0], call.Type)}, {Bound(a[1], call.Type)}, {Bound(a[2], call.Type)})",
                ShaderBuiltinOperation.Vector2 => "vec2(" + string.Join(", ", a.Select((_, i) => F(i))) + ")",
                ShaderBuiltinOperation.Vector3 => "vec3(" + string.Join(", ", a.Select(NumericExpression)) + ")",
                ShaderBuiltinOperation.Color when a.Count == 1 => $"vec4(vec3({F(0)}), 1.0)",
                ShaderBuiltinOperation.Color when a.Count == 3 => $"vec4({F(0)}, {F(1)}, {F(2)}, 1.0)",
                ShaderBuiltinOperation.Color => "vec4(" + string.Join(", ", a.Select(NumericExpression)) + ")",
                _ => throw new ShaderAssetException(call.Location, "Unsupported function.")
            };

            string Numeric(int i)
            {
                return a[i].Type is T.Int or T.Float ? F(i) : E(i);
            }

            string E(int i)
            {
                return Emit(a[i]);
            }

            string F(int i)
            {
                return As(a[i], T.Float);
            }
        }
        
        private string NumericExpression(ShaderExpression expression)
        {
            return expression.Type is T.Int or T.Float ? As(expression, T.Float) : Emit(expression);
        }

        private string Bound(ShaderExpression value, T type)
        {
            return As(value, value.Type is T.Int or T.Float ? type == T.Int ? T.Int : T.Float : type);
        }
    }
}
