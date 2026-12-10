using System.Numerics;
using ProjectShockGL.Tools;

namespace ProjectShockGL.Core;

/// <summary>A closed convex polyhedron. Geometry is copied from validated BrushData.</summary>
public sealed class ConvexCollider : Collider
{
    private Vector3[] _vertices = [];

    private int[][] _faces = [];

    private (int A, int B)[] _edges = [];

    private HullGeometry? _world;

    private Vector3 _position;
    private Vector3 _scale;
    private Vector3 _center;

    private Quaternion _rotation;
    internal int GeometryRevision { get; private set; }

    internal readonly record struct FacePlane(Vector3 Point, Vector3 Normal);

    internal sealed record HullGeometry(
        Vector3[] Vertices,
        int[][] Faces,
        (int A, int B)[] Edges,
        FacePlane[] Planes,
        (Vector3 min, Vector3 max) Bounds);

    public ConvexCollider()
    {
        SetGeometry(BrushData.CreateBox());
    }

    public void SetGeometry(BrushData data)
    {
        ArgumentNullException.ThrowIfNull(data);

        data.Validate();

        var indices = data.Vertices.Select((vertex, index) => (vertex.Id, index))
            .ToDictionary(pair => pair.Id, pair => pair.index);
        var vertices = data.Vertices.Select(vertex => vertex.Position).ToArray();
        var faces = data.Faces.Select(face => face.VertexIds.Select(id => indices[id]).ToArray()).ToArray();
        var edges = faces.SelectMany(face => Enumerable.Range(0, face.Length).Select(i =>
                (A: Math.Min(face[i], face[(i + 1) % face.Length]), B: Math.Max(face[i], face[(i + 1) % face.Length]))))
            .Distinct().ToArray();

        _vertices = vertices;
        _faces = faces;
        _edges = edges;

        GeometryRevision++;

        _world = null;
    }

    internal Vector3[] ScaledPoints()
    {
        var scale = Owner.Transform.Scale;

        if (!PhysicsHelper.IsFinite(scale) || scale.X == 0f || scale.Y == 0f || scale.Z == 0f)
        {
            throw new InvalidOperationException("Convex collider requires finite nonzero scale.");
        }

        var points = _vertices.Select(point => point * scale).ToArray();

        if (points.Any(point => !PhysicsHelper.IsFinite(point)))
        {
            throw new InvalidOperationException("Convex collider transform overflowed.");
        }

        return points;
    }

    internal HullGeometry WorldGeometry
    {
        get
        {
            var transform = Owner.Transform;

            if (_world != null && _position == transform.Position && _scale == transform.Scale &&
                _rotation == transform.Rotation && _center == Center)
            {
                return _world;
            }

            _ = ScaledPoints();

            var points = _vertices.Select(point => transform.TransformPoint(point + Center)).ToArray();

            if (points.Any(point => !PhysicsHelper.IsFinite(point)))
            {
                throw new InvalidOperationException("Convex collider transform overflowed.");
            }

            var centroid = points.Aggregate(Vector3.Zero, (sum, point) => sum + point / points.Length);

            var planes = _faces.Select(face =>
            {
                // Double arithmetic avoids overflow/underflow while finding face normals.
                double x = 0;
                double y = 0;
                double z = 0;

                var origin = points[face[0]];

                for (var i = 1; i < face.Length - 1; i++)
                {
                    var a = points[face[i]];
                    var b = points[face[i + 1]];

                    var ax = (double)a.X - origin.X;
                    var ay = (double)a.Y - origin.Y;
                    var az = (double)a.Z - origin.Z;
                    var bx = (double)b.X - origin.X;
                    var by = (double)b.Y - origin.Y;
                    var bz = (double)b.Z - origin.Z;

                    x += ay * bz - az * by;
                    y += az * bx - ax * bz;
                    z += ax * by - ay * bx;
                }

                var length = Math.Sqrt(x * x + y * y + z * z);

                if (length == 0 || !double.IsFinite(length))
                {
                    throw new InvalidOperationException("Convex collider has a degenerate transformed face.");
                }
                
                var normal = new Vector3((float)(x / length), (float)(y / length), (float)(z / length));

                if (Vector3.Dot(normal, centroid - origin) > 0)
                {
                    normal = -normal;
                }
                
                return new FacePlane(origin, normal);
            }).ToArray();
            
            var min = points.Aggregate(new Vector3(float.MaxValue), Vector3.Min);
            var max = points.Aggregate(new Vector3(float.MinValue), Vector3.Max);
            
            _world = new HullGeometry(points, _faces, _edges, planes, (min, max));
            
            _position = transform.Position;
            _scale = transform.Scale;
            _rotation = transform.Rotation;
            
            _center = Center;
            
            return _world;
        }
    }

    public override (Vector3 min, Vector3 max) GetLocalBounds()
    {
        return (_vertices.Aggregate(new Vector3(float.MaxValue), Vector3.Min) + Center,
            _vertices.Aggregate(new Vector3(float.MinValue), Vector3.Max) + Center);
    }

    public override (Vector3 min, Vector3 max) CalculateWorldBounds()
    {
        return WorldGeometry.Bounds;
    }

    public override bool Intersects(Collider other)
    {
        return other switch
        {
            SphereCollider sphere => PhysicsHelper.IntersectsSphereCollider(sphere.GetWorldCenter(), sphere.WorldRadius,
                this),
            CapsuleCollider capsule => capsule.Intersects(this),
            BoxCollider box => PhysicsHelper.ConvexIntersectsBox(this, box),
            ConvexCollider convex => PhysicsHelper.ConvexIntersectsConvex(this, convex),
            _ => false
        };
    }
}