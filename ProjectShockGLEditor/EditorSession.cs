using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using ProjectShockGL;

namespace ProjectShockGLEditor;

internal static class EditorSession
{
    internal static string GetPath(string contentPath, string directory)
    {
        var project = Path.GetFullPath(contentPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        
        if (OperatingSystem.IsWindows())
        {
            project = project.ToUpperInvariant();
            
        }
        
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(project)));
        
        return Path.Combine(directory, id + ".json");
    }

    private static string SessionPath => GetPath(Content.Path, Path.Combine(
        System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData),
        "ProjectShockGL", "Editor"));

    internal static string? Read(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }
        
        var level = JsonConvert.DeserializeObject<string>(File.ReadAllText(path));
        return !string.IsNullOrWhiteSpace(level) && File.Exists(level) ? level : null;
    }

    internal static void Write(string path, string? level)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        
        var temporary = path + ".tmp";
        
        try
        {
            File.WriteAllText(temporary, JsonConvert.SerializeObject(level));
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    internal static void Restore()
    {
        try
        {
            var level = Read(SessionPath);

            if (level != null && EditorLevelManager.CurrentPath == null)
            {
                EditorLevelManager.OpenLevel(level);
            }
        }
        catch (Exception error)
        {
            Log.PrintWarning($"Cannot restore the last editor level: {error.Message}");
        }
    }

    internal static void Remember()
    {
        try
        {
            Write(SessionPath, EditorLevelManager.CurrentPath);
        }
        catch (Exception error)
        {
            Log.PrintWarning($"Cannot remember the last editor level: {error.Message}");
        }
    }
}
