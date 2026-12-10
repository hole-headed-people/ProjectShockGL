using System.Text.RegularExpressions;
using T = ProjectShockGL.Core.ShaderAssetParameterType;

namespace ProjectShockGL.Core;

internal sealed record ShaderFunctionArgument(string Name, T Type, ShaderSourceLocation Location);
internal sealed record ShaderFunctionValue(string Name, T Type, ShaderExpression Expression);
internal sealed record ShaderFunctionDefinition(string Name, T ReturnType,
    IReadOnlyList<ShaderFunctionArgument> Arguments, IReadOnlyList<ShaderFunctionValue> Values,
    ShaderExpression Result, IReadOnlyList<string> Data, ShaderStage Stages);
internal sealed record ShaderFunctionSource(string Text, int FirstLine, string? SourceName = null);
internal sealed record ShaderParsedProgram(IReadOnlyDictionary<ShaderAssetOutput, ShaderExpression> Outputs,
    IReadOnlyDictionary<string, ShaderFunctionDefinition> Functions);

internal sealed class ShaderFunctionCompiler
{
    private readonly ShaderAsset asset;
    private readonly Dictionary<string, ShaderFunctionLibraries.Entry> _definitions = new(StringComparer.Ordinal);

    internal ShaderFunctionCompiler(ShaderAsset asset)
    {
        this.asset = asset;
        foreach (var (name, text) in asset.Functions)
        {
            var origin = asset.FunctionSources.TryGetValue(name, out var source) && source.Text == text
                ? source : new ShaderFunctionSource(text, 1);
            _definitions.Add(name, new(text, origin with { SourceName = asset.SourceName }));
        }
        foreach (var (name, entry) in asset.FunctionLibraries.Definitions)
        {
            if (_definitions.TryGetValue(name, out var previous))
                throw new ShaderAssetException(new(entry.Source.SourceName!, entry.Source.FirstLine, 1),
                    $"Duplicate function '{name}' in '{previous.Source.SourceName}' and '{entry.Source.SourceName}'.");
            if (asset.Parameters.ContainsKey(name))
                throw new ShaderAssetException(new(entry.Source.SourceName!, entry.Source.FirstLine, 1),
                    $"Library function '{name}' conflicts with a parameter in '{asset.SourceName}'.");
            _definitions.Add(name, entry);
        }
    }

    internal bool Contains(string name) => _definitions.ContainsKey(name);

    private readonly Dictionary<string, ShaderFunctionDefinition> _compiled = new(StringComparer.Ordinal);
    private readonly List<string> _stack = new();
    
    internal IReadOnlyDictionary<string, ShaderFunctionDefinition> Functions => _compiled;

    internal void ValidateAll()
    {
        if (_definitions.Count > 128)
        {
            throw new ShaderAssetException(new(asset.SourceName, 1, 1), "Too many functions (maximum 128).");
        }

        foreach (var name in _definitions.Keys)
        {
            Get(name, new(asset.SourceName, 1, 1));
        }
    }

    internal ShaderFunctionDefinition Get(string name, ShaderSourceLocation callLocation)
    {
        if (_stack.Count > 0 && asset.FunctionLibraries.Definitions.ContainsKey(_stack[^1]) &&
            !asset.FunctionLibraries.Definitions.ContainsKey(name))
            throw new ShaderAssetException(callLocation,
                $"Library function '{_stack[^1]}' cannot call shader-local function '{name}'. Pass its result as an argument instead.");
        if (_stack.Contains(name))
        {
            throw new ShaderAssetException(callLocation, "Recursive function call is not allowed: " +
                                                      string.Join(" -> ", _stack.Append(name)) + ".");
        }

        if (_compiled.TryGetValue(name, out var ready))
        {
            return ready;
        }

        if (_stack.Count >= 64)
        {
            throw new ShaderAssetException(callLocation, "Function call chain is too deep (maximum 64).");
        }

        if (!_definitions.TryGetValue(name, out var entry))
        {
            throw new ShaderAssetException(callLocation, $"Unknown function '{name}'.");
        }
        
        _stack.Add(name);

        try
        {
            return Compile(name, entry!);
        }
        finally
        {
            _stack.RemoveAt(_stack.Count - 1);
        }
    }

    private ShaderFunctionDefinition Compile(string name, ShaderFunctionLibraries.Entry entry)
    {
        var source = entry.Text;
        var sourceName = entry.Source.SourceName ?? asset.SourceName;
        var library = asset.FunctionLibraries.Definitions.ContainsKey(name);
        if (source == null || source.Length > 65536)
        {
            throw new ShaderAssetException(new(sourceName, 1, 1), "Invalid function source (maximum 65536 characters).");
        }
        
        var firstLine = entry.Source.FirstLine;
        
        ShaderSourceLocation Location(int offset)
        {
            var prefix = source[..Math.Min(offset, source.Length)];
            return new(sourceName, firstLine + prefix.Count(c => c == '\n'),
                offset - prefix.LastIndexOf('\n'));
        }

        // Blank whole-line comments without changing offsets used in diagnostics.
        var text = Regex.Replace(source, @"(?m)^[ \t]*(?://|#)[^\r\n]*", m => new string(' ', m.Length));
        var header = Regex.Match(text, @"\A\s*(?<name>[A-Za-z_]\w*)\s*\((?<args>[^()]*)\)\s*:\s*(?<type>[A-Za-z_]\w*)\s*\{");

        if (!header.Success)
        {
            Fail(0, "Expected Name(argument: Type): ReturnType followed by {.");
        }

        if (header.Groups["name"].Value != name)
        {
            Fail(header.Groups["name"].Index, "Function dictionary key must match its declared name.");
        }

        try
        {
            ShaderAssetFormat.ValidateName(name);
        }
        catch (InvalidDataException error)
        {
            Fail(header.Groups["name"].Index, error.Message);
        }

        if (ShaderBuiltinCatalog.Functions.ContainsKey(name) || asset.Parameters.ContainsKey(name))
        {
            Fail(header.Groups["name"].Index, $"Function name '{name}' is already used.");
        }
        
        var returnType = Type(header.Groups["type"].Value, header.Groups["type"].Index, true);
        var end = text.LastIndexOf('}');

        if (end < header.Length || !string.IsNullOrWhiteSpace(text[(end + 1)..]))
        {
            Fail(text.Length, "Expected closing } at the end of the function.");
        }
        
        var body = text[header.Length..end];
        var brace = body.IndexOfAny(['{', '}']);

        if (brace >= 0)
        {
            Fail(header.Length + brace, "Nested blocks are not supported.");
        }

        var arguments = new List<ShaderFunctionArgument>();
        var scope = new Dictionary<string, T>(StringComparer.Ordinal);
        var rawArgs = header.Groups["args"];
        
        if (!string.IsNullOrWhiteSpace(rawArgs.Value))
        {
            var offset = rawArgs.Index;
            
            foreach (var part in rawArgs.Value.Split(','))
            {
                var match = Regex.Match(part, @"\A\s*(?<name>[A-Za-z_]\w*)\s*:\s*(?<type>[A-Za-z_]\w*)\s*\z");

                if (!match.Success)
                {
                    Fail(offset, "Expected argument: Type.");
                }
                
                var argName = match.Groups["name"].Value;
                var position = offset + match.Groups["name"].Index;
                
                Name(argName, position);
                
                var argType = Type(match.Groups["type"].Value, offset + match.Groups["type"].Index);

                if (!scope.TryAdd(argName, argType))
                {
                    Fail(position, $"Duplicate argument '{argName}'.");
                }
                
                arguments.Add(new(argName, argType, Location(position)));
                
                offset += part.Length + 1;
            }
        }

        if (arguments.Count > 16)
        {
            Fail(rawArgs.Index, "Too many function arguments (maximum 16).");
        }
        
        var statements = Regex.Matches(body, @"(?m)^[ \t]*(?:(?<name>[A-Za-z_]\w*)[ \t]*:[ \t]*(?<type>[A-Za-z_]\w*)[ \t]*=[ \t]*|(?<return>return)\b[ \t]*)");

        if (statements.Count == 0)
        {
            Fail(header.Length, "Function needs a return expression.");
        }

        if (!string.IsNullOrWhiteSpace(body[..statements[0].Index]))
        {
            Fail(header.Length, "Expected a typed local declaration or return.");
        }

        if (statements.Count > 257)
        {
            Fail(header.Length, "Too many local values (maximum 256).");
        }
        
        var values = new List<ShaderFunctionValue>();
        
        ShaderExpression? result = null;
        
        var data = new HashSet<string>(StringComparer.Ordinal);
        var stages = ShaderStage.Vertex | ShaderStage.Pixel;
        
        for (var i = 0; i < statements.Count; i++)
        {
            var statement = statements[i];
            var offset = header.Length + statement.Index;

            if (result != null)
            {
                Fail(offset, "No statements are allowed after return.");
            }
            
            var expressionStart = header.Length + statement.Index + statement.Length;
            var expressionEnd = header.Length + (i + 1 < statements.Count ? statements[i + 1].Index : body.Length);
            
            var expressionText = text[expressionStart..expressionEnd];

            if (expressionText.Length > 16384)
            {
                Fail(expressionStart, "Expression is too long (maximum 16384 characters).");
            }
            
            var parser = new ShaderExpressionParser(expressionText, asset, ShaderAssetOutput.Emission,
                delta => Location(expressionStart + delta), this, scope, allowParameters: !library);
            
            var expression = parser.ParseValue();
            
            Collect(expression);
            
            if (statement.Groups["return"].Success)
            {
                if (expression.Type != returnType)
                {
                    Fail(expressionStart, $"Function {name} returns {expression.Type}, expected {returnType}.");
                }
                
                result = expression;
            }
            else
            {
                var localName = statement.Groups["name"].Value;
                
                Name(localName, offset + statement.Groups["name"].Index - statement.Index);
                
                var localType = Type(statement.Groups["type"].Value,
                    header.Length + statement.Groups["type"].Index, true);

                if (expression.Type != localType)
                {
                    Fail(expressionStart, $"Local {localName} needs {localType}, received {expression.Type}.");
                }

                if (!scope.TryAdd(localName, localType))
                {
                    Fail(offset, $"Duplicate immutable value '{localName}'.");
                }
                
                values.Add(new(localName, localType, expression));
            }
        }

        if (result == null)
        {
            Fail(end, "Function needs a return expression.");
        }
        
        var definition = new ShaderFunctionDefinition(name, returnType, arguments.AsReadOnly(), values.AsReadOnly(),
            result!, data.OrderBy(n => n, StringComparer.Ordinal).ToArray(), stages);
        
        _compiled.Add(name, definition);
        
        return definition;

        T Type(string value, int offset, bool result = false)
        {
            if (!Enum.TryParse<T>(value, false, out var type) || !Enum.GetNames<T>().Contains(value) ||
                result && type == T.Texture)
            {
                Fail(offset, $"Invalid function type '{value}'." + (result ? " Texture cannot be returned or stored as a local value." : ""));
            }
            
            return Enum.Parse<T>(value);
        }

        void Name(string value, int offset)
        {
            try
            {
                ShaderAssetFormat.ValidateName(value);
            }
            catch (InvalidDataException error)
            {
                Fail(offset, error.Message);
            }

            if (value == "return" || ShaderBuiltinCatalog.Functions.ContainsKey(value) ||
                !library && asset.Parameters.ContainsKey(value) || Contains(value))
            {
                Fail(offset, $"Name '{value}' conflicts with a parameter, function or reserved name.");
            }
        }

        void Fail(int offset, string message)
        {
            throw new ShaderAssetException(Location(offset), message);
        }

        void Collect(ShaderExpression expression)
        {
            var pending = new Stack<ShaderExpression>();
            pending.Push(expression);
            
            while (pending.TryPop(out var node))
            {
                switch (node)
                {
                    case ShaderNameExpression { IsParameter: false } value:
                        data.Add(value.Name);
                        stages &= ShaderBuiltinCatalog.Data[value.Name].Stages;
                        
                        break;
                    case ShaderComponentExpression component: pending.Push(component.Operand); break;
                    case ShaderUnaryExpression unary:
                        pending.Push(unary.Operand); 
                        
                        break;
                    case ShaderBinaryExpression binary: 
                        pending.Push(binary.Left); 
                        pending.Push(binary.Right); 
                        
                        break;
                    case ShaderCallExpression call:
                        stages &= ShaderBuiltinCatalog.Functions[call.Function].Stages;
                        
                        foreach (var argument in call.Arguments)
                        {
                            pending.Push(argument);
                        }
                        
                        break;
                    case ShaderUserCallExpression call:
                        var function = Get(call.Function, call.Location);
                        stages &= function.Stages;
                        data.UnionWith(function.Data);

                        foreach (var argument in call.Arguments)
                        {
                            pending.Push(argument);
                        }
                        
                        break;
                }
            }
        }
    }
    
    internal IReadOnlyDictionary<string, ShaderFunctionDefinition> ReferencedBy(IEnumerable<ShaderExpression> roots)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<ShaderExpression>(roots);
        while (pending.TryPop(out var expression))
        {
            switch (expression)
            {
                case ShaderUserCallExpression call:
                    foreach (var argument in call.Arguments) pending.Push(argument);
                    if (used.Add(call.Function))
                    {
                        var function = _compiled[call.Function];
                        pending.Push(function.Result);
                        foreach (var value in function.Values) pending.Push(value.Expression);
                    }
                    break;
                case ShaderCallExpression call:
                    foreach (var argument in call.Arguments) pending.Push(argument);
                    break;
                case ShaderComponentExpression component: pending.Push(component.Operand); break;
                case ShaderUnaryExpression unary: pending.Push(unary.Operand); break;
                case ShaderBinaryExpression binary: pending.Push(binary.Left); pending.Push(binary.Right); break;
            }
        }
        return _compiled.Where(pair => used.Contains(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
    }
    internal static Dictionary<string, string> ReadSection(string[] lines, ref int index, string source,
        Dictionary<string, ShaderFunctionSource> origins)
    {
        var functions = new Dictionary<string, string>(StringComparer.Ordinal);
        index++;
        
        while (index < lines.Length)
        {
            var line = lines[index].Trim();

            if (line == "Outputs" || line == "Parameters" || line == "Functions")
            {
                break;
            }

            if (line.Length == 0 || line.StartsWith("//") || line.StartsWith('#'))
            {
                index++; 
                continue;
            }
            
            var start = index;
            var name = Regex.Match(line, @"\A([A-Za-z_]\w*)\s*\(");

            if (!name.Success)
            {
                throw new ShaderAssetException(new(source, index + 1, 1), "Expected a function declaration.");
            }

            while (index < lines.Length && lines[index].Trim() != "}")
            {
                index++;
            }

            if (index == lines.Length)
            {
                throw new ShaderAssetException(new(source, start + 1, 1), "Missing closing } for function.");
            }
            
            var text = string.Join("\n", lines[start..(index + 1)]);

            if (!functions.TryAdd(name.Groups[1].Value, text))
            {
                throw new ShaderAssetException(new(source, start + 1, 1), $"Duplicate function '{name.Groups[1].Value}'.");
            }
            
            origins.Add(name.Groups[1].Value, new(text, start + 1));
            index++;
        }
        
        index--;
        
        return functions;
    }
}