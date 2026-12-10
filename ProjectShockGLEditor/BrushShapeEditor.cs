using System.Numerics;
using ImGuiNET;
using ProjectShockGL.Core;
using ProjectShockGL.Rendering;

namespace ProjectShockGLEditor;

internal enum BrushShapeMode { Object, Vertices, Faces }

internal static class BrushShapeEditor
{
    private static readonly HashSet<Guid> Selected = [];
    private static readonly List<Guid> SelectionOrder = [];
    private static Vector3[] _dragAxes = [];
    
    private static BrushShapeMode _mode;
    private static Brush? _owner;
    
    private static Brush? _drag;
    private static BrushData? _before;
    
    private static Guid[] _moving = [];

    private static Vector3 _pivot;
    private static Vector3 _axis;
    private static Vector3 _plane;
    
    private static float _offset;
    
    private static Matrix4x4 _inverse;
    
    private static readonly Vector3[] Axes = [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ];
    private static readonly uint[] Colors = [0xFF5555EF, 0xFF65CF65, 0xFFFFAA55];
    
    internal static bool IsDragging => _drag != null;
    internal static string? Error { get; private set; }
    internal static BrushShapeMode Mode => _mode;

    internal static void SetMode(BrushShapeMode mode)
    {
        ObjectManipulator.Commit();
        UndoRedo.CommitPending();
        
        _mode = mode;
        _owner = Selection.Objects.Length == 1 ? Selection.Object as Brush : null;
        
        ClearSelection();
        Error = null;

        if (mode != BrushShapeMode.Object)
        {
            BrushTextureWindow.Open = false;
        }
    }

    internal static void Select(Brush brush, Guid id, bool additive = false)
    {
        Commit();

        if (_owner != brush)
        {
            _owner = brush; 
            ClearSelection();
        }
        
        var valid = _mode == BrushShapeMode.Vertices
            ? brush.CaptureData().Vertices.Any(vertex => vertex.Id == id)
            : brush.CaptureData().Faces.Any(face => face.Id == id);

        if (!valid)
        {
            return;
        }

        if (!additive)
        {
            ClearSelection();
        }

        if (Selected.Add(id)) SelectionOrder.Add(id);
        else if (additive)
        {
            Selected.Remove(id);
            SelectionOrder.Remove(id);
        }
        Error = null;
    }

    private static void ClearSelection()
    {
        Selected.Clear();
        SelectionOrder.Clear();
    }

    internal static Vector3[] GetAxes(Brush brush, BrushData? data = null)
    {
        if (!ObjectManipulator.Local) return Axes.ToArray();
        if (_mode != BrushShapeMode.Faces)
            return Axes.Select(axis => Vector3.Transform(axis, brush.Transform.Rotation)).ToArray();
        data ??= brush.CaptureData();
        var points = data.Vertices.ToDictionary(vertex => vertex.Id, vertex => brush.Transform.TransformPoint(vertex.Position));
        var mirror = (brush.Transform.Scale.X < 0) ^ (brush.Transform.Scale.Y < 0) ^ (brush.Transform.Scale.Z < 0);
        var normals = new Dictionary<Guid, (double X, double Y, double Z)>();
        double sumX = 0, sumY = 0, sumZ = 0, totalArea = 0;
        foreach (var face in data.Faces.Where(face => Selected.Contains(face.Id)))
        {
            var origin = points[face.VertexIds[0]];
            double x = 0, y = 0, z = 0;
            for (var i = 1; i < face.VertexIds.Length - 1; i++)
            {
                var a = points[face.VertexIds[i]];
                var b = points[face.VertexIds[i + 1]];
                var ax = (double)a.X - origin.X; var ay = (double)a.Y - origin.Y; var az = (double)a.Z - origin.Z;
                var bx = (double)b.X - origin.X; var by = (double)b.Y - origin.Y; var bz = (double)b.Z - origin.Z;
                x += ay * bz - az * by; y += az * bx - ax * bz; z += ax * by - ay * bx;
            }
            if (mirror) { x = -x; y = -y; z = -z; }
            var area = Math.Sqrt(x * x + y * y + z * z);
            if (area <= 0 || !double.IsFinite(area)) continue;
            normals[face.Id] = (x, y, z);
            sumX += x; sumY += y; sumZ += z; totalArea += area;
        }
        var length = Math.Sqrt(sumX * sumX + sumY * sumY + sumZ * sumZ);
        if (length <= totalArea * 1e-6 || totalArea == 0)
        {
            var last = SelectionOrder.LastOrDefault(normals.ContainsKey);
            if (!normals.TryGetValue(last, out var fallback))
                return Axes.Select(axis => Vector3.Transform(axis, brush.Transform.Rotation)).ToArray();
            (sumX, sumY, sumZ) = fallback;
            length = Math.Sqrt(sumX * sumX + sumY * sumY + sumZ * sumZ);
        }
        var normal = new Vector3((float)(sumX / length), (float)(sumY / length), (float)(sumZ / length));
        var reference = Vector3.Transform(Vector3.UnitX, brush.Transform.Rotation);
        var tangent = reference - normal * Vector3.Dot(reference, normal);
        if (tangent.LengthSquared() < 1e-6f)
        {
            reference = Vector3.Transform(Vector3.UnitY, brush.Transform.Rotation);
            tangent = reference - normal * Vector3.Dot(reference, normal);
        }
        tangent = Vector3.Normalize(tangent);
        return [tangent, Vector3.Normalize(Vector3.Cross(normal, tangent)), normal];
    }

    private static Guid[] Moving(BrushData data)
    {
        return _mode == BrushShapeMode.Vertices
            ? data.Vertices.Where(vertex => Selected.Contains(vertex.Id)).Select(vertex => vertex.Id).ToArray()
            : data.Faces.Where(face => Selected.Contains(face.Id)).SelectMany(face => face.VertexIds).Distinct()
                .ToArray();
    }

    internal static bool BeginDrag(Brush brush, Vector3 worldAxis, Vector2 mouse, Vector3 forward, Matrix4x4 vp, Vector2 screen)
    {
        var data = brush.CaptureData();
        var ids = Moving(data);

        if (ids.Length == 0 || !Matrix4x4.Invert(brush.Transform.GetModelMatrix(), out var inverse))
        {
            return false;
        }
        
        var axis = Vector3.Normalize(worldAxis);
        var plane = forward - axis * Vector3.Dot(forward, axis);

        if (!float.IsFinite(axis.X) || plane.LengthSquared() < 1e-6f)
        {
            return false;
        }
        
        var pivot = ids.Aggregate(Vector3.Zero, (sum, id) => sum + brush.Transform.TransformPoint(data.Vertices.Single(vertex => vertex.Id == id).Position)) / ids.Length;
        plane = Vector3.Normalize(plane);

        if (!GizmoMath.ScreenRay(mouse, screen, vp, out var origin, out var direction) ||
            !GizmoMath.RayPlane(origin, direction, pivot, plane, out var hit))
        {
            return false;
        }
        
        ObjectManipulator.Commit();
        UndoRedo.CommitPending();
        
        _dragAxes = GetAxes(brush, data);
        _owner = brush;
        _drag = brush;
        
        _before = data; 
        _moving = ids;
        _axis = axis; 
        _plane = plane; 
        _pivot = pivot; 
        _inverse = inverse;
        
        _offset = Vector3.Dot(hit - pivot, axis);
        
        Error = null;
        
        return true;
    }

    // Rebuild each candidate from the drag's original geometry, never from the preceding frame.
    internal static bool ApplyDelta(Vector3 worldDelta)
    {
        if (_drag == null || _before == null)
        {
            return false;
        }
        
        var delta = Vector3.TransformNormal(worldDelta, _inverse);
        var ids = _moving.ToHashSet();
        
        var candidate = _before with
        {
            Vertices = _before.Vertices.Select(vertex => ids.Contains(vertex.Id)
                ? vertex with { Position = vertex.Position + delta } : vertex).ToArray()
        };

        try
        {
            candidate = BrushHull.Rebuild(_before, candidate.Vertices);
        }
        catch (InvalidDataException error)
        {
            Error = error.Message; 
            return false;
        }
        
        _drag.SetData(candidate);
        
        Error = null;
        return true;
    }

    internal static void ApplyDrag(Vector2 mouse, Matrix4x4 vp, Vector2 screen, bool snap)
    {
        if (_drag == null || !GizmoMath.ScreenRay(mouse, screen, vp, out var origin, out var direction) ||
            !GizmoMath.RayPlane(origin, direction, _pivot, _plane, out var hit))
        {
            return;
        }
        
        var distance = Vector3.Dot(hit - _pivot, _axis) - _offset;

        if (snap)
        {
            distance = GizmoMath.Snap(distance, SceneGrid.Step);
        }
        
        ApplyDelta(_axis * distance);
    }

    internal static void Cancel()
    {
        if (_drag is { IsDestroyed: false } && _before != null)
        {
            _drag.SetData(_before);
        }
        
        _drag = null; 
        _before = null; 
        
        Error = null;
    }

    internal static void Commit()
    {
        if (_drag == null || _before == null)
        {
            return;
        }
        
        var brush = _drag; 
        var before = _before;
        
        _drag = null; 
        _before = null; 
        
        Error = null;

        if (brush.IsDestroyed)
        {
            return;
        }
        
        var after = brush.CaptureData();

        if (before.Vertices.SequenceEqual(after.Vertices))
        {
            return;
        }
        
        var reference = EditorObjectReference.Get(brush);
        
        UndoRedo.Register(new PropertyChangeAction<BrushData>(data =>
        {
            if (reference.Current is Brush { IsDestroyed: false } restored)
            {
                restored.SetData(data);
            }
        }, before, after));
        
        EditorLevelManager.RefreshDirty();
    }

    internal static bool Draw(Vector2 screen, Vector2 min, Vector2 max, bool allowInput)
    {
        if (_drag != null && (_drag.IsDestroyed || !_drag.IsEditorVisible || Selection.Object != _drag ||
                              Selection.Objects.Length != 1))
        {
            Cancel();
        }

        if (_mode == BrushShapeMode.Object)
        {
            return false;
        }

        if (Selection.Objects.Length != 1 || Selection.Object is not Brush { IsEditorVisible: true } brush)
        {
            return false;
        }

        if (_owner != brush)
        {
            _owner = brush; 
            
            ClearSelection(); 
            Error = null;
        }
        
        if (ImGui.IsKeyPressed(ImGuiKey.Escape))
        {
            if (IsDragging)
            {
                Cancel();
            }
            else
            {
                SetMode(BrushShapeMode.Object);
            }
            
            return true;
        }

        if (IsDragging && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            Commit(); 
            return true;
        }
        
        var camera = Camera.Active;
        
        var vp = camera.GetViewMatrix() * camera.GetProjectionMatrix();
        
        var data = brush.CaptureData();
        
        var world = data.Vertices.ToDictionary(vertex => vertex.Id, vertex => brush.Transform.TransformPoint(vertex.Position));
        var mouse = ImGui.GetIO().MousePos;
        
        var draw = ImGui.GetBackgroundDrawList();
        draw.PushClipRect(min, max, true);
        if (Error != null)
        {
            draw.AddText(min + new Vector2(12, 115), 0xFF5555FF, "Invalid shape: " + Error);
        }
        
        foreach (var face in data.Faces)
        {
            var color = _mode == BrushShapeMode.Faces && Selected.Contains(face.Id) ? 0xFF55FFFFu : 0x8877CCCCu;
            
            for (var i = 0; i < face.VertexIds.Length; i++)
            {
                if (GizmoMath.Project(world[face.VertexIds[i]], vp, screen, out var a) &&
                 GizmoMath.Project(world[face.VertexIds[(i + 1) % face.VertexIds.Length]], vp, screen, out var b))
                {
                    draw.AddLine(a, b, color, 1.5f);
                }
            }
        }
        
        Guid? hovered = null;
        
        var best = 9f;
        var handles = _mode == BrushShapeMode.Vertices
            ? world.Select(pair => (pair.Key, pair.Value))
            : data.Faces.Select(face => (face.Id, face.VertexIds.Aggregate(Vector3.Zero, (sum, id) => sum + world[id]) / face.VertexIds.Length));
        
        foreach (var (id, point) in handles.OrderBy(pair => Vector3.DistanceSquared(pair.Item2, camera.Transform.Position)))
        {
            if (!GizmoMath.Project(point, vp, screen, out var p))
            {
                continue;
            }
            
            var distance = Vector2.Distance(mouse, p);

            if (distance < best - .001f)
            {
                best = distance; 
                hovered = id;
            }
            
            draw.AddCircleFilled(p, Selected.Contains(id) ? 5 : 3.5f, Selected.Contains(id) ? 0xFF55FFFF : 0xFFFFFFFF);
        }
        
        var gizmoAxes = IsDragging ? _dragAxes : GetAxes(brush, data);
        var axisHover = -1;
        var moving = Moving(data);
        
        if (moving.Length > 0)
        {
            var pivot = moving.Aggregate(Vector3.Zero, (sum, id) => sum + world[id]) / moving.Length;
            var depth = Vector3.Dot(pivot - camera.Transform.Position, camera.Transform.Forward);
            var length = camera.Orthographic ? camera.OrthoSize * 90 / screen.Y : 2 * depth * MathF.Tan(camera.Fov * .5f) * 90 / screen.Y;
            
            if (length > 0 && GizmoMath.Project(pivot, vp, screen, out var center))
            {
                var nearest = 8f;
                
                for (var i = 0; i < 3; i++)
                {
                    var axis = gizmoAxes[i];

                    if (!GizmoMath.Project(pivot + axis * length, vp, screen, out var end) ||
                        Vector2.Distance(center, end) < 14)
                    {
                        continue;
                    }
                    
                    var start = center + Vector2.Normalize(end - center) * 12;
                    
                    draw.AddLine(start, end, Colors[i], 3);
                    draw.AddCircleFilled(end, 5, Colors[i]);
                    draw.AddText(end + new Vector2(7, -7), Colors[i], (ObjectManipulator.Local && _mode == BrushShapeMode.Faces ? "XYN" : "XYZ")[i].ToString());
                    
                    var distance = GizmoMath.SegmentDistance(mouse, start, end);

                    if (distance < nearest)
                    {
                        nearest = distance; 
                        axisHover = i;
                    }
                }
            }
        }
        
        draw.PopClipRect();
        
        if (IsDragging)
        {
            ApplyDrag(mouse, vp, screen, ObjectManipulator.SnapEnabled || ObjectManipulator.TemporarySnap);
            
            return true;
        }
        
        if (allowInput && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            var additive = ImGui.GetIO().KeyShift ||
                          ProjectShockGL.Input.IsKey(Silk.NET.Input.Key.ShiftLeft) ||
                          ProjectShockGL.Input.IsKey(Silk.NET.Input.Key.ShiftRight);
            // Handles remain selectable even when an existing move arrow crosses them.
            if (hovered.HasValue)
            {
                Select(brush, hovered.Value, additive);
            }
            else if (!additive && axisHover >= 0)
            {
                var axis = gizmoAxes[axisHover];
                BeginDrag(brush, axis, mouse, camera.Transform.Forward, vp, screen);
            }
            else if (!additive)
            {
                ClearSelection();
            }
        }
        return allowInput;
    }
}