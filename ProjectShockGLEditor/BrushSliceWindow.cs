using System.Numerics;
using ImGuiNET;
using ProjectShockGL.Core;
using ProjectShockGL.Rendering;

namespace ProjectShockGLEditor;

internal static class BrushSliceWindow
{
    private static EditorObjectReference? _target;

    private static Vector3 _point;
    private static Vector3 _normal = Vector3.UnitX;
    
    private static BrushData? _negative;
    private static BrushData? _positive;
    private static BrushData? _inserted;
    internal static BrushSliceMode Mode { get; set; } = BrushSliceMode.Split;
    internal static bool KeepPositive { get; set; }
    
    private static string? _error;
    
    private static bool _pick;
    private static bool _line;
    private static bool _lineDragging;
    private static bool _lineValid;

    private static Vector2 _lineStart;
    private static Vector2 _lineEnd;
    private static Vector2 _lineScreen;
    
    private static Matrix4x4 _lineViewProjection;

    private static Vector3 _linePoint;
    private static Vector3 _lineNormal;
    
    private static string? _pickError;
    
    private static readonly List<Vector3> Picked = [];
    
    internal static bool IsDrawingLine => _line;
    internal static bool IsDragging => _lineDragging;
    internal static bool IsPicking => _pick;
    internal static bool Open { get; private set; }
    internal static string Hint => _line ? "Slice: drag a cut line | Ctrl: snap | Esc: cancel line" : _pick ? $"Slice: pick 3 surface points ({Picked.Count}/3) | Backspace: undo point | Esc: cancel points" : "Slice: preview plane | Apply in Slice window | Esc: cancel";

    internal static void Show()
    {
        if (Selection.Targets.Length != 1 || Selection.Object is not Brush brush)
        {
            return;
        }
        
        ObjectManipulator.Commit();
        UndoRedo.CommitPending();
        
        BrushShapeEditor.SetMode(BrushShapeMode.Object);
        BrushTextureWindow.Open = false;
        
        _target = EditorObjectReference.Get(brush);
        
        CancelLine();
        var bounds = brush.GetLocalBounds();
        
        _point = (bounds.min + bounds.max) * .5f;
        _normal = Vector3.UnitX;
        
        Picked.Clear();
        
        _pick = false;
        
        Open = true;
        if (Camera.Active.Orthographic) BeginLine();
    }

    internal static void BeginLine()
    {
        if (!Open || !Camera.Active.Orthographic)
        {
            return;
        }
        
        CancelPicking();
        
        _line = true;
        _lineDragging = false;
        _lineValid = false;

        _pickError = null;
    }

    internal static void CancelLine()
    {
        _line = false;
        _lineDragging = false;
        _lineValid = false;

        _inserted = null;
        _negative = null;
        _positive = null;
        _pickError = null;
    }

    // Both screen points are projected onto a view-facing plane through the brush centre.
    // Their depth is arbitrary: the resulting cut plane extends along the view direction.
    internal static (Vector3 Point, Vector3 Normal) PlaneFromLine(Brush brush, Vector2 start, Vector2 end,
        Vector2 screen, Matrix4x4 vp, Vector3 forward, bool snap)
    {
        if (Vector2.DistanceSquared(start, end) < 16)
        {
            throw new InvalidDataException("Draw a longer cut line.");
        }
        
        var bounds = brush.GetLocalBounds();
        var centre = brush.Transform.TransformPoint((bounds.min + bounds.max) * .5f);

        if (!GizmoMath.ScreenRay(start, screen, vp, out var a, out var ad) ||
            !GizmoMath.ScreenRay(end, screen, vp, out var b, out var bd) ||
            !GizmoMath.RayPlane(a, ad, centre, forward, out var first) ||
            !GizmoMath.RayPlane(b, bd, centre, forward, out var second) ||
            !Matrix4x4.Invert(brush.Transform.GetModelMatrix(), out var inverse))
        {
            throw new InvalidDataException("Cannot construct the slice plane in this view.");
        }
        
        if (snap)
        {
            Vector3 Snap(Vector3 p) => new(GizmoMath.Snap(p.X, SceneGrid.Step),
                GizmoMath.Snap(p.Y, SceneGrid.Step), GizmoMath.Snap(p.Z, SceneGrid.Step));
            first = Snap(first); second = Snap(second);
        }
        
        var point = Vector3.Transform(first, inverse);
        var direction = Vector3.TransformNormal(second - first, inverse);
        
        var depth = Vector3.TransformNormal(forward, inverse);
        var normal = Vector3.Cross(Vector3.Normalize(direction), Vector3.Normalize(depth));

        if (!float.IsFinite(normal.LengthSquared()) || normal.LengthSquared() < 1e-12f)
        {
            throw new InvalidDataException("The cut line is too short after snapping.");
        }
        
        return (point, Vector3.Normalize(normal));
    }

    private static void DrawLineInput(Brush brush, Vector2 screen, bool allowInput)
    {
        if (!_line)
        {
            return;
        }
        
        var camera = Camera.Active;
        var vp = camera.GetViewMatrix() * camera.GetProjectionMatrix();
        
        if (!camera.Orthographic || (_lineDragging && (vp != _lineViewProjection || screen != _lineScreen)))
        {
            CancelLine();
            return;
        }
        
        if (!_lineDragging && allowInput && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            _lineStart = _lineEnd = ImGui.GetIO().MousePos;
            _lineViewProjection = vp;
            _lineScreen = screen;
            _lineDragging = true;
        }

        if (!_lineDragging)
        {
            return;
        }
        
        _lineEnd = ImGui.GetIO().MousePos;
        
        try
        {
            var plane = PlaneFromLine(brush, _lineStart, _lineEnd, screen, vp, camera.Transform.Forward,
                ObjectManipulator.SnapEnabled || ObjectManipulator.TemporarySnap);
            var split = BrushSlice.Split(brush.CaptureData(), plane.Point, plane.Normal);
           
            _linePoint = plane.Point;
            _lineNormal = plane.Normal;

            SetPreview(brush, split);

            _lineValid = true;
            _pickError = null;
        }
        catch (InvalidDataException error)
        {
            _lineValid = false;
            _inserted = null;
            _negative = null; 
            _positive = null;
            _pickError = error.Message;
        }
        
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            _lineDragging = false;
            
            if (_lineValid)
            {
                _point = _linePoint; 
                _normal = _lineNormal;
                _line = false;
                _pickError = null;
            }
        }
    }

    internal static void BeginPicking()
    {
        CancelLine();
        Picked.Clear();
        
        _pickError = null;
        _pick = true;
    }

    internal static void CancelPicking()
    {
        Picked.Clear();
        
        _pickError = null;
        _pick = false;
    }

    internal static bool AddPoint(Vector3 point)
    {
        if (!_pick || _target?.Current is not Brush brush)
        {
            return false;
        }
        
        if (Picked.Any(p => Vector3.DistanceSquared(p, point) < 1e-12f))
        {
            _pickError = "Choose a different point.";
            return false;
        }
        
        Picked.Add(point);
        
        _pickError = null;

        if (Picked.Count < 3)
        {
            return true;
        }
        
        var normal = Vector3.Cross(Picked[1] - Picked[0], Picked[2] - Picked[0]);
        
        try
        {
            var result = BrushSlice.Split(brush.CaptureData(), Picked[0], normal);
            
            _point = Picked[0];
            
            _normal = normal;
            
            SetPreview(brush, result);
            
            _error = null;
            
            CancelPicking();
            
            return true;
        }
        catch (InvalidDataException)
        {
            Picked.RemoveAt(2);
            
            _pickError = "The points must define a plane crossing the brush. Choose another third point.";
            
            return false;
        }
    }

    internal static void Cancel()
    {
        CancelPicking();
        CancelLine();
        
        Open = false;
        
        _inserted = null;

        _negative = null;
        _positive = null;
        
        Picked.Clear();
        
        _pick = false;
    }

    internal static bool DrawScene(Vector2 screen, Vector2 min, Vector2 max, bool allowInput)
    {
        if (!Open)
        {
            return false;
        }
        
        if (_target?.Current is not Brush { IsDestroyed: false, IsEditorVisible: true } brush ||
            Selection.Targets.Length != 1 || Selection.Object != brush)
        {
            Cancel();
            
            return false;
        }

        if (ImGui.IsKeyPressed(ImGuiKey.Escape, false))
        {
            if (_line)
            {
                CancelLine();
            }
            else if (_pick)
            {
                CancelPicking();
            }
            else
            {
                Cancel();
            }

            return true;
        }

        if (_pick && ImGui.IsKeyPressed(ImGuiKey.Backspace, false) && Picked.Count > 0)
        {
            Picked.RemoveAt(Picked.Count - 1);
            _pickError = null;
        }
        
        if (_pick && allowInput && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            var camera = Camera.Active;
            
            if (GizmoMath.ScreenRay(ImGui.GetIO().MousePos, screen,
                    camera.GetViewMatrix() * camera.GetProjectionMatrix(), out var origin, out var direction) &&
                BrushTextureWindow.RayFace(brush, origin, direction, camera.Far, out var distance, out _))
            {
                AddPoint(brush.Transform.InverseTransformPoint(origin + direction * distance));
            }
        }

        DrawLineInput(brush, screen, allowInput);

        var vp = Camera.Active.GetViewMatrix() * Camera.Active.GetProjectionMatrix();
        
        var draw = ImGui.GetBackgroundDrawList();
        draw.PushClipRect(min, max, true);

        if (!_lineDragging && float.IsFinite(_normal.LengthSquared()) && _normal.LengthSquared() > 1e-12f)
        {
            var normal = Vector3.Normalize(_normal);
            var u = Vector3.Normalize(Vector3.Cross(Math.Abs(normal.Y) < .9f ? Vector3.UnitY : Vector3.UnitX, normal));
            var v = Vector3.Cross(normal, u);
            var bounds = brush.GetLocalBounds();
            var radius = (bounds.max - bounds.min).Length() * .6f;
            var corners = new[]
            {
                _point + (u + v) * radius, _point + (-u + v) * radius, _point + (-u - v) * radius,
                _point + (u - v) * radius
            };
            
            for (var i = 0; i < 4; i++)
            {
                if (GizmoMath.Project(brush.Transform.TransformPoint(corners[i]), vp, screen, out var a) &&
                    GizmoMath.Project(brush.Transform.TransformPoint(corners[(i + 1) % 4]), vp, screen, out var b))
                {
                    draw.AddLine(a, b, 0xFF55FFFF, 2);
                }
            }
        }

        if (_negative != null && _positive != null)
        {
            if (Mode == BrushSliceMode.InsertVertices && _inserted != null)
            {
                Edges(_inserted, 0xFF55DDFF);
                var original = brush.CaptureData().Vertices.Select(v => v.Id).ToHashSet();
                foreach (var vertex in _inserted.Vertices.Where(v => !original.Contains(v.Id)))
                    if (GizmoMath.Project(brush.Transform.TransformPoint(vertex.Position), vp, screen, out var p))
                        draw.AddCircleFilled(p, 4, 0xFF55FFFF);
            }
            else if (Mode == BrushSliceMode.Clip)
            {
                Edges(_negative, KeepPositive ? 0xFF5555FFu : 0xFF66DD66u);
                Edges(_positive, KeepPositive ? 0xFF66DD66u : 0xFF5555FFu);
            }
            else
            {
                Edges(_negative, 0xFF66DD66);
                Edges(_positive, 0xFFFFAA66);
            }
        }
        if (_lineDragging)
        {
            draw.AddLine(_lineStart, _lineEnd, _lineValid ? 0xFF55FFFFu : 0xFF5555FFu, 2);
            draw.AddCircleFilled(_lineStart, 4, 0xFF55FFFF);
            draw.AddCircleFilled(_lineEnd, 4, 0xFF55FFFF);
        }
        
        foreach (var point in Picked)
        {
            if (GizmoMath.Project(brush.Transform.TransformPoint(point), vp, screen, out var p))
            {
                draw.AddCircleFilled(p, 5, 0xFF55FFFF);
            }
        }
        
        draw.PopClipRect();
        
        return true;

        void Edges(BrushData data, uint color)
        {
            var positions = data.Vertices.ToDictionary(v => v.Id, v => brush.Transform.TransformPoint(v.Position));
            
            foreach (var face in data.Faces)
            {
                for (var i = 0; i < face.VertexIds.Length; i++)
                {
                    if (GizmoMath.Project(positions[face.VertexIds[i]], vp, screen, out var a) &&
                        GizmoMath.Project(positions[face.VertexIds[(i + 1) % face.VertexIds.Length]], vp, screen,
                            out var b))
                    {
                        draw.AddLine(a, b, color, 1.5f);
                    }
                }
            }
        }
    }

    private static void SetPreview(Brush brush, (BrushData Negative, BrushData Positive) split)
    {
        _negative = split.Negative;
        _positive = split.Positive;
        _inserted = Mode == BrushSliceMode.InsertVertices
            ? BrushSlice.InsertVertices(brush.CaptureData(), split, brush.Transform.Scale) : null;
    }

    internal static Brush[] Apply()
    {
        if (!Open || _target?.Current is not Brush { IsDestroyed: false } brush || _pick || _line || _lineDragging)
        {
            throw new InvalidOperationException("Finish defining the slice plane before applying it.");
        }

        var result = SceneObjects.Slice(brush, _point, _normal, Mode, KeepPositive);

        Cancel();

        return result;
    }
    internal static void Draw()
    {
        if (!Open || _target?.Current is not Brush { IsDestroyed: false } brush)
        {
            Cancel();
            
            return;
        }

        var open = Open;
        
        ImGui.SetNextWindowSize(new Vector2(430, 350), ImGuiCond.FirstUseEver);
        
        var visible = ImGui.Begin("Slice Brush", ref open);

        if (!open)
        {
            Cancel();
        }
        
        if (visible && Open)
        {
            ImGui.TextUnformatted(brush.Name);
            
            var mode = (int)Mode;
            if (ImGui.Combo("Mode", ref mode, "Split\0Insert Vertices\0Clip\0")) Mode = (BrushSliceMode)mode;
            if (Mode == BrushSliceMode.Clip)
            {
                var keep = KeepPositive ? 1 : 0;
                if (ImGui.Combo("Keep side", ref keep, "Negative\0Positive\0")) KeepPositive = keep == 1;
                ImGui.SameLine();
                if (ImGui.Button("Swap Side")) KeepPositive = !KeepPositive;
                ImGui.TextColored(new Vector4(.4f,.9f,.4f,1), "Green: keep");
                ImGui.SameLine(); ImGui.TextColored(new Vector4(1,.35f,.35f,1), "Red: remove");
            }
            else ImGui.TextDisabled(Mode == BrushSliceMode.Split ? "Green / Blue: two separate brushes" : "Yellow: new surface edges and vertices; one brush");
            ImGui.TextDisabled("Plane in Brush local coordinates");
            
            ImGui.BeginDisabled(_pick || _line);
            ImGui.DragFloat3("Point", ref _point, .05f);
            ImGui.DragFloat3("Normal", ref _normal, .02f);

            if (ImGui.Button("X"))
            {
                _normal = Vector3.UnitX;
            }
            
            ImGui.SameLine();

            if (ImGui.Button("Y"))
            {
                _normal = Vector3.UnitY;
            }
            
            ImGui.SameLine();

            if (ImGui.Button("Z"))
            {
                _normal = Vector3.UnitZ;
            }
            
            ImGui.SameLine();
            
            if (ImGui.Button("Center"))
            {
                var b = brush.GetLocalBounds();
                _point = (b.min + b.max) * .5f;
            }

            ImGui.EndDisabled();
            
            if (Camera.Active.Orthographic || _line)
            {
                if (ImGui.Button(_line ? "Cancel line drawing" : "Draw cut line"))
                {
                    if (_line)
                    {
                        CancelLine();
                    }
                    else
                    {
                        BeginLine();
                    }
                }
            }
            if (_pick || !Camera.Active.Orthographic)
            {
                if (ImGui.Button(_pick ? "Cancel point picking" : "Pick 3 surface points"))
                {
                    if (_pick)
                    {
                        CancelPicking();
                    }
                    else
                    {
                        BeginPicking();
                    }
                }
            }
            
            if (_pick)
            {
                ImGui.SameLine();
                ImGui.BeginDisabled(Picked.Count == 0);
                
                if (ImGui.Button("Undo last point"))
                {
                    Picked.RemoveAt(Picked.Count - 1);
                    _pickError = null;
                }
                
                ImGui.EndDisabled();
                ImGui.TextUnformatted($"Points: {Picked.Count}/3. Esc cancels picking and keeps this window open.");

                if (_pickError != null)
                {
                    ImGui.TextWrapped(_pickError);
                }
            }

            if (_line && _pickError != null)
            {
                ImGui.TextWrapped(_pickError);
            }
            
            if (!_lineDragging)
            {
                try
                {
                    var result = BrushSlice.Split(brush.CaptureData(), _point, _normal);
                    
                    SetPreview(brush, result);
                    
                    _error = null;
                }
                catch (InvalidDataException error)
                {
                    _inserted = null;
                    _negative = null;
                    _positive = null;
                    
                    _error = error.Message;
                }
            }

            if (_error != null)
            {
                ImGui.TextWrapped(_error);
            }
            
            ImGui.TextWrapped(
                "Original faces keep their settings. Cut faces use the brush texture and surface settings.");
            
            ImGui.BeginDisabled(_negative == null || _pick || _line);
            
            if (ImGui.Button("Apply"))
            {
                Editor.Execute(() => Apply());
            }

            ImGui.EndDisabled();
            ImGui.SameLine();

            if (ImGui.Button("Cancel"))
            {
                Cancel();
            }
        }

        ImGui.End();
    }
}
