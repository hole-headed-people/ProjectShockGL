namespace ProjectShockGL;

internal sealed record GameLaunchArguments(string? Level, string? ContentDirectory)
{
    internal static GameLaunchArguments Parse(IReadOnlyList<string> arguments)
    {
        string? level = null;
        
        string? content = null;
        
        for (var i = 0; i < arguments.Count; i++)
        {
            var option = arguments[i];

            if (option is not ("--level" or "--content"))
            {
                continue;
            }

            if (++i >= arguments.Count || string.IsNullOrWhiteSpace(arguments[i]) || arguments[i].StartsWith("--"))
            {
                throw new ArgumentException($"{option} needs a value.");
            }
            
            if (option == "--content")
            {
                if (content != null)
                {
                    throw new ArgumentException("--content was specified more than once.");
                }
                
                content = Path.GetFullPath(arguments[i]);

                if (!Directory.Exists(content))
                {
                    throw new DirectoryNotFoundException($"Content directory not found: {content}");
                }
            }
            else
            {
                if (level != null)
                {
                    throw new ArgumentException("--level was specified more than once.");
                }
                
                var name = arguments[i].Trim().Replace('\\', '/');

                if (Path.IsPathRooted(name))
                {
                    throw new ArgumentException("--level must be a name inside Content/Levels.");
                }

                if (name.StartsWith("Levels/", StringComparison.OrdinalIgnoreCase))
                {
                    name = name[7..];
                }

                if (name.EndsWith(".level", StringComparison.OrdinalIgnoreCase))
                {
                    name = name[..^6];
                }

                if (name.Length == 0 || name.Split('/').Any(segment => segment is "" or "." or ".." ||
                                                                       segment.IndexOfAny(
                                                                           Path.GetInvalidFileNameChars()) >= 0))
                {
                    throw new ArgumentException("--level must be a name inside Content/Levels.");
                }
                
                level = name;
            }
        }
        
        return new GameLaunchArguments(level, content);
    }
}