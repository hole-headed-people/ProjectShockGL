using System.Globalization;
using System.Reflection;

namespace ProjectShockGL;

[AttributeUsage(AttributeTargets.Method)]
public sealed class ConsoleCommandAttribute(string name, string description = "") : Attribute
{
    public string Name { get; } = name;
    public string Description { get; } = description;
}

/// <summary>Explicitly exposed public static void methods from loaded game and engine assemblies.</summary>
public static class ConsoleCommands
{
    private sealed record Command(MethodInfo Method, ConsoleCommandAttribute Attribute, ParameterInfo[] Parameters)
    {
        public string Usage => Attribute.Name + string.Concat(Parameters.Select(p => $" <{p.Name}:{p.ParameterType.Name}>"));
    }
    
    private static readonly Dictionary<string, List<Command>> Commands = new(StringComparer.OrdinalIgnoreCase);
    
    private static readonly HashSet<Assembly> Assemblies = [];

    public static void RegisterAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        if (assembly.IsDynamic || !Assemblies.Add(assembly))
        {
            return;
        }
        
        Type[] types;

        try
        {
            types = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException error)
        {
            types = error.Types.OfType<Type>().ToArray();
        }
        
        foreach (var type in types)
        {
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                var attribute = method.GetCustomAttribute<ConsoleCommandAttribute>();
                
                if (attribute == null)
                {
                    continue;
                }
                
                var parameters = method.GetParameters();
                
                if (string.IsNullOrWhiteSpace(attribute.Name) || attribute.Name.Any(char.IsWhiteSpace) ||
                    attribute.Name.Equals("Help", StringComparison.OrdinalIgnoreCase) || method.ContainsGenericParameters ||
                    method.ReturnType != typeof(void) || parameters.Any(p => !Supported(p.ParameterType)) ||
                    parameters.Take(Math.Max(0, parameters.Length - 1)).Any(p => p.ParameterType == typeof(string)))
                {
                    Log.PrintWarning($"Invalid ConsoleCommand: {type.FullName}.{method.Name}. Use public static void, numeric/bool/enum arguments and an optional final string.");
                    continue;
                }

                if (!Commands.TryGetValue(attribute.Name, out var matches))
                {
                    Commands[attribute.Name] = matches = [];
                }
                
                matches.Add(new Command(method, attribute, parameters));
            }
            
        }
    }

    private static bool Supported(Type type)
    {
        return type == typeof(string) || type == typeof(int) || type == typeof(float) ||
               type == typeof(double) || type == typeof(bool) || type.IsEnum;
    }

    public static bool Execute(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            RegisterAssembly(assembly);
        }
        
        var remaining = input.AsSpan().Trim();
        var name = Token(ref remaining);
        
        if (name.Equals("Help", StringComparison.OrdinalIgnoreCase))
        {
            var filter = remaining.ToString().Trim();
            
            Log.Print("Available commands:");
            
            foreach (var pair in Commands.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
            {
                if (filter.Length > 0 && !pair.Key.Contains(filter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (pair.Value.Count != 1)
                {
                    Log.PrintWarning($"{pair.Key}: duplicate command name; unavailable."); 
                    continue;
                }
                
                var command = pair.Value[0];
                
                Log.Print($"{command.Usage} — {command.Attribute.Description}");
            }
            return true;
        }

        if (!Commands.TryGetValue(name, out var found))
        {
            Log.PrintWarning($"Unknown command '{name}'. Use help."); 
            return false;
        }

        if (found.Count != 1)
        {
            Log.PrintError($"Command '{name}' has duplicate registrations; use unique names."); 
            return false;
        }
        
        var selected = found[0];
        var arguments = new object?[selected.Parameters.Length];
        
        try
        {
            for (var i = 0; i < arguments.Length; i++)
            {
                var parameter = selected.Parameters[i];

                if (remaining.IsEmpty)
                {
                    throw new FormatException($"Missing argument '{parameter.Name}'.");
                }
                
                var value = parameter.ParameterType == typeof(string) ? remaining.ToString() : Token(ref remaining);

                if (parameter.ParameterType == typeof(string))
                {
                    arguments[i] = value; 
                    remaining = [];
                }
                else if (parameter.ParameterType.IsEnum)
                {
                    arguments[i] = Enum.Parse(parameter.ParameterType, value, true);
                }
                else
                {
                    arguments[i] = Convert.ChangeType(value, parameter.ParameterType, CultureInfo.InvariantCulture);
                }

                if (arguments[i] is float f && !float.IsFinite(f) || arguments[i] is double d && !double.IsFinite(d))
                {
                    throw new FormatException("Numbers must be finite.");
                }
            }

            if (!remaining.IsEmpty)
            {
                throw new FormatException("Too many arguments.");
            }
        }
        catch (Exception error) when (error is FormatException or OverflowException or ArgumentException)
        {
            Log.PrintWarning($"{error.Message} Usage: {selected.Usage}");
            return false;
        }

        try
        {
            selected.Method.Invoke(null, arguments);
            return true;
        }
        catch (Exception error)
        {
            Log.PrintError($"Command '{name}' failed.", error is TargetInvocationException { InnerException: { } inner } ? inner : error);
            return false;
        }
    }

    private static string Token(ref ReadOnlySpan<char> text)
    {
        text = text.TrimStart();
        
        var end = 0;

        while (end < text.Length && !char.IsWhiteSpace(text[end]))
        {
            end++;
        }
        
        var token = text[..end].ToString();
        text = text[end..].TrimStart();
        
        return token;
    }
}
