using System.Numerics;
using ImGuiNET;
using NativeFileDialogNET;
using Newtonsoft.Json.Linq;
using ProjectShockGL;
using ProjectShockGL.Core;
using ProjectShockGL.Rendering;

namespace ProjectShockGLEditor;

public static class PostProcessingEditor
{
    private static PostProcessDocument? _document;
    
    private static string? _error;
    private static string? _previewError;
    private static string? _parametersError;
    
    private static string _parametersText = "{}";
    
    private static string? _previewJson;
    
    private static IDisposable? _preview;
    
    private static bool _live = true;
    private static bool _askUnsaved;
    
    private static Action? _pending;
    
    private static PostProcessDocument Document => _document ??= CreateDocument();
    public static bool Open { get; private set; }
    public static bool IsDirty => _document?.IsDirty == true || _parametersError != null;

    private static PostProcessDocument CreateDocument()
    {
        var document = new PostProcessDocument(Path.Combine(Content.Path, "PostProcessProfiles"));
        var name = Settings.GetString("Game", "PostProcessingProfile", "Default");
        var path = Path.Combine(document.DirectoryPath, name + ".json");
        
        if (File.Exists(path))
        {
            try
            {
                document.Open(path);
            }
            catch (Exception error)
            {
                _error = error.Message;
            }
        }
        
        _parametersText = JObject.FromObject(document.Profile.Parameters ?? new Dictionary<string, object>()).ToString();
        
        return document;
    }

    public static void Toggle()
    {
        if (Open)
        {
            RequestClose();
        }
        else
        {
            Open = true;
        }
    }

    public static void RequestClose()
    {
        Request(Close);
    }

    private static void Close()
    {
        StopPreview();
        
        Open = false;
    }

    public static bool AllowClose()
    {
        if (!IsDirty)
        {
            return true;
        }
        
        Open = true;
        Request(Application.Quit);
        
        return false;
    }

    public static void Dispose()
    {
        Close();
        
        _document = null;
        _pending = null;
        
        _error = _previewError = _parametersError = null;
        
        _askUnsaved = false;
        
        _live = true;
    }

    private static void Execute(Action action)
    {
        try
        {
            action();
            _error = null;
        }
        catch (Exception error)
        {
            _error = error.Message;
        }
    }

    private static void Request(Action action)
    {
        if (IsDirty)
        {
            _pending = action; 
            _askUnsaved = true;
        }
        else
        {
            Execute(action);
        }
    }

    private static void RefreshParameters()
    {
        _parametersText = JObject.FromObject(Document.Profile.Parameters ?? new Dictionary<string, object>()).ToString();
        _parametersError = null;
    }

    private static void New()
    {
        Document.New();
        RefreshParameters();
    }

    private static void Load()
    {
        Directory.CreateDirectory(Document.DirectoryPath);
        
        using var dialog = new NativeFileDialog().AddFilter("Post Processing JSON", "json");
        
        if (dialog.Open(out string? path, Document.DirectoryPath, "") == DialogResult.Okay &&
            !string.IsNullOrWhiteSpace(path))
        {
            Document.Open(path);
            RefreshParameters();
        }
    }

    private static bool Save(bool saveAs = false)
    {
        try
        {
            if (_parametersError != null)
            {
                throw new InvalidDataException(_parametersError);
            }
            
            var path = Document.FilePath;
            
            if (saveAs || path == null)
            {
                Directory.CreateDirectory(Document.DirectoryPath);
                
                using var dialog = new NativeFileDialog().SaveFile().AddFilter("Post Processing JSON", "json");
                
                var folder = path == null ? Document.DirectoryPath : Path.GetDirectoryName(path)!;
                var filename = path == null ? "Profile.json" : Path.GetFileName(path);

                if (dialog.Open(out path, folder, filename) != DialogResult.Okay || string.IsNullOrWhiteSpace(path))
                {
                    return false;
                }

                if (!Path.HasExtension(path))
                {
                    path += ".json";
                }
                
            }
            
            Document.Save(path);
            
            _error = null;
            
            return true;
        }
        catch (Exception error) { _error = error.Message; return false; }
    }

    private static void StopPreview()
    {
        _preview?.Dispose();
        _preview = null;
        
        _previewJson = null;
        _previewError = null;
    }

    private static void UpdatePreview()
    {
        if (!_live || !Open)
        {
            StopPreview(); 
            return;
        }
        
        var json = Document.Snapshot();

        if (_previewJson == json)
        {
            return;
        }
        
        _previewJson = json;

        try
        {
            if (_preview == null)
            {
                _preview = PostProcessSettings.BeginPreview(Document.Profile);
            }
            else
            {
                PostProcessSettings.Apply(Document.Profile);
            }

            _previewError = null;
        }
        catch (Exception error)
        {
            _previewError = error.Message;
        }
    }

    public static void Draw()
    {
        if (!Open)
        {
            return;
        }
        
        var document = Document;
        ImGui.SetNextWindowSize(new Vector2(520, 720), ImGuiCond.FirstUseEver);
        
        var open = true;
        
        var title = Path.GetFileNameWithoutExtension(document.FilePath) ?? "New profile";
        var visible = ImGui.Begin($"Post Processing Editor — {title}{(IsDirty ? " *" : "")}###Post Processing Editor", ref open);

        if (!open)
        {
            RequestClose();
        }
        
        if (visible)
        {
            if (ImGui.Button("New"))
            {
                Request(New);
            }
            
            ImGui.SameLine();

            if (ImGui.Button("Open"))
            {
                Request(Load);
            }
            
            ImGui.SameLine();

            if (ImGui.Button("Save"))
            {
                Save();
            }
            
            ImGui.SameLine();

            if (ImGui.Button("Save As"))
            {
                Save(true);
            }
            
            ImGui.TextWrapped(document.FilePath ?? "New profile in Content/PostProcessProfiles");
            ImGui.Checkbox("Live preview in SceneView", ref _live);
            
            document.Profile.Enabled = Toggle("Post processing enabled", document.Profile.Enabled);
            var mode = (int)document.Profile.Mode;

            if (ImGui.Combo("Mode", ref mode, "Shader\0Effects\0"))
            {
                document.Profile.Mode = (PostProcessMode)mode;
            }
            
            ImGui.Separator();
            ImGui.BeginChild("##postProcessEffects", new Vector2(0, -90));

            if (document.Profile.Mode == PostProcessMode.Effects)
            {
                DrawEffects(document.Profile.Effects);
            }
            else
            {
                DrawShader(document.Profile);
            }
            
            ImGui.EndChild();

            foreach (var message in new[] { _error, _previewError, _parametersError })
            {
                if (message != null) ImGui.TextWrapped(message);
            }
        }

        if (Open)
        {
            UpdatePreview();
        }

        if (_askUnsaved)
        {
            ImGui.OpenPopup("Unsaved post processing profile"); 
            _askUnsaved = false;
        }
        
        if (ImGui.BeginPopupModal("Unsaved post processing profile", ImGuiWindowFlags.AlwaysAutoResize))
        {
            ImGui.TextUnformatted("Save changes to the post processing profile?");

            if (ImGui.Button("Save") && Save())
            {
                Complete();
            }
            
            ImGui.SameLine();
            
            if (ImGui.Button("Discard"))
            {
                Document.Discard();
                RefreshParameters();
                Complete();
            }
            
            ImGui.SameLine();

            if (ImGui.Button("Cancel"))
            {
                _pending = null; 
                ImGui.CloseCurrentPopup();
            }

            if (_error != null)
            {
                ImGui.TextWrapped(_error);
            }
            
            ImGui.EndPopup();
        }
        
        ImGui.End();
    }

    private static void Complete()
    {
        var action = _pending;
        _pending = null;
        
        ImGui.CloseCurrentPopup();

        if (action != null)
        {
            Execute(action);
        }
    }

    private static bool Toggle(string label, bool value)
    {
        ImGui.Checkbox(label, ref value);
        return value;
    }

    private static float Number(string label, float value, float min, float max)
    {
        ImGui.DragFloat(label, ref value, .01f, min, max, "%.3f", ImGuiSliderFlags.AlwaysClamp);
        return value;
    }

    private static Color ColorField(string label, Color value)
    {
        var rgb = new Vector3(value.R, value.G, value.B);
        ImGui.ColorEdit3(label, ref rgb, ImGuiColorEditFlags.Float | ImGuiColorEditFlags.HDR);
        return new Color(rgb.X, rgb.Y, rgb.Z, value.A);
    }

    private static void Section(string name, PostProcessEffect effect, Action draw)
    {
        ImGui.PushID(name);
        
        if (ImGui.CollapsingHeader(name, ImGuiTreeNodeFlags.DefaultOpen))
        {
            effect.Enabled = Toggle("Enabled", effect.Enabled);
            draw();
        }
        
        ImGui.PopID();
    }

    private static void DrawEffects(PostProcessEffects effects)
    {
        Section("Color Adjustment", effects.ColorAdjustment, () =>
        {
            var e = effects.ColorAdjustment;
            e.Exposure = Number("Exposure", e.Exposure, -16, 16);
            e.Contrast = Number("Contrast", e.Contrast, 0, 10);
            e.Saturation = Number("Saturation", e.Saturation, 0, 10);
            e.ColorFilter = ColorField("Color filter", e.ColorFilter);
        });
        Section("Vignette", effects.Vignette, () =>
        {
            var e = effects.Vignette;
            e.Intensity = Number("Intensity", e.Intensity, 0, 1);
            e.Radius = Number("Radius", e.Radius, 0, 1);
            e.Softness = Number("Softness", e.Softness, .0001f, 1);
            e.Color = ColorField("Color", e.Color);
        });
        Section("Grain", effects.Grain, () =>
        {
            var e = effects.Grain;
            e.Intensity = Number("Intensity", e.Intensity, 0, 1);
            e.Size = Number("Size", e.Size, 1, 4096);
            e.Speed = Number("Speed", e.Speed, 0, 1000);
        });
        Section("Chromatic Aberration", effects.ChromaticAberration, () =>
        {
            var e = effects.ChromaticAberration;
            e.Intensity = Number("Intensity (pixels)", e.Intensity, 0, 4096);
        });
        Section("Bloom", effects.Bloom, () =>
        {
            var e = effects.Bloom;
            e.Threshold = Number("Threshold", e.Threshold, 0, 16);
            e.Intensity = Number("Intensity", e.Intensity, 0, 16);
            e.Radius = Number("Radius (pixels)", e.Radius, 0, 64);
            ImGui.TextWrapped("LDR: use Threshold below 1 for visible glow.");
        });
        Section("Lift / Gamma / Gain", effects.LiftGammaGain, () =>
        {
            var e = effects.LiftGammaGain;
            e.Lift = ColorField("Lift (shadows)", e.Lift);
            e.Gamma = ColorField("Gamma (midtones)", e.Gamma);
            e.Gain = ColorField("Gain (highlights)", e.Gain);
        });
    }

    private static void DrawShader(PostProcessProfile profile)
    {
        ImGui.TextWrapped("Legacy / custom shader profile. Switch Mode to Effects to use the built-in effect controls.");
        
        var vertex = profile.VertexShader;
        var fragment = profile.FragmentShader;

        if (ImGui.InputText("Vertex shader", ref vertex, 512))
        {
            profile.VertexShader = vertex;
        }

        if (ImGui.InputText("Fragment shader", ref fragment, 512))
        {
            profile.FragmentShader = fragment;
        }
        
        if (ImGui.InputTextMultiline("Parameters JSON", ref _parametersText, 16384, new Vector2(-1, 240)))
        {
            try
            {
                var json = JObject.Parse(_parametersText, new Newtonsoft.Json.Linq.JsonLoadSettings
                {
                    DuplicatePropertyNameHandling = Newtonsoft.Json.Linq.DuplicatePropertyNameHandling.Error
                });

                profile.Parameters = json.ToObject<Dictionary<string, object>>()!;

                _parametersError = null;
            }
            catch (Exception error)
            {
                _parametersError = error.Message;
            }
        }
    }
}