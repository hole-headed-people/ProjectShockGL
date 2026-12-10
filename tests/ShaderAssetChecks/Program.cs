using System.Globalization;
using System.Numerics;
using ProjectShockGL.Core;
using ProjectShockGL.Rendering;

var count = 0;
void Check(bool condition) { if (!condition) throw new Exception("ShaderAsset check failed: " + count); count++; }
void Bad(string text, string expected)
{
    try { ShaderAsset.Parse(text, "Broken.shader"); throw new Exception("Invalid asset accepted"); }
    catch (InvalidDataException error) { Check(error.Message.Contains("Broken.shader(") && error.Message.Contains(expected)); }
}
const string source = """
// Complete editable description with typed expressions.
Version = 1
Surface = Lit
Fog = ApplyFog

Parameters
    MainTexture: Texture
    DetailTexture: Texture = Environment/Wall A
    ApplyFog: Bool = true
    Count: Int = 2
    Strength: Float = 1.25
    Tint: Color = White
    GlowColor: Color = Color(2, 0.5, 0.25, 1)
    UVScale: Vector2 = Vector2(2, 3)
    Offset: Vector3 = Vector3(0, 0.1, -2)

Outputs
    BaseColor = Sample(MainTexture, UV) * Tint
    Emission = Fresnel(WorldNormal, ViewDirection, 3)
        * RGB(GlowColor) * Strength
    Alpha = 1
    VertexPosition = LocalPosition + Offset
""";
var example = ShaderAsset.Read(Path.Combine(AppContext.BaseDirectory, "ItemGlow.shader"));
Check(example.Surface == ShaderSurface.Lit && example.Fog.Parameter == "ApplyFog" && example.Outputs.ContainsKey(ShaderAssetOutput.Emission));
var asset = ShaderAsset.Parse(source, "Example.shader");
Check(asset.Surface == ShaderSurface.Lit && asset.Version == 1);
Check(asset.Parameters.Count == 9 && asset.Outputs.Count == 4);
Check(asset.Parameters["MainTexture"].DefaultValue == null);
Check((string)asset.Parameters["DetailTexture"].DefaultValue! == "Environment/Wall A");
Check(asset.Parameters["Count"].DefaultValue is int and 2);
Check(asset.Parameters["Strength"].DefaultValue is float and 1.25f);
Check(asset.Parameters["ApplyFog"].DefaultValue is true);
Check(asset.Parameters["Tint"].DefaultValue!.Equals(Color.White));
Check(asset.Parameters["UVScale"].DefaultValue!.Equals(new Vector2(2, 3)));
Check(asset.Parameters["Offset"].DefaultValue!.Equals(new Vector3(0, .1f, -2)));
Check(asset.Fog == new ShaderFogSettings(ShaderFogMode.Parameter, "ApplyFog"));
Check(asset.Outputs[ShaderAssetOutput.Emission].Contains("\n* RGB"));
foreach (var fog in new[] { "On", "true", "Off", "false" })
{
    var parsed = ShaderAsset.Parse("Surface = Unlit\nFog = " + fog);
    Check(parsed.Fog.Mode == (fog is "On" or "true" ? ShaderFogMode.On : ShaderFogMode.Off));
}
var minimal = ShaderAsset.Parse("Surface = Lit");
Check(minimal.Version == 1 && minimal.Fog.Mode == ShaderFogMode.On && minimal.Outputs.Count == 0);
var culture = CultureInfo.CurrentCulture;
try
{
    CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
    var saved = asset.ToSource();
    var loaded = ShaderAsset.Parse(saved);
    Check(saved.Contains("1.25") && saved == loaded.ToSource());
    Check(loaded.Parameters.All(p => p.Value == asset.Parameters[p.Key]));
    Check(loaded.Outputs.All(p => p.Value == asset.Outputs[p.Key]));
    Check(ShaderAsset.Parse("\uFEFF" + source.Replace("\n", "\r\n")).ToSource() == saved);
}
finally { CultureInfo.CurrentCulture = culture; }
Bad("", "Surface");
Bad("Surface = Other", "(1,1)");
Bad("Version = 2\nSurface = Lit", "version");
Bad("Surface = Lit\nSurface = Unlit", "Duplicate");
Bad("Surface = Lit\nOther = 1", "Unknown header");
Bad("Surface = Lit\nParameters\n Value: Float", "default");
Bad("Surface = Lit\nParameters\n Value: Float = NaN", "finite");
Bad("Surface = Lit\nParameters\n Value: Float = Infinity", "finite");
Bad("Surface = Lit\nParameters\n Value: Int = 2.5", "(3,1)");
Bad("Surface = Lit\nParameters\n Value: Bool = 1", "true or false");
Bad("Surface = Lit\nParameters\n Value: Vector2 = Vector2(1,2,3)", "component");
Bad("Surface = Lit\nParameters\n Value: Float = 1\n Value: Float = 2", "Duplicate");
Bad("Surface = Lit\nParameters\n Time: Float = 1", "reserved");
Bad("Surface = Lit\nParameters\n Invalid-Name: Float = 1", "name");
Bad("Surface = Lit\nParameters\n Value: Whatever = 1", "Unknown");
Bad("Surface = Lit\nParameters\n MainTexture: Texture = ../outside", "relative");
Bad("Surface = Lit\nParameters\n MainTexture: Texture = C:/outside", "relative");
Bad("Surface = Lit\nFog = Missing", "(2,1)");
Bad("Surface = Lit\nFog = Flag\nParameters\n Flag: Float = 1", "Bool");
Bad("Surface = Lit\nOutputs\n Other = 1", "Unknown");
Bad("Surface = Lit\nOutputs\n Emission =", "Expected");
Bad("Surface = Lit\nOutputs\n Emission = 0\n Emission = 1", "Duplicate");
Bad("Surface = Lit\nOutputs\nParameters", "Sections");
Bad("Surface = Lit\nParameters\nParameters", "Sections");
ShaderExpression Expression(string text, ShaderAssetOutput output = ShaderAssetOutput.Emission) =>
    ShaderAsset.Parse($"Surface = Lit\nOutputs\n    {output} = {text}", "Typed.shader").ParseExpressions()[output];
void ExpressionBad(string text, string expected, ShaderAssetOutput output = ShaderAssetOutput.Emission)
{
    try { Expression(text, output); throw new Exception("Invalid expression accepted: " + text); }
    catch (ShaderAssetException error)
    {
        Check(error.Location.Source == "Typed.shader" && error.Location.Line == 3 && error.Location.Column > 1 && error.Message.Contains(expected));
    }
}
Check(asset.ParseExpressions()[ShaderAssetOutput.Emission].Type == ShaderAssetParameterType.Vector3);
Check(Expression("Vector3(1 + 2 * 3)") is ShaderCallExpression call &&
    call.Arguments[0] is ShaderBinaryExpression { Operator: "+", Right: ShaderBinaryExpression { Operator: "*" } });
Check(Expression("Vector3((1 + 2) * 3)") is ShaderCallExpression grouped &&
    grouped.Arguments[0] is ShaderBinaryExpression { Operator: "*", Left: ShaderBinaryExpression { Operator: "+" } });
Check(Expression("Vector3(8 / 2 / 2)") is ShaderCallExpression divided &&
    divided.Arguments[0] is ShaderBinaryExpression { Operator: "/", Left: ShaderBinaryExpression { Operator: "/" } });
foreach (var expression in new[]
{
    "Vector3(1, 2, -3)", "Vector3(Vector2(1), 0)", "RGB(Color(1, .5, 0))", "RGB(Color(Vector3(1), 1))",
    "RGB(Color(1))", "Normalize(Vector3(1, 2, 3))", "Vector3(Dot(UV, Vector2(1)))",
    "Vector3(Sin(Time) + Cos(UnscaledTime))", "Vector3(Fresnel(WorldNormal, ViewDirection, 3))",
    "Lerp(Vector3(0), Vector3(1), .5)", "Clamp(Vector3(1), 0, 1)", "Clamp(Vector3(1), Vector3(0), Vector3(1))",
    "-Vector3(1) + 2", "2 - Vector3(1)", "Vector3(1) / 2", "Vector3(1) * Vector3(2)",
    "Vector3(.5e+1, 1e-2, 1.)", "CameraPosition + WorldPosition + Normal", "Vector3(-2147483648)",
    "RGB(Color(1) * 2 + Color(0))"
}) Check(Expression(expression).Type == ShaderAssetParameterType.Vector3);
Check(Expression("Lerp(0, 1, .5)", ShaderAssetOutput.Alpha).Type == ShaderAssetParameterType.Float);
Check(Expression("Vector3(1)", ShaderAssetOutput.BaseColor).Type == ShaderAssetParameterType.Vector3);
Check(Expression("Color(1)", ShaderAssetOutput.BaseColor).Type == ShaderAssetParameterType.Color);
Check(Expression("LocalPosition + Vector3(Sin(Time), 0, 0)", ShaderAssetOutput.VertexPosition).Type == ShaderAssetParameterType.Vector3);
foreach (var data in new[] { "LocalNormal", "WorldNormal", "CameraPosition", "CameraForward", "CameraRight", "CameraUp" })
{
    Check(Expression(data).Type == ShaderAssetParameterType.Vector3);
    Check(Expression("LocalPosition + " + data, ShaderAssetOutput.VertexPosition).Type == ShaderAssetParameterType.Vector3);
    Bad("Surface = Lit\nParameters\n " + data + ": Vector3 = Vector3(0,0,0)", "reserved");
}
foreach (var (expression, message) in new[]
{
    ("Unknown", "Unknown name"), ("RGB(Color(1)) + Missing", "Unknown name"),
    ("UnknownFunction(1)", "Unknown function"), ("rgb(Color(1))", "Unknown function"),
    ("Sample(1, UV)", "does not accept"), ("Dot(Vector3(1), UV)", "does not accept"),
    ("RGB(Vector3(1))", "does not accept"), ("Fresnel(WorldNormal, ViewDirection)", "does not accept"),
    ("Normalize(1)", "does not accept"), ("Vector3(true)", "does not accept"),
    ("Lerp(Vector3(1), Vector2(1), 1)", "does not accept"), ("Sin(true)", "does not accept"),
    ("Clamp(Vector3(1), Vector2(0), Vector2(1))", "does not accept"),
    ("Vector3(1) + Color(1)", "cannot combine"), ("Vector2(1) * Vector3(1)", "cannot combine"),
    ("Vector3(1) * true", "cannot combine"), ("-false", "does not accept"),
    ("Color(1)", "cannot accept"), ("true", "cannot accept"),
    ("Vector3(1) % 2", "Unsupported"), ("Vector3(1).w", "has no component"),
    ("Vector3(1);", "Unsupported"), ("Vector3(1", "Expected"), ("Vector3(1,)", "Expected"),
    ("Vector3(1) Vector3(2)", "Unexpected"), ("Vector3(1e+)", "exponent"),
    ("Vector3(1e100)", "finite"), ("Vector3(2147483648)", "Int32"),
    ("Vector3(" + new string('(', 150) + "1" + new string(')', 150) + ")", "nesting")
}) ExpressionBad(expression, message);
ExpressionBad("ViewDirection", "only", ShaderAssetOutput.VertexPosition);
ExpressionBad("Vector3(ScreenUV, 0)", "only", ShaderAssetOutput.VertexPosition);
ExpressionBad("RGB(Sample(MainTexture, UV))", "Unknown name", ShaderAssetOutput.VertexPosition);
ExpressionBad("Vector3(1)", "cannot accept", ShaderAssetOutput.Alpha);
// Exact source locations survive indentation, CRLF, blank lines, comments and continuations.
const string locationText = "Surface = Lit\r\nOutputs\r\n    Emission = Vector3(1)\r\n\r\n    // comment\r\n        * Missing\r\n";
try { ShaderAsset.Parse(locationText, "Location.shader"); throw new Exception("Unknown name accepted"); }
catch (ShaderAssetException error) { Check(error.Location == new ShaderSourceLocation("Location.shader", 6, 11)); }
try { ShaderAsset.Parse("Surface = Lit\nOutputs\n    Alpha = RGB(Color(1))", "Location.shader"); throw new Exception("Bad output accepted"); }
catch (ShaderAssetException error) { Check(error.Location == new ShaderSourceLocation("Location.shader", 3, 13)); }
var vertexTexture = "Surface = Lit\nParameters\n MainTexture: Texture\nOutputs\n VertexPosition = RGB(Sample(MainTexture, UV))";
try { ShaderAsset.Parse(vertexTexture); throw new Exception("Vertex sampling accepted"); }
catch (ShaderAssetException error) { Check(error.Message.Contains("Sample is available only")); }
const string incomplete = "Surface = Lit\nOutputs\n    Emission = Vector3(1";
try { ShaderAsset.Parse(incomplete, "End.shader"); throw new Exception("Missing parenthesis accepted"); }
catch (ShaderAssetException error) { Check(error.Location == new ShaderSourceLocation("End.shader", 3, incomplete.Split('\n')[2].Length + 1)); }
ExpressionBad("SceneColor", "Unknown name");
ExpressionBad("SceneDepth", "Unknown name");
Check(Expression("1 + 0.5", ShaderAssetOutput.Alpha).Type == ShaderAssetParameterType.Float);
var programmatic = new ShaderAsset { Outputs = new() { [ShaderAssetOutput.Emission] = "Missing" } };
try { programmatic.Validate(); throw new Exception("Programmatic validation skipped"); }
catch (ShaderAssetException error) { Check(error.Location.Line == 1 && error.Location.Column == 1); }
// A changed expression must not reuse stale source positions from the parsed text.
var changed = ShaderAsset.Parse("Surface = Lit\nOutputs\n Emission = Vector3(0)");
changed.Outputs[ShaderAssetOutput.Emission] = "Vector3(0)\n+ Missing";
try { changed.Validate(); throw new Exception("Changed expression accepted"); }
catch (ShaderAssetException error) { Check(error.Location.Line == 2 && error.Location.Column == 3); }
// User functions: forward calls, strict types, immutable values, stage propagation and diagnostics.
const string functionSource = """
Surface = Lit
Parameters
 Strength: Float = 2
Functions
 GetGlow(normal: Vector3, view: Vector3): Vector3
 {
     edge: Float = Fresnel(normal, view, 3)
     intensity: Float = Double(edge) * Strength
     glow: Vector3 = Vector3(intensity)
     return glow
 }
 Double(value: Float): Float
 {
     return value * 2
 }
Outputs
 Emission = GetGlow(WorldNormal, ViewDirection)
""";
var functionAsset = ShaderAsset.Parse(functionSource, "Functions.shader");
Check(functionAsset.Functions.Count == 2);
Check(functionAsset.ParseExpressions()[ShaderAssetOutput.Emission] is ShaderUserCallExpression { Function: "GetGlow" });
var serializedFunctions = functionAsset.ToSource();
Check(ShaderAsset.Parse(serializedFunctions).Functions.Count == 2);
Check(ShaderAsset.Parse(serializedFunctions).ToSource() == serializedFunctions);
void FunctionBad(string definitions, string expected, string output = "Emission = Vector3(0)")
{
    try { ShaderAsset.Parse("Surface = Lit\nFunctions\n" + definitions + "\nOutputs\n " + output, "BadFunction.shader"); throw new Exception("Invalid function accepted: " + definitions); }
    catch (ShaderAssetException error) { Check(error.Message.Contains(expected)); Check(error.Location.Line > 0 && error.Location.Column > 0); }
}
FunctionBad("A(): Float\n{\n return A()\n}", "Recursive");
FunctionBad("A(): Float\n{\n return B()\n}\nB(): Float\n{\n return A()\n}", "A -> B -> A");
FunctionBad("A(): Float\n{\n value: Float = 1.0\n value: Float = 2.0\n return value\n}", "Duplicate");
FunctionBad("A(): Float\n{\n value: Float = value\n return value\n}", "Unknown name");
FunctionBad("A(): Float\n{\n return later\n later: Float = 1.0\n}", "Unknown name");
FunctionBad("A(): Float\n{\n value: Float = 1.0\n value = 2.0\n return value\n}", "Unexpected");
FunctionBad("A(): Float\n{\n return 1.0\n value: Float = 2.0\n}", "after return");
FunctionBad("A(): Float\n{\n value: Float = 1.0\n}", "needs a return");
FunctionBad("A(): Float\n{\n return Vector3(1)\n}", "expected Float");
FunctionBad("A(): Float\n{\n value: Float = Vector3(1)\n return value\n}", "needs Float");
FunctionBad("A(value: Float): Float\n{\n return value\n}", "does not accept", "Alpha = A(true)");
FunctionBad("A(value: Float, value: Float): Float\n{\n return value\n}", "Duplicate argument");
FunctionBad("Sin(): Float\n{\n return 1.0\n}", "already used");
FunctionBad("A(Time: Float): Float\n{\n return Time\n}", "reserved");
FunctionBad("A(): Float\n{\n Time: Float = 1.0\n return Time\n}", "reserved");
FunctionBad("A(): Missing\n{\n return 1.0\n}", "Invalid function type");
FunctionBad("A(): Texture\n{\n return 1.0\n}", "Texture");
FunctionBad("A(): Float\n{\n return Unknown()\n}", "Unknown function");
FunctionBad("A(): Float\n{\n return\n}", "Expected a value");
FunctionBad("A(): Float\n{\n return 1.0\n}\nA(): Float\n{\n return 2.0\n}", "Duplicate function");
FunctionBad("A(): Float\n{\n return 1.0", "Missing closing");
const string pixelFunction = "A(): Vector3\n{\n return B()\n}\nB(): Vector3\n{\n return Vector3(ScreenUV, 0)\n}";
FunctionBad(pixelFunction, "only in pixel", "VertexPosition = A()");
FunctionBad("A(): Vector3\n{\n return ViewDirection\n}", "only in pixel", "VertexPosition = A()");
var stageSafe = ShaderAsset.Parse("Surface = Lit\nFunctions\nA(): Vector3\n{\n wave: Float = Sin(Time)\n return LocalPosition + Vector3(wave, 0, 0)\n}\nOutputs\n VertexPosition = A()\n Emission = A()");
Check(stageSafe.ParseExpressions().Count == 2);
var sampledFunction = ShaderAsset.Parse("Surface = Unlit\nParameters\n Tex: Texture\nFunctions\nRead(tex: Texture, uv: Vector2): Color\n{\n return Sample(tex, uv)\n}\nOutputs\n BaseColor = Read(Tex, UV)");
Check(sampledFunction.ParseExpressions()[ShaderAssetOutput.BaseColor].Type == ShaderAssetParameterType.Color);
try { ShaderAsset.Parse("Surface = Lit\nFunctions\nA(): Float\n{\n x: Float = Missing\n return x\n}", "Location.shader"); throw new Exception("Unknown function local accepted"); }
catch (ShaderAssetException error) { Check(error.Location == new ShaderSourceLocation("Location.shader", 5, 13)); }
var editedFunctions = ShaderAsset.Parse(functionSource);
editedFunctions.Functions["Double"] = "Double(value: Float): Float\n{\n return Missing\n}";
try { editedFunctions.Validate(); throw new Exception("Stale function body reused"); }
catch (ShaderAssetException error) { Check(error.Location.Line == 3 && error.Location.Column == 9); }
// Single component access keeps a scalar Float type and preserves stage requirements.
foreach (var (componentType, names) in ShaderBuiltinCatalog.Components)
foreach (var member in names)
{
    var constructor = componentType == ShaderAssetParameterType.Color ? "Color(.2,.3,.4,.5)" :
        componentType == ShaderAssetParameterType.Vector2 ? "Vector2(.2,.3)" : "Vector3(.2,.3,.4)";
    Check(Expression(constructor + "." + member, ShaderAssetOutput.Alpha) is ShaderComponentExpression { Type: ShaderAssetParameterType.Float });
}
Check(Expression("UV.x + UV.y * 2", ShaderAssetOutput.Alpha).Type == ShaderAssetParameterType.Float);
Check(Expression("-Vector3(1).x", ShaderAssetOutput.Alpha) is ShaderUnaryExpression { Operand: ShaderComponentExpression });
Check(Expression("(Vector3(1) + Vector3(2)).z", ShaderAssetOutput.Alpha) is ShaderComponentExpression { Operand: ShaderBinaryExpression });
Check(Expression("1e-2 + .5 + Vector2(1).y", ShaderAssetOutput.Alpha).Type == ShaderAssetParameterType.Float);
foreach (var invalidMember in new[] { "UV.z", "UV.r", "Vector3(1).a", "Color(1).x",
    "Color(1).rgba", "UV.xy", "Vector3(1).X", "(1).x", "(1.0).x", "true.x", "UV.x.y" })
    ExpressionBad(invalidMember, "has no component", ShaderAssetOutput.Alpha);
ExpressionBad("UV.", "Expected a component", ShaderAssetOutput.Alpha);
ExpressionBad("ViewDirection.x", "only", ShaderAssetOutput.VertexPosition);
FunctionBad("A(): Float\n{\n return ScreenUV.x\n}", "only in pixel", "VertexPosition = Vector3(A())");
var memberFunction = ShaderAsset.Parse("""
Surface = Unlit
Parameters
 Tint: Color = Color(.2,.3,.4,.5)
Functions
 Read(value: Color): Vector3
 {
     red: Float = value.r
     green: Float = Tint.g
     return Vector3(red, green, value.b)
 }
Outputs
 BaseColor = Read(Tint)
 Alpha = Tint.a
 VertexPosition = LocalPosition + Vector3(UV.x * 0, 0, 0)
""");
Check(memberFunction.ParseExpressions().Count == 3);
Check(ShaderAsset.Parse(memberFunction.ToSource()).Outputs[ShaderAssetOutput.Alpha] == "Tint.a");
try { ShaderAsset.Parse("Surface = Lit\nOutputs\n Alpha = UV.z", "Member.shader"); throw new Exception("Invalid component accepted"); }
catch (ShaderAssetException error) { Check(error.Location == new ShaderSourceLocation("Member.shader", 3, 13)); }
// Every reference referenceAsset is standalone ShaderAsset source, with an accurate stage label.
foreach (var entry in ShaderBuiltinCatalog.Data.Values)
{
    Check(entry.Example.Stage is ShaderStage.Vertex or ShaderStage.Pixel);
    Check(entry.Stages.HasFlag(entry.Example.Stage));
    var referenceAsset = ShaderAsset.Parse(entry.Example.Source, entry.Name + ".reference.shader");
    Check(referenceAsset.ParseExpressions().Count > 0);
    Check(entry.Example.Source.Contains(entry.Name, StringComparison.Ordinal));
    Check((entry.Example.Stage == ShaderStage.Vertex) == referenceAsset.Outputs.ContainsKey(ShaderAssetOutput.VertexPosition));
}
foreach (var entry in ShaderBuiltinCatalog.Functions.Values)
{
    Check(entry.Example.Stage is ShaderStage.Vertex or ShaderStage.Pixel);
    Check(entry.Stages.HasFlag(entry.Example.Stage));
    var referenceAsset = ShaderAsset.Parse(entry.Example.Source, entry.Name + ".reference.shader");
    Check(referenceAsset.ParseExpressions().Count > 0);
    Check(entry.Example.Source.Contains(entry.Name + "(", StringComparison.Ordinal));
    Check((entry.Example.Stage == ShaderStage.Vertex) == referenceAsset.Outputs.ContainsKey(ShaderAssetOutput.VertexPosition));
}
Check(ShaderBuiltinCatalog.Functions["Fresnel"].Example.Stage == ShaderStage.Pixel);
Check(!string.IsNullOrWhiteSpace(ShaderBuiltinCatalog.Functions["Fresnel"].Example.Description));
// Catalog metadata and every concrete overload must remain usable by the expression parser.
Check(ShaderBuiltinCatalog.Data.Count == 15);
Check(ShaderBuiltinCatalog.Functions.Count == 12);
Check(ShaderBuiltinCatalog.Functions["Sample"].Stages == ShaderStage.Pixel);
Check(ShaderBuiltinCatalog.Data["ScreenUV"].Stages == ShaderStage.Pixel);
Check(ShaderBuiltinCatalog.Data["ViewDirection"].Stages == ShaderStage.Pixel);
Check(ShaderBuiltinCatalog.Functions["Fresnel"].Signatures.Count == 2);
Check(ShaderBuiltinCatalog.Functions["Clamp"].Signatures.Any(s =>
    s.Parameters.SequenceEqual(new[] { ShaderAssetParameterType.Int, ShaderAssetParameterType.Float, ShaderAssetParameterType.Int }) &&
    s.ReturnType == ShaderAssetParameterType.Float));
foreach (var entry in ShaderBuiltinCatalog.Data.Values)
{
    Check(!string.IsNullOrWhiteSpace(entry.Description));
    var expression = entry.Type switch
    {
        ShaderAssetParameterType.Vector3 => entry.Name,
        ShaderAssetParameterType.Vector2 => $"Vector3({entry.Name}, 0)",
        _ => $"Vector3({entry.Name})"
    };
    Check(Expression(expression).Type == ShaderAssetParameterType.Vector3);
    if (entry.Stages.HasFlag(ShaderStage.Vertex))
        Check(Expression(expression, ShaderAssetOutput.VertexPosition).Type == ShaderAssetParameterType.Vector3);
    else
        ExpressionBad(expression, "only", ShaderAssetOutput.VertexPosition);
    Bad($"Surface = Lit\nParameters\n {entry.Name}: Float", "reserved");
}
foreach (var entry in ShaderBuiltinCatalog.Functions.Values)
{
    Check(!string.IsNullOrWhiteSpace(entry.Description) && entry.Signatures.Count > 0);
    Check(entry.Signatures.Select(s => string.Join(",", s.Parameters)).Distinct().Count() == entry.Signatures.Count);
    foreach (var signature in entry.Signatures)
    {
        var parameters = string.Join("\n", signature.Parameters.Select((type, i) => $" p{i}: {type}" + (type switch { ShaderAssetParameterType.Texture => "", ShaderAssetParameterType.Bool => " = false", ShaderAssetParameterType.Vector2 => " = Vector2(0, 0)", ShaderAssetParameterType.Vector3 => " = Vector3(0, 0, 0)", ShaderAssetParameterType.Color => " = White", _ => " = 0" })));
        var catalogCall = $"{entry.Name}({string.Join(", ", signature.Parameters.Select((_, i) => $"p{i}"))})";
        var output = signature.ReturnType == ShaderAssetParameterType.Color ? "BaseColor" :
            signature.ReturnType is ShaderAssetParameterType.Vector3 or ShaderAssetParameterType.Vector2 ? "Emission" : "Alpha";
        var expression = signature.ReturnType == ShaderAssetParameterType.Vector2 ? $"Vector3({catalogCall}, 0)" : catalogCall;
        var parsed = ShaderAsset.Parse($"Surface = Lit\nParameters\n{parameters}\nOutputs\n {output} = {expression}");
        Check(parsed.ParseExpressions().Count == 1);
        if (entry.Stages.HasFlag(ShaderStage.Vertex))
        {
            var vertexExpression = signature.ReturnType switch
            {
                ShaderAssetParameterType.Color => $"RGB({catalogCall})",
                ShaderAssetParameterType.Vector3 => catalogCall,
                ShaderAssetParameterType.Vector2 => $"Vector3({catalogCall}, 0)",
                _ => $"Vector3({catalogCall})"
            };
            Check(ShaderAsset.Parse($"Surface = Lit\nParameters\n{parameters}\nOutputs\n VertexPosition = {vertexExpression}")
                .ParseExpressions()[ShaderAssetOutput.VertexPosition].Type == ShaderAssetParameterType.Vector3);
        }
    }
}
// Shared libraries: recursive discovery, immutable snapshots, source diagnostics and isolated scopes.
var libraryDirectory = Path.Combine(Path.GetTempPath(), "Shader libraries " + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(Path.Combine(libraryDirectory, "Nested"));
try
{
    var commonPath = Path.Combine(libraryDirectory, "Surface.shaderfunctions");
    var nestedPath = Path.Combine(libraryDirectory, "Nested", "Math.shaderfunctions");
    File.WriteAllText(commonPath, "Functions\n SharedValue(value: Float): Float\n {\n return SharedTwice(value)\n }\n UnusedShared(): Float\n {\n return 0.0\n }\n");
    File.WriteAllText(nestedPath, "Functions\n SharedTwice(value: Float): Float\n {\n return value * 2\n }\n");
    var libraries = ShaderFunctionLibraries.LoadDirectory(libraryDirectory);
    Check(libraries.FunctionNames.Count == 3);
    const string sharedShader = "Surface = Unlit\nOutputs\n Emission = Vector3(SharedValue(0.25))";
    var sharedAsset = ShaderAsset.Parse(sharedShader, "Shared.shader", libraries);
    Check(sharedAsset.ParseExpressions()[ShaderAssetOutput.Emission].Type == ShaderAssetParameterType.Vector3);
    var sharedText = sharedAsset.ToSource();
    Check(!sharedText.Contains("SharedValue(value:") && !sharedText.Contains("SharedTwice(value:"));
    Check(ShaderAsset.Parse(sharedText, libraries: libraries).Outputs.Count == 1);
    var savedPath = Path.Combine(libraryDirectory, "Shared.shader");
    sharedAsset.Write(savedPath);
    Check(ShaderAsset.Read(savedPath, libraries).Outputs.Count == 1);

    void SharedBad(string shader, string message, string? source = null, int? line = null, int? column = null)
    {
        try { ShaderAsset.Parse(shader, "Shared.shader", ShaderFunctionLibraries.LoadDirectory(libraryDirectory)); throw new Exception("Invalid shared function accepted"); }
        catch (ShaderAssetException error)
        {
            Check(error.Message.Contains(message, StringComparison.Ordinal));
            if (source != null) Check(error.Location.Source == source);
            if (line != null) Check(error.Location.Line == line);
            if (column != null) Check(error.Location.Column == column);
        }
    }

    File.WriteAllText(nestedPath, "Functions\n SharedTwice(value: Float): Float\n {\n return Missing\n }\n");
    Check(ShaderAsset.Parse(sharedShader, libraries: libraries).Outputs.Count == 1); // Old snapshot remains usable.
    SharedBad(sharedShader, "Unknown name", nestedPath, 4, 9);
    File.WriteAllText(nestedPath, "Functions\r\n SharedTwice(value: Float): Float\r\n {\r\n return value * 3\r\n }\r\n");
    SharedBad("Surface = Unlit\nOutputs\n Alpha = SharedValue(true)", "does not accept", "Shared.shader", 3);
    SharedBad("Surface = Unlit\nFunctions\n SharedValue(): Float\n {\n return 1.0\n }\nOutputs\n Alpha = SharedValue()", "Duplicate function");
    File.WriteAllText(nestedPath, "Functions\n SharedTwice(value: Float): Float\n {\n return ScreenUV.x\n }\n");
    SharedBad("Surface = Unlit\nOutputs\n VertexPosition = Vector3(SharedValue(0.5))", "only in pixel", "Shared.shader", 3);
    File.WriteAllText(nestedPath, "Functions\n SharedTwice(value: Float): Float\n {\n return SharedValue(value)\n }\n");
    SharedBad(sharedShader, "Recursive", commonPath, 4);
    File.WriteAllText(nestedPath, "Functions\n SharedTwice(value: Float): Float\n {\n return Strength\n }\n");
    SharedBad("Surface = Unlit\nParameters\n Strength: Float = 1\nOutputs\n Alpha = SharedValue(0.5)", "Unknown name", nestedPath, 4);
    File.WriteAllText(nestedPath, "Functions\n SharedTwice(Strength: Float): Float\n {\n return Strength * 2\n }\n");
    Check(ShaderAsset.Parse("Surface = Unlit\nParameters\n Strength: Float = 1\nOutputs\n Alpha = SharedValue(Strength)",
        libraries: ShaderFunctionLibraries.LoadDirectory(libraryDirectory)).Outputs.Count == 1);
    File.WriteAllText(nestedPath, "Functions\n SharedTwice(value: Float): Float\n {\n return LocalOnly()\n }\n");
    SharedBad("Surface = Unlit\nFunctions\n LocalOnly(): Float\n {\n return 1.0\n }\nOutputs\n Alpha = SharedValue(0.5)",
        "cannot call shader-local", nestedPath, 4);

    File.WriteAllText(nestedPath, "Functions\n SharedValue(): Float\n {\n return 1.0\n }\n");
    try { ShaderFunctionLibraries.LoadDirectory(libraryDirectory); throw new Exception("Duplicate shared name accepted"); }
    catch (ShaderAssetException error) { Check(error.Message.Contains("Duplicate")); Check(error.Message.Contains(commonPath)); Check(error.Message.Contains(nestedPath)); }
    File.WriteAllText(nestedPath, "Functions\n Sin(value: Float): Float\n {\n return value\n }\n");
    try { ShaderFunctionLibraries.LoadDirectory(libraryDirectory); throw new Exception("Builtin override accepted"); }
    catch (ShaderAssetException error) { Check(error.Message.Contains("built-in")); Check(error.Location.Source == nestedPath); }
    File.WriteAllText(nestedPath, "Surface = Lit\nFunctions\n");
    try { ShaderFunctionLibraries.LoadDirectory(libraryDirectory); throw new Exception("Library header accepted"); }
    catch (ShaderAssetException error) { Check(error.Message.Contains("only a Functions")); Check(error.Location.Source == nestedPath); }
    File.WriteAllText(nestedPath, "Functions\nParameters\n Strength: Float = 1\n");
    try { ShaderFunctionLibraries.LoadDirectory(libraryDirectory); throw new Exception("Library parameter section accepted"); }
    catch (ShaderAssetException error) { Check(error.Message.Contains("Only Functions")); Check(error.Location.Line == 2); }
    Check(ShaderFunctionLibraries.LoadDirectory(Path.Combine(libraryDirectory, "Missing")).FunctionNames.Count == 0);
}
finally { Directory.Delete(libraryDirectory, recursive: true); }
var directory = Path.Combine(Path.GetTempPath(), "Shader asset checks " + Guid.NewGuid());
Directory.CreateDirectory(directory);
try
{
    var path = Path.Combine(directory, "Example.shader");
    asset.Write(path);
    Check(ShaderAsset.Read(path).ToSource() == asset.ToSource());
    var original = File.ReadAllText(path);
    var invalid = new ShaderAsset { Parameters = new() { ["Bad"] = new(ShaderAssetParameterType.Float, float.NaN) } };
    try { invalid.Write(path); throw new Exception("Invalid write succeeded"); }
    catch (InvalidDataException) { Check(File.ReadAllText(path) == original); }
    try { new ShaderAsset { Outputs = new() { [ShaderAssetOutput.Emission] = "Unknown" } }.Write(path); throw new Exception("Bad expression saved"); }
    catch (ShaderAssetException) { Check(File.ReadAllText(path) == original); }
    Check(Directory.GetFiles(directory).Length == 1);
}
finally
{
    File.Delete(Path.Combine(directory, "Example.shader"));
    Directory.Delete(directory);
}
Console.WriteLine($"PASS: {count} ShaderAsset checks: typed defaults, outputs, fog, diagnostics, culture and safe file roundtrip. Typed AST, operators, functions, output types and exact source locations; no GPU or GLSL generation.");
