using System.Numerics;
using ImGuiNET;
using ProjectShockGL.Core;
using ProjectShockGL.Rendering;

namespace ProjectShockGLEditor;

internal static class ObjectResizer
{
    private sealed record State(TransformState Transform, BrushData? Brush);

    private static EditorSelectionTarget? _target;

    private static State? _before;

    private static Vector3 _axis;
    private static Vector3 _plane;

    private static Vector3 _handle;

    private static Vector3 _localMin;
    private static Vector3 _localMax;

    private static Vector3 _worldCentre;

    private static Matrix4x4 _inverse;

    private static float _width;
    private static float _offset;

    private static int _face;
    private static bool _local;

    private static readonly Vector3[] Axes = [Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ];
    private static readonly uint[] Colors = [0xFF5555EF, 0xFF65CF65, 0xFFFFAA55];
    internal static bool IsDragging => _target != null;

    internal static bool Supports(EditorSelectionTarget target)
    {
        return target.IsDetail || target.Object is Brush or Geometry or ProjectShockGL.Placeables.Prop;
    }

    private static (Vector3 min, Vector3 max) LocalBounds(EditorSelectionTarget target)
    {
        if (target.Object is Brush || target.IsDetail)
        {
            return target.GetLocalBounds();
        }
        
        var components = target.Object!.GetRenderComponents().OfType<MeshComponent>()
            .Where(mesh => !mesh.IsDebug && mesh.Mesh != null).ToArray();

        if (components.Length == 0)
        {
            return target.GetLocalBounds();
        }
        
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        
        foreach (var mesh in components)
        {
            var model = Matrix4x4.CreateScale(mesh.Scale) * Matrix4x4.CreateFromQuaternion(mesh.LocalRotation);
            
            for (var i = 0; i < 8; i++)
            {
                var point = Vector3.Transform(Corner(mesh.Mesh!.BoundsMin, mesh.Mesh.BoundsMax, i), model);
                
                min = Vector3.Min(min, point);
                max = Vector3.Max(max, point);
            }
        }

        return (min, max);
    }

    private static Vector3 Corner(Vector3 min, Vector3 max, int i)
    {
        return new Vector3((i & 1) == 0 ? min.X : max.X,
            (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z);
    }

    private static State Capture(EditorSelectionTarget target)
    {
        return new State(TransformState.Capture(target.Transform),
            (target.Object as Brush)?.CaptureData());
    }

    private static void Restore(EditorSelectionTarget target, State state)
    {
        if (target.IsDestroyed)
        {
            return;
        }
        
        target.Apply(state.Transform);

        if (target.Object is Brush brush && state.Brush != null)
        {
            brush.SetData(state.Brush);
        }
    }

    private static (Vector3 min, Vector3 max, Quaternion rotation) Bounds(EditorSelectionTarget target, bool local)
    {
        var rotation = local ? target.Transform.Rotation : Quaternion.Identity;
        var inverseRotation = Quaternion.Inverse(rotation);
        
        var (min, max) = LocalBounds(target);
        
        var low = new Vector3(float.MaxValue);
        var high = new Vector3(float.MinValue);
        
        var points = target.Object is Brush brush
            ? brush.CaptureData().Vertices.Select(v => v.Position)
            : Enumerable.Range(0, 8).Select(i => Corner(min, max, i));
        
        foreach (var point in points)
        {
            var p = Vector3.Transform(target.Transform.TransformPoint(point), inverseRotation);
            
            low = Vector3.Min(low, p);
            high = Vector3.Max(high, p);
        }

        return (low, high, rotation);
    }

    internal static bool BeginDrag(EditorSelectionTarget target, int face, Vector2 mouse, Vector3 forward, Matrix4x4 vp,
        Vector2 screen)
    {
        if (face < 0 || face >= 6 || target.IsDestroyed || !Supports(target))
        {
            return false;
        }
        
        var bounds = Bounds(target, ObjectManipulator.Local);
        var width = (bounds.max - bounds.min)[face / 2];

        if (!float.IsFinite(width) || width <= 1e-6f ||
            !Matrix4x4.Invert(target.Transform.GetModelMatrix(), out var inverse))
        {
            return false;
        }
        
        var axis = Vector3.Transform(Axes[face / 2] * (face % 2 == 0 ? -1 : 1), bounds.rotation);
        
        var point = (bounds.min + bounds.max) * .5f;
        point[face / 2] = face % 2 == 0 ? bounds.min[face / 2] : bounds.max[face / 2];
        
        var handle = Vector3.Transform(point, bounds.rotation);
        
        var plane = forward - axis * Vector3.Dot(forward, axis);

        if (plane.LengthSquared() < 1e-6f)
        {
            return false;
        }
        
        plane = Vector3.Normalize(plane);

        if (!GizmoMath.ScreenRay(mouse, screen, vp, out var origin, out var direction) ||
            !GizmoMath.RayPlane(origin, direction, handle, plane, out var hit))
        {
            return false;
        }
        
        ObjectManipulator.Commit();
        UndoRedo.CommitPending();
        
        _before = Capture(target);
        
        _target = target;
        _face = face;
        
        _local = ObjectManipulator.Local;
        (_localMin, _localMax) = LocalBounds(target);
        
        _inverse = inverse;
        
        _axis = axis;
        _plane = plane;
        
        _handle = handle;
        
        _width = width;
        
        _worldCentre = Vector3.Transform((bounds.min + bounds.max) * .5f, bounds.rotation);
        _offset = Vector3.Dot(hit - handle, axis);
       
        return true;
    }

    internal static void ApplyDistance(float distance, bool snap = false)
    {
        if (_target == null || _before == null || _target.IsDestroyed || !float.IsFinite(distance))
        {
            return;
        }

        if (snap)
        {
            distance = GizmoMath.Snap(distance, SceneGrid.Step);
        }
        
        distance = Math.Max(distance, -_width * .9999f);
        
        if (_target.Object is Brush brush && _before.Brush is { } data)
        {
            var model = Matrix4x4.CreateScale(_before.Transform.Scale) *
                        Matrix4x4.CreateFromQuaternion(_before.Transform.Rotation) *
                        Matrix4x4.CreateTranslation(_before.Transform.Position);
            
            var candidate = data with
            {
                Vertices = data.Vertices.Select(vertex =>
                {
                    var world = Vector3.Transform(vertex.Position, model);
                    var weight = (Vector3.Dot(world - _handle, _axis) + _width) / _width;
                    return vertex with { Position = Vector3.Transform(world + _axis * (distance * weight), _inverse) };
                }).ToArray()
            };
            
            try
            {
                candidate.Validate();
                brush.SetData(candidate);
            }
            catch (InvalidDataException)
            {
                
            }

            return;
        }

        var before = _before.Transform;
        var scale = before.Scale;

        if (_local)
        {
            scale[_face / 2] *= (_width + distance) / _width;
        }
        else
        {
            var span = _localMax - _localMin;
            
            var x = Vector3.Abs(Vector3.Transform(Vector3.UnitX, before.Rotation)) * span.X;
            var y = Vector3.Abs(Vector3.Transform(Vector3.UnitY, before.Rotation)) * span.Y;
            var z = Vector3.Abs(Vector3.Transform(Vector3.UnitZ, before.Rotation)) * span.Z;
            
            var matrix = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
            var size = Vector3.TransformNormal(Vector3.Abs(scale), matrix);
            
            var desired = size;
            desired[_face / 2] += distance;
            
            // Some rotated AABBs (e.g. 45 degrees) cannot be resized independently using S/R/T alone.
            // Uniform scaling is the stable fallback and still keeps the opposite bounds plane fixed.
            var determinant = Math.Abs(matrix.GetDeterminant());
            
            if (determinant > 1e-5f * x.Length() * y.Length() * z.Length() && Matrix4x4.Invert(matrix, out var inverse))
            {
                var absolute = Vector3.Abs(scale);
                var proposed = Vector3.TransformNormal(desired, inverse);
                
                var delta = proposed - absolute;
                
                var amount = 1f;
                
                for (var i = 0; i < 3; i++)
                {
                    if (delta[i] < 0)
                    {
                        amount = Math.Min(amount, (absolute[i] * .9999f) / -delta[i]);
                    }
                }
                
                var result = absolute + delta * Math.Clamp(amount, 0, 1);
                
                scale = new(result.X * MathF.Sign(scale.X), result.Y * MathF.Sign(scale.Y),
                    result.Z * MathF.Sign(scale.Z));
                
                distance = Vector3.TransformNormal(result, matrix)[_face / 2] - size[_face / 2];
            }
            else
            {
                scale *= (_width + distance) / _width;
            }
        }

        if (!float.IsFinite(scale.LengthSquared()) || scale.X == 0 || scale.Y == 0 || scale.Z == 0)
        {
            return;
        }
        
        var localCentre = (_localMin + _localMax) * .5f;
        var centre = _worldCentre + _axis * (distance * .5f);
        
        var position = centre - Vector3.Transform(localCentre * scale, before.Rotation);
        
        _target.Apply(new TransformState(position, before.Rotation, scale));
    }

    internal static void ApplyDrag(Vector2 mouse, Matrix4x4 vp, Vector2 screen, bool snap)
    {
        if (_target == null || !GizmoMath.ScreenRay(mouse, screen, vp, out var origin, out var direction) ||
            !GizmoMath.RayPlane(origin, direction, _handle, _plane, out var hit))
        {
            return;
        }
        
        ApplyDistance(Vector3.Dot(hit - _handle, _axis) - _offset, snap);
    }

    internal static void Cancel()
    {
        if (_target != null && _before != null)
        {
            Restore(_target, _before);
        }
        
        _target = null;
        _before = null;
    }

    internal static void Commit()
    {
        if (_target == null || _before == null)
        {
            return;
        }
        
        var target = _target;
        var before = _before;
        
        _target = null;
        _before = null;

        if (target.IsDestroyed)
        {
            return;
        }
        
        var after = Capture(target);

        if (before.Transform == after.Transform &&
            (before.Brush == null || before.Brush.Vertices.SequenceEqual(after.Brush!.Vertices)))
        {
            return;
        }
        
        UndoRedo.Register(new PropertyChangeAction<State>(state => Restore(target, state), before, after));
        EditorLevelManager.RefreshDirty();
    }

    internal static bool Draw(Vector2 screen, Vector2 min, Vector2 max, bool allowInput)
    {
        if (_target != null && (_target.IsDestroyed || !_target.IsEditorVisible || !Selection.Contains(_target) ||
                                Selection.Targets.Length != 1))
        {
            Cancel();
        }
        
        if (IsDragging && ImGui.IsKeyPressed(ImGuiKey.Escape, false))
        {
            Cancel();
            
            return true;
        }

        if (IsDragging && !ImGui.IsMouseDown(ImGuiMouseButton.Left))
        {
            Commit();
            
            return true;
        }

        if (Selection.Targets.Length != 1 || Selection.Targets[0] is not { } target || !target.IsEditorVisible ||
            !Supports(target))
        {
            return false;
        }
        
        var bounds = Bounds(target, IsDragging ? _local : ObjectManipulator.Local);
        
        var camera = Camera.Active;
        var vp = camera.GetViewMatrix() * camera.GetProjectionMatrix();
        
        var mouse = ImGui.GetIO().MousePos;
        
        var draw = ImGui.GetBackgroundDrawList();
        draw.PushClipRect(min, max, true);
        
        var hovered = -1;
        var nearest = float.PositiveInfinity;
        
        for (var face = 0; face < 6; face++)
        {
            if ((bounds.max - bounds.min)[face / 2] < 1e-6f)
            {
                continue;
            }
            
            var axis = Vector3.Transform(Axes[face / 2], bounds.rotation);

            if (camera.Orthographic && Math.Abs(Vector3.Dot(axis, camera.Transform.Forward)) > .9999f)
            {
                continue;
            }
            
            var handle = (bounds.min + bounds.max) * .5f;
            handle[face / 2] = face % 2 == 0 ? bounds.min[face / 2] : bounds.max[face / 2];
            
            var world = Vector3.Transform(handle, bounds.rotation);

            if (!GizmoMath.Project(world, vp, screen, out var point))
            {
                continue;
            }
            
            draw.AddRectFilled(point - new Vector2(5), point + new Vector2(5),
                IsDragging && _face == face ? 0xFF55FFFF : Colors[face / 2]);
            
            draw.AddRect(point - new Vector2(6), point + new Vector2(6), 0xFF202020);
            
            var depth = Vector3.DistanceSquared(world, camera.Transform.Position);
            
            if (Vector2.Distance(mouse, point) < 10 && depth < nearest)
            {
                nearest = depth;
                hovered = face;
            }
        }

        draw.PopClipRect();
        
        if (IsDragging)
        {
            ApplyDrag(mouse, vp, screen, ObjectManipulator.SnapEnabled || ObjectManipulator.TemporarySnap);
            
            return true;
        }

        if (allowInput && hovered >= 0 && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        {
            BeginDrag(target, hovered, mouse, camera.Transform.Forward, vp, screen);
        }
        
        return allowInput && hovered >= 0;
    }
}