using Newtonsoft.Json;
using ProjectShockGL;
using ProjectShockGL.Core;
using ProjectShockGL.Tools;

namespace ProjectShockGLEditor;

public sealed class PostProcessDocument
{
    private string _saved;
    
    public string DirectoryPath { get; }
    public string? FilePath { get; private set; }
    
    public PostProcessProfile Profile { get; private set; } = NewProfile();
    
    public bool IsDirty => Snapshot() != _saved;

    public PostProcessDocument(string directoryPath)
    {
        DirectoryPath = Path.GetFullPath(directoryPath);
        _saved = Snapshot();
    }

    private static PostProcessProfile NewProfile()
    {
        return new PostProcessProfile { Mode = PostProcessMode.Effects };
    }

    internal string Snapshot()
    {
        return JsonConvert.SerializeObject(Profile, JsonHelper.GetSettings());
    }

    public void New()
    {
        Profile = NewProfile();
        FilePath = null;
        _saved = Snapshot();
    }

    private string CheckedPath(string path)
    {
        path = Path.GetFullPath(path);
        
        var relative = Path.GetRelativePath(DirectoryPath, path);

        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith("../") ||
            relative.StartsWith(@"..\") || !Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Choose a JSON file inside Content/PostProcessProfiles.");
        }
        
        return path;
    }

    public void Open(string path)
    {
        path = CheckedPath(path);
        var profile = PostProcessProfile.Read(path);
        
        Profile = profile;
        FilePath = path;
        
        _saved = Snapshot();
    }

    public void Save(string path)
    {
        path = CheckedPath(path);
        
        Profile.Write(path);
        
        if (DirectoryPath.Equals(Path.GetFullPath(Path.Combine(Content.Path, "PostProcessProfiles")),
            StringComparison.OrdinalIgnoreCase))
        {
            var name = Path.GetRelativePath(DirectoryPath, path)[..^5].Replace('\\', '/');
            
            Content.LoadPostProcessProfile(name, reload: true);
        }
        
        FilePath = path;
        
        _saved = Snapshot();
    }

    public void Discard()
    {
        Profile = JsonConvert.DeserializeObject<PostProcessProfile>(_saved, JsonHelper.GetSettings())!;
    }
}