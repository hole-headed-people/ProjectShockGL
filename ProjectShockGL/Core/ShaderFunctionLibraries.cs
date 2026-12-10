using System.Collections.ObjectModel;

namespace ProjectShockGL.Core;

/// <summary>An immutable snapshot of the function libraries discovered for a compilation.</summary>
public sealed class ShaderFunctionLibraries
{
    internal sealed record Entry(string Text, ShaderFunctionSource Source);
    internal IReadOnlyDictionary<string, Entry> Definitions { get; }
    
    public IReadOnlyCollection<string> FunctionNames { get; }
    public static ShaderFunctionLibraries Empty { get; } = new(new(StringComparer.Ordinal));

    private ShaderFunctionLibraries(Dictionary<string, Entry> definitions)
    {
        Definitions = new ReadOnlyDictionary<string, Entry>(definitions);
        FunctionNames = Array.AsReadOnly(definitions.Keys.ToArray());
    }

    /// <summary>Reads .shaderfunctions recursively. No directory means an empty catalog.
    /// Name collisions are errors, never dependent on enumeration order.</summary>
    public static ShaderFunctionLibraries LoadDirectory(string directory, string? sourcePath = null, string? sourceText = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        
        directory = Path.GetFullPath(directory);
        
        if ((sourcePath == null) != (sourceText == null))
            throw new ArgumentException("Supply both sourcePath and sourceText for an unsaved library.");
        var comparer = OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        if (sourcePath != null)
        {
            sourcePath = Path.GetFullPath(sourcePath);
            var relative = Path.GetRelativePath(directory, sourcePath);
            if (Path.IsPathRooted(relative) || relative == ".." ||
                relative.StartsWith("../", StringComparison.Ordinal) || relative.StartsWith(@"..\", StringComparison.Ordinal) ||
                !Path.GetExtension(sourcePath).Equals(".shaderfunctions", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The library source must be a .shaderfunctions file inside the shader directory.");
        }
        var definitions = new Dictionary<string, Entry>(StringComparer.Ordinal);

        if (!Directory.Exists(directory) && sourcePath == null)
        {
            return Empty;
        }
        
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint };
        
        var paths = Directory.Exists(directory)
            ? Directory.EnumerateFiles(directory, "*", options)
                .Where(p => Path.GetExtension(p).Equals(".shaderfunctions", StringComparison.OrdinalIgnoreCase))
            : Enumerable.Empty<string>();
        if (sourcePath != null) paths = paths.Where(path => !comparer.Equals(path, sourcePath)).Append(sourcePath);
        foreach (var path in paths.Distinct(comparer).OrderBy(p => p, StringComparer.Ordinal))
        {
            string text;

            try
            {
                text = sourcePath != null && comparer.Equals(path, sourcePath) ? sourceText! : File.ReadAllText(path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                throw new ShaderAssetException(new(path, 1, 1), "Cannot read function library: " + error.Message);
            }
            
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').TrimStart('\uFEFF').Split('\n');
            var index = 0;

            while (index < lines.Length && Ignored(lines[index]))
            {
                index++;
            }

            if (index == lines.Length || lines[index].Trim() != "Functions")
            {
                throw new ShaderAssetException(new(path, index + 1, 1), "A function library must contain only a Functions section.");
            }
            
            var origins = new Dictionary<string, ShaderFunctionSource>(StringComparer.Ordinal);
            var functions = ShaderFunctionCompiler.ReadSection(lines, ref index, path, origins);
            
            for (index++; index < lines.Length; index++)
            {
                if (!Ignored(lines[index]))
                {
                    throw new ShaderAssetException(new(path, index + 1, 1), "Only Functions are allowed in .shaderfunctions.");
                }
            }
            
            foreach (var (name, body) in functions)
            {
                var origin = origins[name] with { SourceName = path };

                try
                {
                    ShaderAssetFormat.ValidateName(name);
                }
                catch (InvalidDataException error)
                {
                    throw new ShaderAssetException(new(path, origin.FirstLine, 1), error.Message);
                }

                if (ShaderBuiltinCatalog.Functions.ContainsKey(name))
                {
                    throw new ShaderAssetException(new(path, origin.FirstLine, 1), $"Library function '{name}' conflicts with a built-in function.");
                }
                
                if (definitions.TryGetValue(name, out var previous))
                {
                    throw new ShaderAssetException(new(path, origin.FirstLine, 1),
                        $"Duplicate library function '{name}' in '{previous.Source.SourceName}' and '{path}'.");
                }
                
                definitions.Add(name, new(body, origin));
            }
        }
        
        return new(definitions);
    }

    /// <summary>Checks every function, including unused declarations, without creating GPU resources.</summary>
    public void Validate()
    {
        new ShaderAsset { FunctionLibraries = this }.Validate();
    }
    private static bool Ignored(string line)
    {
        line = line.Trim();
        
        return line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith('#');
    }
}