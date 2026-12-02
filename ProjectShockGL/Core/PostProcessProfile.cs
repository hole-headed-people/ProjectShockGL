using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using ProjectShockGL.Tools;
using ProjectShockGL.Tools.Converters;

namespace ProjectShockGL.Core;

public enum PostProcessMode { Shader, Effects }

[Serializable]
public class PostProcessProfile
{
    public PostProcessMode Mode { get; set; }
    public bool Enabled { get; set; } = true;
    public PostProcessEffects Effects { get; set; } = new();
    public string VertexShader { get; set; } = "PostProcess";
    public string FragmentShader { get; set; } = "PostProcess";
    public Dictionary<string, object> Parameters { get; set; } = new();

    public void Validate()
    {
        if (!Enum.IsDefined(Mode)) throw new InvalidDataException("Unknown postprocess profile mode.");
        if (Mode == PostProcessMode.Shader && (string.IsNullOrWhiteSpace(VertexShader) ||
            string.IsNullOrWhiteSpace(FragmentShader) || Parameters == null))
            throw new InvalidDataException("The profile needs shader names and a Parameters dictionary.");
        _ = Effects?.Copy() ?? throw new InvalidDataException("The profile needs effect settings.");
    }

    public static PostProcessProfile Read(string path)
    {
        try
        {
            var json = JObject.Parse(File.ReadAllText(path), new JsonLoadSettings
            {
                DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error
            });
            var profile = json.ToObject<PostProcessProfile>(JsonSerializer.Create(new JsonSerializerSettings
            {
                MissingMemberHandling = MissingMemberHandling.Error,
                DateParseHandling = DateParseHandling.None,
                Converters = { new ColorConverter(), new StringEnumConverter() }
            })) ?? throw new InvalidDataException("The profile is empty.");
            profile.Validate();
            return profile;
        }
        catch (Exception error) when (error is JsonException or InvalidDataException)
        {
            throw new InvalidDataException($"Cannot load postprocess profile '{path}': {error.Message}", error);
        }
    }

    public void Write(string path)
    {
        Validate();
        var text = JsonConvert.SerializeObject(this, JsonHelper.GetSettings());
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, text);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}