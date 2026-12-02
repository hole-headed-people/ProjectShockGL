namespace ProjectShockGL.Core;

public readonly record struct ShaderSourceLocation(string Source, int Line, int Column);

public sealed class ShaderAssetException : Exception
{
    public ShaderSourceLocation Location { get; }
    public ShaderAssetException(ShaderSourceLocation location, string message)
        : base($"{location.Source}({location.Line},{location.Column}): {message}")
    {
        Location = location;
    }
}

public abstract record ShaderExpression(ShaderAssetParameterType Type, ShaderSourceLocation Location);
public sealed record ShaderLiteralExpression(object Value, ShaderAssetParameterType ValueType, ShaderSourceLocation SourceLocation)
    : ShaderExpression(ValueType, SourceLocation);
public sealed record ShaderNameExpression(string Name, bool IsParameter, ShaderAssetParameterType ValueType, ShaderSourceLocation SourceLocation)
    : ShaderExpression(ValueType, SourceLocation);
public sealed record ShaderUnaryExpression(string Operator, ShaderExpression Operand, ShaderAssetParameterType ValueType, ShaderSourceLocation SourceLocation)
    : ShaderExpression(ValueType, SourceLocation);
public sealed record ShaderBinaryExpression(string Operator, ShaderExpression Left, ShaderExpression Right, ShaderAssetParameterType ValueType, ShaderSourceLocation SourceLocation)
    : ShaderExpression(ValueType, SourceLocation);
public sealed record ShaderCallExpression(string Function, IReadOnlyList<ShaderExpression> Arguments, ShaderAssetParameterType ValueType, ShaderSourceLocation SourceLocation)
    : ShaderExpression(ValueType, SourceLocation);

public sealed record ShaderLocalExpression(string Name, ShaderAssetParameterType ValueType, ShaderSourceLocation SourceLocation)
    : ShaderExpression(ValueType, SourceLocation);
public sealed record ShaderUserCallExpression(string Function, IReadOnlyList<ShaderExpression> Arguments, ShaderAssetParameterType ValueType, ShaderSourceLocation SourceLocation)
    : ShaderExpression(ValueType, SourceLocation);
/// <summary>Single component access; the result is always Float.</summary>
public sealed record ShaderComponentExpression(ShaderExpression Operand, string Component, ShaderSourceLocation SourceLocation)
    : ShaderExpression(ShaderAssetParameterType.Float, SourceLocation);