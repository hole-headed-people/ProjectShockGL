using System.Diagnostics;

namespace ProjectShockGLEditor;

internal static class ScenePlayLauncher
{
    private static Process? _process;

    internal static bool IsRunning
    {
        get
        {
            if (_process == null)
            {
                return false;
            }

            if (!_process.HasExited)
            {
                return true;
            }
            
            _process.Dispose();
            _process = null;
            
            return false;
        }
    }

    internal static string CheckExecutable(string executable)
    {
        if (string.IsNullOrWhiteSpace(executable))
        {
            throw new InvalidOperationException("Set [Play] Executable in EditorSettings.ini to the built game exe.");
        }
        
        executable = Path.GetFullPath(executable);

        if (!File.Exists(executable))
        {
            throw new FileNotFoundException($"Game executable was not found: {executable}. Build the game in Rider first.", executable);
        }

        if (!Path.GetExtension(executable).Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Play needs the built game .exe, not a project or DLL.");
        }

        if (executable.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Play must point to the game, not the current editor executable.");
        }
        
        return executable;
    }

    internal static ProcessStartInfo BuildStartInfo(string executable, string levelPath, string contentDirectory)
    {
        executable = CheckExecutable(executable);
        contentDirectory = Path.GetFullPath(contentDirectory);
        levelPath = Path.GetFullPath(levelPath);
        
        var relative = Path.GetRelativePath(Path.Combine(contentDirectory, "Levels"), levelPath);

        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith("../") ||
            relative.StartsWith(@"..\") ||
            !Path.GetExtension(relative).Equals(".level", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Save the test level inside this project's Content/Levels folder before Play.");
        }

        if (!File.Exists(levelPath))
        {
            throw new FileNotFoundException("Save the level before Play.", levelPath);
        }
        
        var start = new ProcessStartInfo(executable)
        {
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        
        start.ArgumentList.Add("--level");
        start.ArgumentList.Add(relative[..^6].Replace('\\', '/'));
        start.ArgumentList.Add("--content");
        start.ArgumentList.Add(contentDirectory);
        
        return start;
    }

    internal static void Start(ProcessStartInfo start)
    {
        if (IsRunning)
        {
            throw new InvalidOperationException("The game launched by Play is already running.");
        }
        
        _process = Process.Start(start) ?? throw new InvalidOperationException("Could not start the game.");
    }

    internal static void Dispose()
    {
        _process?.Dispose();
        _process = null;
    }
}