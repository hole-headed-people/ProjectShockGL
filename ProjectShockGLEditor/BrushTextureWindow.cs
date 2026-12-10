using System.Numerics;
using GameObject = ProjectShockGL.Core.Object;
using ImGuiNET;
using ProjectShockGL;
using ProjectShockGL.Core;
using ProjectShockGL.Rendering;

namespace ProjectShockGLEditor;

public static class BrushTextureWindow
{
    private static readonly BrushFace[] Faces = Enum.GetValues<BrushFace>();
    private static readonly string[] FaceNames = ["+X", "-X", "+Y", "-Y", "+Z", "-Z"];
    
    private static EditorObjectReference? _selected;
    
    private static BrushFace _face;
    private static Guid _polygon;
    
    private static string _search = "";

    private static bool _open;
    public static bool Open
    {
        get => _open;
        set
        {
            if (value && !_open)
            {
                BrushSliceWindow.Cancel();
                BrushShapeEditor.SetMode(BrushShapeMode.Object);
            }
            _open = value;
        }
    }

    private static GameObject? Current => Selection.Targets.Length == 1 &&
        Selection.Object is { IsDestroyed: false } obj && obj is BrushBox or Brush ? obj : null;

    public static void PickAt(Vector2 mouse, Vector2 screen)
    {
        var camera = Camera.Active;
        if (!GizmoMath.ScreenRay(mouse, screen, camera.GetViewMatrix() * camera.GetProjectionMatrix(),
                out var origin, out var direction)) return;
        GameObject? nearest = null;
        var distance = camera.Far;
        var face = BrushFace.PositiveX;
        var polygon = Guid.Empty;
        foreach (var obj in ProjectShockGL.Core.Game.Instance.World.GetAllObjects(true))
        {
            if (!obj.IsActive || obj.IsDestroyed || !obj.IsEditorVisible) continue;
            if (obj is BrushBox box && RayFace(box, origin, direction, distance, out var hit, out var candidate))
            {
                nearest = box; distance = hit; face = candidate;
            }
            else if (obj is Brush brush && RayFace(brush, origin, direction, distance, out hit, out var id))
            {
                nearest = brush; distance = hit; polygon = id;
            }
        }
        if (nearest == null) return;
        ObjectManipulator.Commit();
        UndoRedo.CommitPending();
        Selection.Object = nearest;
        _selected = EditorObjectReference.Get(nearest);
        _face = face;
        _polygon = polygon;
    }

    public static bool RayFace(Brush brush, Vector3 origin, Vector3 direction, float maxDistance,
        out float distance, out Guid faceId)
    {
        distance = maxDistance;
        faceId = Guid.Empty;
        var data = brush.CaptureData();
        var points = data.Vertices.ToDictionary(v => v.Id, v => brush.Transform.TransformPoint(v.Position));
        foreach (var face in data.Faces)
        {
            var a = points[face.VertexIds[0]];
            for (var i = 1; i < face.VertexIds.Length - 1; i++)
            {
                var edge1 = points[face.VertexIds[i]] - a;
                var edge2 = points[face.VertexIds[i + 1]] - a;
                var cross = Vector3.Cross(direction, edge2);
                var determinant = Vector3.Dot(edge1, cross);
                if (Math.Abs(determinant) < 1e-7f * edge1.Length() * edge2.Length()) continue;
                var relative = origin - a;
                var u = Vector3.Dot(relative, cross) / determinant;
                var q = Vector3.Cross(relative, edge1);
                var v = Vector3.Dot(direction, q) / determinant;
                var t = Vector3.Dot(edge2, q) / determinant;
                if (u < -.00001f || v < -.00001f || u + v > 1.00001f || !float.IsFinite(t) || t < 0 || t > distance) continue;
                distance = t;
                faceId = face.Id;
            }
        }
        return faceId != Guid.Empty;
    }

    public static BrushFaceData Fit(Brush brush, Guid faceId)
    {
        var data = brush.CaptureData();
        var face = data.Faces.Single(f => f.Id == faceId);
        var unit = data with { Faces = data.Faces.Select(f => f.Id == faceId
            ? f with { Settings = f.Settings with { TextureScale = Vector2.One, TextureOffset = Vector2.Zero } } : f).ToArray() };
        var mesh = BrushMesh.Build(unit, brush.Transform.Scale).Single(f => f.FaceId == faceId);
        var uv = Enumerable.Range(0, mesh.Vertices.Length / 8).Select(i => new Vector2(mesh.Vertices[i * 8 + 6], mesh.Vertices[i * 8 + 7])).ToArray();
        var span = new Vector2(uv.Max(p => p.X) - uv.Min(p => p.X), uv.Max(p => p.Y) - uv.Min(p => p.Y));
        if (span.X <= 0 || span.Y <= 0) throw new InvalidDataException("Brush face has no UV area.");
        return face.Settings with { TextureScale = Vector2.One / span, TextureOffset = Vector2.Zero };
    }

    public static void Apply(Brush brush, Guid faceId, BrushFaceData? settings, string field, bool editing = false)
    {
        var data = brush.CaptureData();
        if (!data.Faces.Any(face => face.Id == faceId)) throw new InvalidDataException("The selected Brush face no longer exists.");
        var reference = EditorObjectReference.Get(brush);
        var before = InspectorState.Capture(brush);
        brush.SetData(data with { Faces = data.Faces.Select(face => face.Id == faceId
            ? face with { Settings = settings ?? new BrushFaceData() } : face).ToArray() });
        var after = InspectorState.Capture(brush);
        UndoRedo.RecordEdit(reference, $"Brush face {faceId}: {field}", before, after,
            state => InspectorState.Apply(reference.Current, state), editing);
        EditorLevelManager.RefreshDirty();
    }
    public static bool RayFace(BrushBox brush, Vector3 origin, Vector3 direction, float maxDistance,
        out float distance, out BrushFace face)
    {
        distance = maxDistance;
        face = default;

        if (!Matrix4x4.Invert(brush.Transform.GetModelMatrix(), out var inverse))
        {
            return false;
        }
        
        var localOrigin = Vector3.Transform(origin, inverse);
        var localDirection = Vector3.TransformNormal(direction, inverse);
        
        var half = brush.Size * 0.5f;
        
        var found = false;
        
        foreach (var candidate in Faces)
        {
            var axis = (int)candidate / 2;
            var sign = (int)candidate % 2 == 0 ? 1 : -1;
            
            var o = Axis(localOrigin, axis);
            var d = Axis(localDirection, axis);

            if (MathF.Abs(d) < 1e-8f)
            {
                continue;
            }
            
            var t = (sign * Axis(half, axis) - o) / d;

            if (!float.IsFinite(t) || t < 0 || t > distance)
            {
                continue;
            }
            
            var point = localOrigin + localDirection * t;

            if (MathF.Abs(Axis(point, (axis + 1) % 3)) > Axis(half, (axis + 1) % 3) + 0.00001f ||
                MathF.Abs(Axis(point, (axis + 2) % 3)) > Axis(half, (axis + 2) % 3) + 0.00001f)
            {
                continue;
            }
            
            found = true;
            
            distance = t;
            face = candidate;
        }
        
        return found;
    }

    public static BrushFaceData Fit(BrushBox brush, BrushFace face)
    {
        var size = Vector3.Abs(brush.Size * brush.Transform.Scale);
        
        var span = face switch
        {
            BrushFace.PositiveX or BrushFace.NegativeX => new Vector2(size.Z, size.Y),
            BrushFace.PositiveY or BrushFace.NegativeY => new Vector2(size.X, size.Z),
            BrushFace.PositiveZ or BrushFace.NegativeZ => new Vector2(size.X, size.Y),
            _ => throw new ArgumentOutOfRangeException(nameof(face))
        };
        
        return Settings(brush, face) with { TextureScale = Vector2.One / span, TextureOffset = Vector2.Zero };
    }

    public static void Apply(BrushBox brush, BrushFace face, BrushFaceData? settings, string field, bool editing = false)
    {
        var reference = EditorObjectReference.Get(brush);
        var before = InspectorState.Capture(brush);
        
        brush.SetFace(face, settings);
        
        var after = InspectorState.Capture(brush);
        
        UndoRedo.RecordEdit(reference, $"Brush face {face}: {field}", before, after,
            state => InspectorState.Apply(reference.Current, state), editing);
        
        EditorLevelManager.RefreshDirty();
    }

    private static BrushFaceData Settings(BrushBox brush, BrushFace face)
    {
        return brush.Faces.TryGetValue(face, out var settings) ? settings : new BrushFaceData();
    }

    public static void Draw(Vector2 screen, Vector2 sceneMin, Vector2 sceneMax)
    {
        if (!Open) return;
        var open = Open;
        ImGui.SetNextWindowSize(new Vector2(430, 460), ImGuiCond.FirstUseEver);
        var visible = ImGui.Begin("Texture", ref open);
        Open = open;
        if (!open) UndoRedo.CommitPending();
        var brush = Current;
        if (visible)
        {
            ImGui.TextWrapped("Click a BrushBox or Brush face in SceneView to edit its texture.");
            if (brush == null) ImGui.TextUnformatted("Select one BrushBox or Brush.");
            else
            {
                var reference = EditorObjectReference.Get(brush);
                if (_selected != reference)
                {
                    UndoRedo.CommitPending();
                    _selected = reference;
                    _face = BrushFace.PositiveZ;
                    _polygon = brush is Brush convex ? convex.CaptureData().Faces[0].Id : Guid.Empty;
                }
                ImGui.TextUnformatted(brush.Name);
                if (brush is BrushBox)
                {
                    var index = (int)_face;
                    if (ImGui.Combo("Face", ref index, FaceNames, FaceNames.Length))
                    {
                        UndoRedo.CommitPending();
                        _face = Faces[index];
                    }
                }
                else
                {
                    var faces = ((Brush)brush).CaptureData().Faces;
                    var index = Array.FindIndex(faces, face => face.Id == _polygon);
                    if (index < 0) { UndoRedo.CommitPending(); index = 0; _polygon = faces[0].Id; }
                    var names = faces.Select((face, i) => $"Face {i + 1} ({face.VertexIds.Length} vertices)").ToArray();
                    if (ImGui.Combo("Face", ref index, names, names.Length))
                    {
                        UndoRedo.CommitPending();
                        _polygon = faces[index].Id;
                    }
                }
                DrawSettings(brush);
            }
        }
        ImGui.End();
        if (Open && brush != null) DrawOutline(brush, screen, sceneMin, sceneMax);
    }

    private static BrushFaceData Settings(GameObject brush) => brush is BrushBox box ? Settings(box, _face) :
        ((Brush)brush).CaptureData().Faces.Single(face => face.Id == _polygon).Settings;
    private static string Texture(GameObject brush) => brush is BrushBox box ? box.TextureName : ((Brush)brush).CaptureData().Texture;
    private static TextureFormat Format(GameObject brush) => brush is BrushBox box ? box.TextureFormat : ((Brush)brush).CaptureData().TextureFormat;
    private static Vector2 Scale(GameObject brush) => brush is BrushBox box ? new(box.TextureScale) : ((Brush)brush).CaptureData().TextureScale;
    private static SurfaceMode Surface(GameObject brush) => brush is BrushBox box ? box.SurfaceMode : ((Brush)brush).CaptureData().SurfaceMode;
    private static float Cutoff(GameObject brush) => brush is BrushBox box ? box.AlphaCutoff : ((Brush)brush).CaptureData().AlphaCutoff;
    private static void ApplySelected(GameObject brush, BrushFaceData? settings, string field, bool editing = false)
    {
        if (brush is BrushBox box) Apply(box, _face, settings, field, editing);
        else Apply((Brush)brush, _polygon, settings, field, editing);
    }
    private static void DrawSettings(GameObject brush)
    {
        var settings = Settings(brush);
        var inherit = settings.Texture == null && settings.TextureFormat == null;
        
        if (ImGui.Checkbox("Use brush texture", ref inherit))
        {
            ApplySelected(brush, settings with
            {
                Texture = inherit ? null : Texture(brush),
                TextureFormat = inherit ? null : Format(brush)
            }, "Texture");
            
            settings = Settings(brush);
        }
        
        var texture = settings.Texture ?? Texture(brush);
        var format = settings.TextureFormat ?? Format(brush);
        
        if (ImGui.BeginCombo("Texture", $"{texture} ({format})"))
        {
            ImGui.InputTextWithHint("##search", "Search textures...", ref _search, 256);

            if ("WhitePixel".Contains(_search.Trim(), StringComparison.OrdinalIgnoreCase) &&
                ImGui.Selectable("WhitePixel", texture == "WhitePixel"))
            {
                ApplySelected(brush, settings with { Texture = "WhitePixel", TextureFormat = TextureFormat.Jpeg }, "Texture");
            }
            
            var directory = Path.Combine(Content.Path, "Textures");
            var files = Directory.Exists(directory)
                ? Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                    .Where(path => Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg")
                    .Select(path => Path.GetRelativePath(directory, path).Replace('\\', '/')).ToArray() : [];
            
            AssetFolders.Draw(files, _search,
                path => path[..^Path.GetExtension(path).Length] == texture &&
                    (Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase) ? TextureFormat.Png : TextureFormat.Jpeg) == format,
                path => Editor.Execute(() =>
                {
                    var extension = Path.GetExtension(path);
                    
                    var name = path[..^extension.Length];
                    var selectedFormat = extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ? TextureFormat.Png : TextureFormat.Jpeg;
                    
                    _ = Content.LoadTexture(name, selectedFormat) ?? throw new FileNotFoundException(path);
                    ApplySelected(brush, Settings(brush) with { Texture = name, TextureFormat = selectedFormat }, "Texture");
                }));
            
            ImGui.EndCombo();
        }
        
        settings = Settings(brush);
        
        var useScale = settings.TextureScale == null;
        
        if (ImGui.Checkbox("Use brush UV scale", ref useScale))
        {
            ApplySelected(brush, settings with { TextureScale = useScale ? null : Scale(brush) }, "Scale");
            settings = Settings(brush);
        }
        
        var scale = settings.TextureScale ?? Scale(brush);

        if (ImGui.DragFloat2("UV scale", ref scale, 0.01f, 0.000001f, float.MaxValue, "%.4f"))
        {
            ApplySelected(brush, settings with { TextureScale = Vector2.Max(scale, new Vector2(0.000001f)) }, "Scale", ImGui.IsItemActive());
        }

        if (ImGui.IsItemDeactivated())
        {
            UndoRedo.CommitPending();
        }
        
        settings = Settings(brush);
        
        var offset = settings.TextureOffset;

        if (ImGui.DragFloat2("UV offset", ref offset, 0.01f))
        {
            ApplySelected(brush, settings with { TextureOffset = offset }, "Offset", ImGui.IsItemActive());
        }

        if (ImGui.IsItemDeactivated())
        {
            UndoRedo.CommitPending();
        }
        
        ImGui.TextDisabled("Scale = repeats per world unit");

        if (ImGui.Button("Fit"))
        {
            ApplySelected(brush, brush is BrushBox box ? Fit(box, _face) : Fit((Brush)brush, _polygon), "Fit");
        }
        
        ImGui.SameLine();

        if (ImGui.Button("Reset face"))
        {
            ApplySelected(brush, null, "Reset");
        }

        ImGui.Separator();
        settings = Settings(brush);
        var inheritSurface = settings.SurfaceMode == null && settings.AlphaCutoff == null;
        if (ImGui.Checkbox("Use brush surface", ref inheritSurface))
        {
            ApplySelected(brush, settings with
            {
                SurfaceMode = inheritSurface ? null : Surface(brush),
                AlphaCutoff = inheritSurface ? null : Cutoff(brush)
            }, "Surface");
            settings = Settings(brush);
        }
        var mode = (int)(settings.SurfaceMode ?? Surface(brush));
        if (ImGui.Combo("SurfaceMode", ref mode, new[] { "Opaque", "Cutout", "Transparent" }, 3))
        {
            ApplySelected(brush, settings with { SurfaceMode = (SurfaceMode)mode }, "SurfaceMode");
            settings = Settings(brush);
        }
        if ((SurfaceMode)mode == SurfaceMode.Cutout)
        {
            var cutoff = settings.AlphaCutoff ?? Cutoff(brush);
            if (ImGui.DragFloat("AlphaCutoff", ref cutoff, 0.01f, 0, 1))
                ApplySelected(brush, settings with { AlphaCutoff = Math.Clamp(cutoff, 0, 1) }, "AlphaCutoff", ImGui.IsItemActive());
            if (ImGui.IsItemDeactivated()) UndoRedo.CommitPending();
        }
        settings = Settings(brush);
        var noDraw = settings.NoDraw;
        if (ImGui.Checkbox("NoDraw (game only)", ref noDraw))
            ApplySelected(brush, settings with { NoDraw = noDraw }, "NoDraw");
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Visible in the editor; excluded from game drawing. Collision and baked light blocking are preserved.");    }

    private static void DrawOutline(GameObject brush, Vector2 screen, Vector2 sceneMin, Vector2 sceneMax)
    {
        Vector3[] local;
        if (brush is BrushBox box)
        {
            var mesh = BrushBoxMesh.Build(box.Size, box.Transform.Scale, box.TextureScale);
            local = Enumerable.Range(0, 4).Select(i =>
            {
                var at = ((int)_face * 4 + i) * 8;
                return new Vector3(mesh.Vertices[at], mesh.Vertices[at + 1], mesh.Vertices[at + 2]);
            }).ToArray();
        }
        else
        {
            var data = ((Brush)brush).CaptureData();
            var face = data.Faces.FirstOrDefault(face => face.Id == _polygon);
            if (face == null) return;
            var positions = data.Vertices.ToDictionary(v => v.Id, v => v.Position);
            local = face.VertexIds.Select(id => positions[id]).ToArray();
        }
        var vp = Camera.Active.GetViewMatrix() * Camera.Active.GetProjectionMatrix();
        var points = new Vector2[local.Length];
        for (var i = 0; i < local.Length; i++)
            if (!GizmoMath.Project(brush.Transform.TransformPoint(local[i]), vp, screen, out points[i])) return;
        var draw = ImGui.GetBackgroundDrawList();
        draw.PushClipRect(sceneMin, sceneMax, true);
        var color = ImGui.GetColorU32(new Vector4(1, .8f, .15f, 1));
        for (var i = 0; i < points.Length; i++) draw.AddLine(points[i], points[(i + 1) % points.Length], color, 2);
        draw.PopClipRect();
    }
    private static float Axis(Vector3 value, int axis)
    {
        return axis == 0 ? value.X : axis == 1 ? value.Y : value.Z;
    }
}
