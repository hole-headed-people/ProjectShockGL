using System.Numerics;
using ImGuiNET;
using NativeFileDialogNET;
using ProjectShockGL;
using ProjectShockGL.Core;
using ProjectShockGL.Rendering;

namespace ProjectShockGLEditor;

public static unsafe class ShaderEditor
{
    private static ShaderAssetDocument? _document;
    private static ShaderAssetDocument Document => _document ??= new(Path.Combine(Content.Path, "Shaders"));
    
    private static World? _world;
    private static MeshComponent? _mesh;
    private static Camera? _camera;
    private static RenderTexture? _target;
    private static ShaderProgram? _program;
    
    private static readonly Dictionary<int, Mesh> Meshes = [];
    
    private static string? _compiledText;
    private static string? _error;
    
    private static ShaderSourceLocation? _errorLocation;
    
    private static Action? _pending;
    
    private static bool _isAskUnsaved;
    private static bool _isNeedsCompile = true;
    
    private static int _shape;
    private static int _surfaceMode;
    private static int _cursorLine;
    private static int _lastCursor = -1;
    private static int? _scrollToLine;

    private static bool _showReference;
    private static bool _sceneEnvironment;
    private static float _yaw = .4f;
    private static float _pitch = -.15f;
    private static float _distance = 3;
    
    private static readonly ImGuiInputTextCallback TextCallback = CaptureCursor;
    
    public static bool Open { get; private set; }
    public static bool IsDirty => _document?.IsDirty == true;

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

    private static void Request(Action action)
    {
        if (IsDirty)
        {
            _pending = action;
            _isAskUnsaved = true;
        }
        else
        {
            Execute(action);
        }
    }

    private static void Execute(Action action)
    {
        try
        {
            action();
        }
        catch (Exception error)
        {
            SetError(error);
        }
    }

    private static void SetError(Exception error)
    {
        _error = error.Message;
        _errorLocation = error is ShaderAssetException source ? source.Location : null;
    }

    private static void Close()
    {
        Open = false;
        _showReference = false;
        ReleasePreview();
    }

    public static void Dispose()
    {
        Close();
        
        _document = null;
        _pending = null;
        
        _isAskUnsaved = false;
        
        _error = null;
        
        _errorLocation = null;
        _compiledText = null;
        
        _isNeedsCompile = true;
    }

    private static void ReleasePreview()
    {
        _world?.Clear();
        _world = null;
        
        _mesh = null;
        
        _program?.Dispose();
        _program = null;
        
        _target?.Dispose();
        _target = null;
        
        _camera?.Dispose();
        _camera = null;

        foreach (var mesh in Meshes.Values)
        {
            mesh.Dispose();
        }
        
        Meshes.Clear();
        
        _compiledText = null;
        _isNeedsCompile = true;
    }

    private static void EnsurePreview()
    {
        if (_world != null)
        {
            return;
        }
        
        _world = new World();
        
        var owner = _world.Spawn<ProjectShockGL.Core.Object>();
        
        _mesh = owner.AddComponent<MeshComponent>();
        _mesh.BackfaceCulling = false;
        _mesh.Texture = Content.GetWhitePixel();
        _mesh.SurfaceMode = (SurfaceMode)_surfaceMode;
        _mesh.Mesh = PreviewMesh(_shape);
        
        _world.Update(0, simulate: false);
        
        _camera = Camera.Create();
        _camera.ClearColor = new Color(.045f, .05f, .06f);
        
        _target = Content.CreateRenderTexture(256, 256, RenderTextureFilter.Linear);
        
        UpdateCamera();
    }

    private static void UpdateCamera()
    {
        _camera!.Transform.Rotation = Quaternion.CreateFromYawPitchRoll(_yaw, _pitch, 0);
        _camera.Transform.Position = -_camera.Transform.Forward * _distance;
    }

    internal static bool Compile()
    {
        _isNeedsCompile = false;
        
        ShaderProgram? candidate = null;
        
        var previous = _program;
        var previousLit = _mesh?.Lit ?? false;
        
        try
        {
            var asset = ShaderAsset.Parse(Document.Text, Document.FilePath ?? "New.shader");
            
            candidate = Content.CompileShaderAsset(asset);
            EnsurePreview();
            
            _mesh!.Shader = candidate;
            _mesh.Lit = asset.Surface == ShaderSurface.Lit;
            
            CapturePreview();
            _program = candidate;
            
            candidate = null;
            previous?.Dispose();
            
            _compiledText = Document.Text;
            
            _error = null;
            _errorLocation = null;
            
            return true;
        }
        catch (Exception error)
        {
            if (_mesh != null)
            {
                _mesh.Shader = previous;
                _mesh.Lit = previousLit;
            }

            candidate?.Dispose();
            SetError(error);
            
            return false;
        }
    }

    private static void New()
    {
        Document.New();
        
        _lastCursor = -1;
        _scrollToLine = 1;
        
        Compile();
    }

    private static void Load()
    {
        Directory.CreateDirectory(Document.DirectoryPath);
        
        using var dialog = new NativeFileDialog().AddFilter("Shader Asset", "shader");
        
        if (dialog.Open(out string? path, Document.DirectoryPath, "") == DialogResult.Okay &&
            !string.IsNullOrWhiteSpace(path))
        {
            Document.Open(path);
            
            _lastCursor = -1;
            _scrollToLine = 1;
            
            Compile();
        }
    }

    private static bool Save(bool saveAs = false)
    {
        try
        {
            var path = saveAs ? null : Document.FilePath;
            
            if (path == null)
            {
                Directory.CreateDirectory(Document.DirectoryPath);
                
                using var dialog = new NativeFileDialog().SaveFile().AddFilter("Shader Asset", "shader");
                
                var name = Document.FilePath == null
                    ? "Shader.shader"
                    : Path.GetFileNameWithoutExtension(Document.FilePath) + " Copy.shader";

                if (dialog.Open(out path, Document.DirectoryPath, name) != DialogResult.Okay ||
                    string.IsNullOrWhiteSpace(path))
                {
                    return false;
                }

                if (!Path.HasExtension(path))
                {
                    path += ".shader";
                }
            }

            Document.Save(path);
            
            return true;
        }
        catch (Exception error)
        {
            SetError(error);
            
            return false;
        }
    }

    public static void Draw()
    {
        if (!Open)
        {
            return;
        }
        
        ImGui.SetNextWindowSize(new Vector2(1200, 780), ImGuiCond.FirstUseEver);
        
        var open = true;
        
        var visible =
            ImGui.Begin(
                $"Shader Editor — {(Document.FilePath == null ? "New" : Path.GetFileName(Document.FilePath))}{(IsDirty ? " *" : "")}###Shader Editor",
                ref open);

        if (!open)
        {
            RequestClose();
        }
        
        if (visible && Open)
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
            
            ImGui.SameLine();

            if (ImGui.Button("Compile"))
            {
                Compile();
            }
            
            ImGui.SameLine();
            
            if (ImGui.Button("Reference")) _showReference = !_showReference;
            ImGui.SameLine();

            ImGui.TextUnformatted(_compiledText == Document.Text
                ? "Compiled"
                : "Source changed — Compile to update preview");

            if (_isNeedsCompile)
            {
                Compile();
            }
            
            var available = ImGui.GetContentRegionAvail();
            var height = Math.Max(160, available.Y - 110);
            
            ImGui.BeginChild("Shader source panel", new Vector2(Math.Max(180, available.X * .63f), height));
            DrawSource();
            ImGui.EndChild();
            
            ImGui.SameLine();
            
            ImGui.BeginChild("Shader preview panel", new Vector2(0, height));
            DrawPreview();
            ImGui.EndChild();
            
            ImGui.Separator();
            
            ImGui.BeginChild("Shader diagnostics", new Vector2(0, 0));
            
            if (_error != null)
            {
                if (_errorLocation is { } location)
                {
                    if (ImGui.SmallButton($"Line {location.Line}, column {location.Column}"))
                    {
                        _scrollToLine = location.Line;
                    }
                }

                ImGui.TextWrapped(_error);

                if (_program != null)
                {
                    ImGui.TextUnformatted("Showing the last successful preview.");
                }
            }
            else
            {
                ImGui.TextUnformatted("No errors. Save preserves source text; Compile updates preview.");
            }

            ImGui.EndChild();
        }

        ImGui.End();
        if (Open) ShaderReference.Draw(ref _showReference);
        DrawUnsaved();
    }

    private static unsafe int CaptureCursor(ImGuiInputTextCallbackData* data)
    {
        _cursorLine = 0;
        
        for (var i = 0; i < data->CursorPos; i++)
        {
            if (data->Buf[i] == '\n')
            {
                _cursorLine++;
            }
        }
        
        return 0;
    }

    private static void DrawSource()
    {
        var source = Document.Text;
        
        var lineCount = source.Count(c => c == '\n') + 1;
        var lineHeight = ImGui.GetTextLineHeight();
        
        var available = ImGui.GetContentRegionAvail();
        var gutter = ImGui.CalcTextSize(lineCount.ToString()).X + 18;
        
        ImGui.BeginChild("Source scroll", available, ImGuiChildFlags.None, ImGuiWindowFlags.HorizontalScrollbar);
        
        var scroll = ImGui.GetScrollY();
        
        if (_scrollToLine is { } line)
        {
            ImGui.SetScrollY(Math.Max(0, (line - 1) * lineHeight));
            _scrollToLine = null;
        }

        var origin = ImGui.GetCursorScreenPos();
        ImGui.SetCursorPosX(ImGui.GetCursorPosX() + gutter);
        
        var contentHeight = Math.Max(available.Y - 4,
            lineCount * lineHeight + ImGui.GetStyle().FramePadding.Y * 2 + lineHeight);
        
        var changed = ImGui.InputTextMultiline("##Shader source", ref source, ShaderAssetDocument.MaximumLength + 1,
            new Vector2(Math.Max(80, available.X - gutter - 18), contentHeight),
            ImGuiInputTextFlags.AllowTabInput | ImGuiInputTextFlags.CallbackAlways, TextCallback);

        if (changed)
        {
            Document.Text = source;
        }
        
        if (ImGui.IsItemActive() && _cursorLine != _lastCursor)
        {
            var y = _cursorLine * lineHeight;

            if (y < scroll)
            {
                ImGui.SetScrollY(y);
            }
            else if (y + lineHeight > scroll + available.Y - 12)
            {
                ImGui.SetScrollY(y - available.Y + lineHeight + 12);
            }
            
            _lastCursor = _cursorLine;
        }

        var first = Math.Max(0, (int)(scroll / lineHeight) - 1);
        var last = Math.Min(lineCount, first + (int)(available.Y / lineHeight) + 4);
        
        var draw = ImGui.GetWindowDrawList();
        
        for (var i = first; i < last; i++)
        {
            draw.AddText(origin + new Vector2(2, ImGui.GetStyle().FramePadding.Y + i * lineHeight), 0xff999999,
                (i + 1).ToString());
        }
        
        ImGui.EndChild();
    }

    private static void CapturePreview()
    {
        if (_sceneEnvironment)
        {
            _target!.Capture(_world!, _camera!);
            return;
        }
        var environment = ProjectShockGL.Environment.Capture();
        try
        {
            // Preview geometry must remain distinguishable even with a white level sky or full ambient.
            ProjectShockGL.Environment.Apply(new EnvironmentData
            {
                SkyColorEnabled = false,
                AmbientColor = new Color(.3f, .3f, .3f),
                DynamicAmbientColorEnabled = false,
                IsFogEnabled = false
            });
            _target!.Capture(_world!, _camera!);
        }
        finally { ProjectShockGL.Environment.Apply(environment); }
    }
    private static void DrawPreview()
    {
        if (ImGui.Combo("Model", ref _shape, "Sphere\0Cube\0Plane\0") && _mesh != null)
        {
            _mesh.Mesh = PreviewMesh(_shape);
        }
        
        if (ImGui.Combo("Surface Mode", ref _surfaceMode, "Opaque\0Cutout\0Transparent\0") && _mesh != null)
        {
            _mesh.SurfaceMode = (SurfaceMode)_surfaceMode;
        }

        ImGui.TextUnformatted("Right drag: orbit / Wheel: zoom");
        ImGui.Checkbox("Use scene environment", ref _sceneEnvironment);
        
        var available = ImGui.GetContentRegionAvail();
        
        var width = Math.Clamp((int)available.X, 32, 2048);
        var height = Math.Clamp((int)available.Y, 32, 2048);
        
        var origin = ImGui.GetCursorScreenPos();
        
        ImGui.InvisibleButton("Shader viewport", new Vector2(width, height));
        
        if (ImGui.IsItemHovered())
        {
            var io = ImGui.GetIO();
            
            if (ImGui.IsMouseDragging(ImGuiMouseButton.Right))
            {
                _yaw -= io.MouseDelta.X * .01f;
                _pitch = Math.Clamp(_pitch - io.MouseDelta.Y * .01f, -1.45f, 1.45f);
            }

            _distance = Math.Clamp(_distance * MathF.Exp(-io.MouseWheel * .15f), 1.2f, 20);
        }

        if (_program == null)
        {
            return;
        }
        
        try
        {
            UpdateCamera();

            if (_target!.Width != width || _target.Height != height)
            {
                _target.Resize(width, height);
            }
            
            CapturePreview();
        }
        catch (Exception error)
        {
            SetError(error);
        }

        ImGui.GetWindowDrawList().AddImage((nint)_target!.Texture.Handle, origin, origin + new Vector2(width, height));
    }

    private static Mesh PreviewMesh(int shape)
    {
        if (Meshes.TryGetValue(shape, out var cached))
        {
            return cached;
        }
        
        var vertices = new List<float>();
        var indices = new List<uint>();

        if (shape == 0)
        {
            const int columns = 32;
            const int rows = 24;
            
            for (var y = 0; y <= rows; y++)
            {
                for (var x = 0; x <= columns; x++)
                {
                    var theta = MathF.PI * y / rows;
                    var phi = MathF.Tau * x / columns;
                    var n = new Vector3(MathF.Sin(theta) * MathF.Cos(phi), MathF.Cos(theta),
                        MathF.Sin(theta) * MathF.Sin(phi));
                    
                    Vertex(n * .85f, n, new Vector2((float)x / columns, (float)y / rows));
                }
            }

            for (var y = 0; y < rows; y++)
            {
                for (var x = 0; x < columns; x++)
                {
                    var a = (uint)(y * (columns + 1) + x);
                    var b = a + columns + 1;
                    
                    indices.AddRange([a, a + 1, b, a + 1, b + 1, b]);
                }
            }
        }
        else
        {
            var normals = shape == 1
                ? new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ }
                : new[] { Vector3.UnitZ };
            
            foreach (var normal in normals)
            {
                var tangent = Vector3.Normalize(Vector3.Cross(MathF.Abs(normal.Y) > .9f ? Vector3.UnitZ : Vector3.UnitY,
                    normal));
                
                var up = Vector3.Cross(normal, tangent);
                var center = shape == 1 ? normal * .65f : Vector3.Zero;
                
                var scale = shape == 1 ? .65f : 1f;
                
                var start = (uint)(vertices.Count / 8);
                
                Vertex(center + (-tangent - up) * scale, normal, new(0, 0));
                Vertex(center + (tangent - up) * scale, normal, new(1, 0));
                Vertex(center + (tangent + up) * scale, normal, new(1, 1));
                Vertex(center + (-tangent + up) * scale, normal, new(0, 1));
                
                indices.AddRange([start, start + 1, start + 2, start, start + 2, start + 3]);
            }
        }

        return Meshes[shape] = Content.CreateMesh(vertices.ToArray(), indices.ToArray());

        void Vertex(Vector3 p, Vector3 n, Vector2 uv)
        {
            vertices.AddRange([p.X, p.Y, p.Z, n.X, n.Y, n.Z, uv.X, uv.Y]);
        }
    }

    private static void DrawUnsaved()
    {
        if (_isAskUnsaved)
        {
            ImGui.OpenPopup("Unsaved shader asset");
            _isAskUnsaved = false;
        }

        if (!ImGui.BeginPopupModal("Unsaved shader asset", ImGuiWindowFlags.AlwaysAutoResize))
        {
            return;
        }
        
        ImGui.TextUnformatted("Save changes to this shader asset?");

        if (ImGui.Button("Save") && Save())
        {
            Complete();
        }
        
        ImGui.SameLine();
        
        if (ImGui.Button("Discard"))
        {
            Document.DiscardChanges();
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
        
        return;

        void Complete()
        {
            var action = _pending;
            _pending = null;
            
            ImGui.CloseCurrentPopup();

            if (action != null)
            {
                Execute(action);
            }
        }
    }
}
