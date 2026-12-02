using System.Numerics;
using ProjectShockGL.Rendering;

namespace ProjectShockGL.Core;

public enum LineSpace { Local, World }
public enum LineTextureMode { Stretch, Tile }

/// <summary>A camera-facing ribbon. Width is measured in world units.</summary>
public class LineComponent : RenderComponent
{
    private Vector3[] _points = [Vector3.Zero, Vector3.UnitY];
    
    private Mesh? _mesh;
    
    private float _width = .05f;
    private float[] _vertices = [];
    
    private int _capacity;
    
    private Vector3[] _worldPoints = [];
    private Vector3[] _joins = [];
    
    private LineCommand? _command;

    public Vector3[] Points
    {
        get => _points;
        set => _points = value ?? throw new ArgumentNullException(nameof(value));
    }
    public LineSpace Space { get; set; } = LineSpace.Local;
    
    public float Width
    {
        get => _width;
        set
        {
            if (!float.IsFinite(value) || value < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
            
            _width = value;
        }
    }
    public Texture? Texture { get; set; }
    public LineTextureMode TextureMode { get; set; } = LineTextureMode.Tile;

    public LineComponent() => SurfaceMode = SurfaceMode.Transparent;

    private Vector3 WorldPoint(int index)
    {
        var point = _points[index];
        
        if (Space == LineSpace.World)
        {
            return point + Offset;
        }
        
        var transform = Owner.Transform;
        
        return Vector3.Transform(point * Scale * (UseParentScale ? transform.Scale : Vector3.One), transform.Rotation)
               + transform.Position + Offset;
    }

    public override void Render(RenderQueue queue)
    {
        if (IsDestroyed || _points.Length < 2 || Width == 0)
        {
            return;
        }
        
        _command ??= new LineCommand(this);
        
        _command.SurfaceMode = SurfaceMode;
        _command.RenderOrder = RenderOrder;
        
        queue.Add(_command);
    }

    private void Draw(Graphics graphics)
    {
        if (IsDestroyed || _points.Length < 2 || Width == 0)
        {
            return;
        }
        
        EnsureMesh(_points.Length - 1);
        
        var camera = graphics.BillboardModel(Vector3.Zero, Vector2.One);
        
        var cameraUp = new Vector3(camera.M21, camera.M22, camera.M23);
        var count = BuildVertices(graphics.CameraPosition, cameraUp);

        if (count == 0)
        {
            return;
        }
        
        _mesh!.UpdateQuadVertices(_vertices.AsSpan(0, count * 32));
        
        graphics.DrawMesh(_mesh, Vector3.Zero, Quaternion.Identity, Vector3.One,
            Texture ?? Content.GetWhitePixel(), Color, lit: Lit, ignoreDepth: IgnoreDepth,
            shader: Shader, shaderParameters: ShaderParameters, backfaceCulling: false,
            surfaceMode: SurfaceMode, alphaCutoff: AlphaCutoff, dynamicAmbient: !Owner.IsStatic);
    }
    
    private int BuildVertices(Vector3 cameraPosition, Vector3 cameraUp)
    {
        var pointCount = 0;
        
        for (var i = 0; i < _points.Length; i++)
        {
            var point = WorldPoint(i);
            
            if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || !float.IsFinite(point.Z))
            {
                return 0;
            }

            if (pointCount > 0 && Vector3.DistanceSquared(point, _worldPoints[pointCount - 1]) < 1e-12f)
            {
                continue;
            }
            
            _worldPoints[pointCount++] = point;
        }

        if (pointCount < 2)
        {
            return 0;
        }
        
        var halfWidth = Width * .5f;
        
        for (var i = 0; i < pointCount; i++)
        {
            var point = _worldPoints[i];
            
            var view = cameraPosition - point;
            
            var before = i > 0 ? Vector3.Normalize(point - _worldPoints[i - 1]) : Vector3.Zero;
            var after = i + 1 < pointCount ? Vector3.Normalize(_worldPoints[i + 1] - point) : Vector3.Zero;
            
            var incoming = i > 0 ? Side(before, view, cameraUp) : Side(after, view, cameraUp);
            var outgoing = i + 1 < pointCount ? Side(after, view, cameraUp) : incoming;
            
            var sum = incoming + outgoing;
            
            if (sum.LengthSquared() < 1e-8f)
            {
                // A complete reversal has no unique bisector; retain a finite cross-section.
                _joins[i] = incoming * halfWidth;
                
                continue;
            }
            
            var miter = Vector3.Normalize(sum);
            var projection = MathF.Abs(Vector3.Dot(miter, incoming));
            
            _joins[i] = miter * (halfWidth / MathF.Max(.25f, projection));
        }
        
        var uvScale = 1f;
        if (TextureMode == LineTextureMode.Stretch)
        {
            var totalLength = 0f;
            for (var i = 0; i < pointCount - 1; i++)
                totalLength += Vector3.Distance(_worldPoints[i], _worldPoints[i + 1]);
            uvScale = 1f / totalLength;
        }
        var distance = 0f;
        
        for (var i = 0; i < pointCount - 1; i++)
        {
            var a = _worldPoints[i];
            var b = _worldPoints[i + 1];
            
            var direction = Vector3.Normalize(b - a);
            
            var normalA = Vector3.Normalize(Vector3.Cross(_joins[i], direction));
            var normalB = Vector3.Normalize(Vector3.Cross(_joins[i + 1], direction));
            
            var endDistance = distance + Vector3.Distance(a, b);
            
            WriteVertex(i * 32, a - _joins[i], normalA, distance * uvScale, 0);
            WriteVertex(i * 32 + 8, a + _joins[i], normalA, distance * uvScale, 1);
            WriteVertex(i * 32 + 16, b + _joins[i + 1], normalB, endDistance * uvScale, 1);
            WriteVertex(i * 32 + 24, b - _joins[i + 1], normalB, endDistance * uvScale, 0);
            
            distance = endDistance;
        }
        
        return pointCount - 1;
    }

    private static Vector3 Side(Vector3 direction, Vector3 view, Vector3 cameraUp)
    {
        var side = Vector3.Cross(direction, view);

        if (side.LengthSquared() < 1e-8f)
        {
            side = Vector3.Cross(direction, cameraUp);
        }

        if (side.LengthSquared() < 1e-8f)
        {
            side = Vector3.Cross(direction, MathF.Abs(direction.Y) < .9f ? Vector3.UnitY : Vector3.UnitX);
        }
        
        return Vector3.Normalize(side);
    }
    
    private void WriteVertex(int offset, Vector3 position, Vector3 normal, float u, float v)
    {
        _vertices[offset] = position.X; _vertices[offset + 1] = position.Y; _vertices[offset + 2] = position.Z;
        _vertices[offset + 3] = normal.X; _vertices[offset + 4] = normal.Y; _vertices[offset + 5] = normal.Z;
        _vertices[offset + 6] = u; _vertices[offset + 7] = v;
    }

    private void EnsureMesh(int segments)
    {
        if (_mesh is { IsDisposed: false } && _capacity >= segments)
        {
            return;
        }
        
        var capacity = Math.Max(segments, Math.Max(4, _capacity * 2));
        
        var vertices = new float[checked(capacity * 32)];
        var indices = new uint[checked(capacity * 6)];
        
        for (var i = 0; i < capacity; i++)
        {
            var v = (uint)(i * 4);
            var j = i * 6;
            
            indices[j] = v; indices[j + 1] = v + 1; indices[j + 2] = v + 2;
            indices[j + 3] = v; indices[j + 4] = v + 2; indices[j + 5] = v + 3;
        }
        
        var mesh = Content.CreateMesh(vertices, indices);
        
        _mesh?.Dispose();
        _mesh = mesh;
        
        _vertices = vertices;
        _capacity = capacity;
        
        _worldPoints = new Vector3[capacity + 1];
        _joins = new Vector3[capacity + 1];
    }

    public override void Destroy()
    {
        _mesh?.Dispose();
        _mesh = null;
        
        _capacity = 0;
        
        _vertices = [];
        _worldPoints = [];
        _joins = [];
        
        base.Destroy();
    }

    private sealed class LineCommand(LineComponent line) : RenderCommand
    {
        internal override Vector3 SortPosition => line._points.Length == 0
            ? line.Owner.Transform.Position : (line.WorldPoint(0) + line.WorldPoint(line._points.Length - 1)) * .5f;
        internal override bool IsOverlay => line.IgnoreDepth;
        public override void Execute(Graphics graphics)
        {
            line.Draw(graphics);
        }
    }
}
