using System.Globalization;
using T = ProjectShockGL.Core.ShaderAssetParameterType;

namespace ProjectShockGL.Core;

internal sealed class ShaderExpressionParser
{
    private readonly string _text;
    
    private readonly ShaderAsset _asset;
    
    private readonly ShaderAssetOutput _output;
    private readonly Func<int, ShaderSourceLocation> _location;
    
    private readonly ShaderFunctionCompiler? _functions;
    private readonly bool _allowParameters;
    private readonly IReadOnlyDictionary<string, T>? _scope;
    
    private int _position;
    private int _depth;
    
    private Token _token;
    
    private readonly record struct Token(string Text, int Offset, int Kind);
    

    internal ShaderExpressionParser(string text, ShaderAsset asset, ShaderAssetOutput output,
        Func<int, ShaderSourceLocation> location, ShaderFunctionCompiler? functions = null, IReadOnlyDictionary<string, T>? scope = null, bool allowParameters = true)
    {
        _functions = functions; _scope = scope; _allowParameters = allowParameters;
        _text = text; 
        _asset = asset; 
        
        _output = output; 
        _location = location; 
        
        Next();
    }

    internal ShaderExpression Parse()
    {
        var expression = Binary(0);

        if (_token.Kind != 0)
        {
            Fail(_token.Offset, $"Unexpected token '{_token.Text}'.");
        }
        
        var valid = _output switch
        {
            ShaderAssetOutput.BaseColor => expression.Type is T.Color or T.Vector3,
            ShaderAssetOutput.Emission or ShaderAssetOutput.VertexPosition => expression.Type == T.Vector3,
            ShaderAssetOutput.Alpha => Scalar(expression.Type),
            _ => false
        };
        
        if (!valid) 
        {
            Fail(0, $"Output {_output} cannot accept {expression.Type}. Expected " +
            (_output == ShaderAssetOutput.BaseColor ? "Color or Vector3." : _output == ShaderAssetOutput.Alpha ? "Float or Int." : "Vector3."));
        }
        
        return expression;
    }

    internal ShaderExpression ParseValue()
    {
        var expression = Binary(0);
        if (_token.Kind != 0) Fail(_token.Offset, $"Unexpected token '{_token.Text}'.");
        return expression;
    }
    private ShaderExpression Binary(int minimum)
    {
        if (++_depth > 128)
        {
            Fail(_token.Offset, "Expression nesting is too deep (maximum 128).");
        }

        try
        {
            var left = Unary();

            while (_token.Text is "+" or "-" or "*" or "/")
            {
                var op = _token;

                var precedence = op.Text is "*" or "/" ? 2 : 1;

                if (precedence < minimum)
                {
                    break;
                }

                Next();

                var right = Binary(precedence + 1);
                var type = Arithmetic(left.Type, right.Type, op.Offset);

                left = new ShaderBinaryExpression(op.Text, left, right, type, _location(op.Offset));
            }

            return left;
        }

        finally
        {
            _depth--;
        }
    }

    private ShaderExpression Unary()
    {
        if (_token.Text is "+" or "-")
        {
            var op = _token; Next();
            
            if (op.Text == "-" && _token.Kind == 2 && _token.Text == "2147483648")
            {
                Next();
                
                return new ShaderLiteralExpression(int.MinValue, T.Int, _location(op.Offset));
            }
            
            // Count unary chains in the same recursion budget as parentheses and function calls.
            if (++_depth > 128)
            {
                Fail(op.Offset, "Expression nesting is too deep (maximum 128).");
            }
            
            ShaderExpression operand;

            try
            {
                operand = Unary();
            }
            finally
            {
                _depth--;
            }

            if (!Numeric(operand.Type))
            {
                Fail(op.Offset, $"Unary {op.Text} does not accept {operand.Type}.");
            }
            
            return new ShaderUnaryExpression(op.Text, operand, operand.Type, _location(op.Offset));
        }
        
        var expression = Primary();
        while (_token.Text == ".")
        {
            Next();
            var member = _token;
            if (member.Kind != 1)
                Fail(member.Offset, "Expected a component name after '.'.");
            if (!ShaderBuiltinCatalog.Components.TryGetValue(expression.Type, out var components) ||
                !components.Contains(member.Text, StringComparer.Ordinal))
                Fail(member.Offset, $"Type {expression.Type} has no component '{member.Text}'.");
            expression = new ShaderComponentExpression(expression, member.Text, _location(member.Offset));
            Next();
        }
        return expression;
    }

    private ShaderExpression Primary()
    {
        var token = _token;
        
        if (token.Text == "(")
        {
            Next(); var inner = Binary(0); Expect(")"); return inner;
        }
        
        if (token.Kind == 2)
        {
            Next();
            
            if (!token.Text.Contains('.') && !token.Text.Contains('e', StringComparison.OrdinalIgnoreCase))
            {
                if (!int.TryParse(token.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var integer))
                {
                    Fail(token.Offset, "Integer literal is outside Int32 range.");
                }
                
                return new ShaderLiteralExpression(integer, T.Int, _location(token.Offset));
            }

            if (!float.TryParse(token.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ||
                !float.IsFinite(number))
            {
                Fail(token.Offset, "Expected a finite Float literal.");
            }
            
            return new ShaderLiteralExpression(number, T.Float, _location(token.Offset));
        }

        if (token.Kind != 1)
        {
            Fail(token.Offset, "Expected a value, name or function call.");
        }
        
        Next();
        
        if (_token.Text == "(")
        {
            Next(); var arguments = new List<ShaderExpression>();
            
            if (_token.Text != ")")
            {
                while (true)
                {
                    if (arguments.Count >= 16)
                    {
                        Fail(token.Offset, "Too many function arguments.");
                    }
                    
                    arguments.Add(Binary(0));

                    if (_token.Text != ",")
                    {
                        break;
                    }
                    
                    Next();
                }
            }
            
            Expect(")");
            
            if (_functions?.Contains(token.Text) == true)
            {
                var function = _functions!.Get(token.Text, _location(token.Offset));
                if (!arguments.Select(a => a.Type).SequenceEqual(function.Arguments.Select(a => a.Type)))
                    Fail(token.Offset, $"Function {token.Text} does not accept ({string.Join(", ", arguments.Select(a => a.Type))}).");
                if (_output == ShaderAssetOutput.VertexPosition && !function.Stages.HasFlag(ShaderStage.Vertex))
                    Fail(token.Offset, $"Function {token.Text} is available only in pixel outputs.");
                return new ShaderUserCallExpression(token.Text, arguments.AsReadOnly(), function.ReturnType, _location(token.Offset));
            }
            var type = Call(token, arguments);
            
            return new ShaderCallExpression(token.Text, arguments.AsReadOnly(), type, _location(token.Offset));
        }

        if (token.Text is "true" or "false")
        {
            return new ShaderLiteralExpression(token.Text == "true", T.Bool, _location(token.Offset));
        }

        if (_scope != null && _scope.TryGetValue(token.Text, out var localType))
            return new ShaderLocalExpression(token.Text, localType, _location(token.Offset));

        if (_allowParameters && _asset.Parameters.TryGetValue(token.Text, out var parameter))
        {
            return new ShaderNameExpression(token.Text, true, parameter.Type, _location(token.Offset));
        }
        
        if (ShaderBuiltinCatalog.Data.TryGetValue(token.Text, out var data))
        {
            if (!data.Stages.HasFlag(ShaderStage.Vertex) && _output == ShaderAssetOutput.VertexPosition)
            {
                Fail(token.Offset, $"{token.Text} is available only in pixel outputs, not VertexPosition.");
            }
            
            return new ShaderNameExpression(token.Text, false, data.Type, _location(token.Offset));
        }
        
        Fail(token.Offset, $"Unknown name '{token.Text}'.");
        
        throw new InvalidOperationException();
    }

    private T Call(Token function, List<ShaderExpression> args)
    {
        var types = args.Select(a => a.Type).ToArray();
        if (!ShaderBuiltinCatalog.Functions.TryGetValue(function.Text, out var definition))
            Fail(function.Offset, $"Unknown function '{function.Text}'.");
        var signature = definition!.Signatures.FirstOrDefault(s => s.Parameters.SequenceEqual(types));
        if (signature == null)
            Fail(function.Offset, $"Function {function.Text} does not accept ({string.Join(", ", types)}).");
        if (_output == ShaderAssetOutput.VertexPosition && !definition.Stages.HasFlag(ShaderStage.Vertex))
            Fail(function.Offset, $"{function.Text} is available only in pixel outputs.");
        return signature!.ReturnType;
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

        if (Scalar(a) && Scalar(b))
        {
            result = a == T.Float || b == T.Float ? T.Float : T.Int; 
            
            return true;
        }
        
        return false;
    }
    
    private T Arithmetic(T a, T b, int offset)
    {
        if (Compatible(a, b, out var result))
        {
            return result;
        }

        if (Scalar(a) && Numeric(b))
        {
            return b;
        }

        if (Numeric(a) && Scalar(b))
        {
            return a;
        }
        
        Fail(offset, $"Arithmetic cannot combine {a} and {b}.");
        
        return default;
    }
    private void Expect(string text)
    {
        if (_token.Text != text)
        {
            Fail(_token.Offset, $"Expected '{text}', found '{_token.Text}'.");
        }
        
        Next();
    }
    private void Fail(int offset, string message)
    {
        throw new ShaderAssetException(_location(offset), message);
    }

    private void Next()
    {
        while (_position < _text.Length && char.IsWhiteSpace(_text[_position]))
        {
            _position++;
        }
        
        var start = _position;

        if (start == _text.Length)
        {
            _token = new("<end>", start, 0); 
            
            return;
        }
        
        var c = _text[_position++];
        
        if (char.IsAsciiLetter(c) || c == '_')
        {
            while (_position < _text.Length && (char.IsAsciiLetterOrDigit(_text[_position]) || _text[_position] == '_'))
            {
                _position++;
            }
            
            _token = new(_text[start.._position], start, 1); 
            
            return;
        }
        
        if (char.IsAsciiDigit(c) || c == '.' && _position < _text.Length && char.IsAsciiDigit(_text[_position]))
        {
            while (_position < _text.Length && char.IsAsciiDigit(_text[_position]))
            {
                _position++;
            }

            if (c != '.' && _position < _text.Length && _text[_position] == '.')
            {
                _position++;

                while (_position < _text.Length && char.IsAsciiDigit(_text[_position]))
                {
                    _position++;
                }
            }
            
            if (_position < _text.Length && _text[_position] is 'e' or 'E')
            {
                _position++;

                if (_position < _text.Length && _text[_position] is '+' or '-')
                {
                    _position++;
                }
                
                var exponent = _position;

                while (_position < _text.Length && char.IsAsciiDigit(_text[_position]))
                {
                    _position++;
                }

                if (exponent == _position)
                {
                    Fail(start, "Expected exponent digits.");
                }
            }
            
            _token = new(_text[start.._position], start, 2);
            {
                return;
            }
        }

        if ("+-*/(),.".Contains(c))
        {
            _token = new(c.ToString(), start, 3); 
            
            return;
        }
        
        Fail(start, $"Unsupported character or operation '{c}'.");
    }
}
