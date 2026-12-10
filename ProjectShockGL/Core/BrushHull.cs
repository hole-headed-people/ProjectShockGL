using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace ProjectShockGL.Core;

/// <summary>Rebuilds a convex brush from edited points, retaining inherited face materials.</summary>
public static class BrushHull
{
    private const double Epsilon = 1e-6;

    private readonly record struct Point(double X, double Y, double Z)
    {
        public static Point operator -(Point a, Point b)
        {
            return new Point(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        }

        public static Point operator /(Point a, double s)
        {
            return new Point(a.X / s, a.Y / s, a.Z / s);
        }

        public static double Dot(Point a, Point b)
        {
            return a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        }

        public static Point Cross(Point a, Point b)
        {
            return new Point(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        }

        public double Length => Math.Sqrt(Dot(this, this));
    }

    public static BrushData Rebuild(BrushData source, IReadOnlyList<BrushVertexData> vertices)
    {
        source.Validate();
        
        ArgumentNullException.ThrowIfNull(vertices);

        if (vertices.Count != source.Vertices.Length ||
            !vertices.Select(v => v.Id).ToHashSet().SetEquals(source.Vertices.Select(v => v.Id)) ||
            vertices.Select(v => v.Id).Distinct().Count() != vertices.Count)
        {
            throw new InvalidDataException("Edited brush vertices must retain their identities.");
        }
        
        var edited = source with { Vertices = vertices.Select(v => v with { }).ToArray() };

        if (vertices.Any(v =>
                !float.IsFinite(v.Position.X) || !float.IsFinite(v.Position.Y) || !float.IsFinite(v.Position.Z)))
        {
            throw new InvalidDataException("Brush points must be finite.");
        }
        
        // Keep authored topology and face identities whenever moving points does not require rebuilding it.
        
        try
        {
            edited.Validate();
            
            return edited;
        }
        catch (InvalidDataException)
        {
        }

        var raw = vertices.Select(v => new Point(v.Position.X, v.Position.Y, v.Position.Z)).ToArray();
        
        var origin = new Point(raw.Min(p => p.X), raw.Min(p => p.Y), raw.Min(p => p.Z));
        var size = Math.Max(raw.Max(p => p.X) - origin.X,
            Math.Max(raw.Max(p => p.Y) - origin.Y, raw.Max(p => p.Z) - origin.Z));

        if (size <= 0 || !double.IsFinite(size))
        {
            throw new InvalidDataException("Brush points do not define a volume.");
        }
        
        var points = raw.Select(p => (p - origin) / size).ToArray();
        // Coincident points would silently erase an authored vertex; reject that edit instead.
        
        for (var i = 0; i < points.Length; i++)
        {
            for (var j = i + 1; j < points.Length; j++)
            {
                if ((points[i] - points[j]).Length <= Epsilon)
                {
                    throw new InvalidDataException("Brush vertices cannot coincide.");
                }
            }
        }
        
        var planes = new HashSet<string>();
        var polygons = new List<(int[] Loop, Point Normal)>();
        
        for (var i = 0; i < points.Length - 2; i++)
        {
            for (var j = i + 1; j < points.Length - 1; j++)
            {
                for (var k = j + 1; k < points.Length; k++)
                {
                    var normal = Point.Cross(points[j] - points[i], points[k] - points[i]);

                    if (normal.Length <= Epsilon * Epsilon)
                    {
                        continue;
                    }
                    
                    normal /= normal.Length;
                    
                    var distances = points.Select(p => Point.Dot(normal, p - points[i])).ToArray();
                    
                    var positive = distances.Any(d => d > Epsilon);
                    var negative = distances.Any(d => d < -Epsilon);

                    if (positive && negative || !positive && !negative)
                    {
                        continue;
                    }

                    if (positive)
                    {
                        normal = normal / -1;
                    }
                    
                    var coplanar = Enumerable.Range(0, points.Length).Where(n => Math.Abs(distances[n]) <= Epsilon).ToArray();

                    if (!planes.Add(string.Join(",", coplanar)))
                    {
                        continue;
                    }
                    
                    var loop = Polygon(points, coplanar, normal);

                    if (loop.Length >= 3)
                    {
                        polygons.Add((loop, normal));
                    }
                }
            }
        }

        if (polygons.Count < 4)
        {
            throw new InvalidDataException("Brush points do not define a closed volume.");
        }
        
        var oldPoints =
            source.Vertices.ToDictionary(v => v.Id, v => new Point(v.Position.X, v.Position.Y, v.Position.Z));
        
        var usedIds = new HashSet<Guid>();
        
        var faces = polygons.Select(polygon =>
        {
            var ids = polygon.Loop.Select(index => vertices[index].Id).ToArray();
            var set = ids.ToHashSet();
            
            var ranked = source.Faces.Select((face, index) =>
                {
                    var a = oldPoints[face.VertexIds[0]];
                    var normal = Point.Cross(oldPoints[face.VertexIds[1]] - a, oldPoints[face.VertexIds[2]] - a);
                    var alignment = normal.Length > 0 ? Point.Dot(normal / normal.Length, polygon.Normal) : -1;
                    
                    return (Face: face, Shared: face.VertexIds.Count(set.Contains), Alignment: alignment, Index: index);
                }).OrderByDescending(item => item.Shared).ThenByDescending(item => item.Alignment)
                .ThenBy(item => item.Index).ToArray();
            
            var inherited = ranked[0].Face;
            
            var exact = source.Faces.FirstOrDefault(face => set.SetEquals(face.VertexIds));
            var id = exact?.Id ?? StableId(inherited.Id, ids);

            if (!usedIds.Add(id))
            {
                throw new InvalidDataException("Rebuilt brush has duplicate face identities.");
            }
            
            return new BrushPolygonData { Id = id, VertexIds = ids, Settings = (exact ?? inherited).Settings with { } };
        }).ToArray();
        
        var used = faces.SelectMany(face => face.VertexIds).ToHashSet();
        var result = edited with
        {
            Vertices = edited.Vertices.Where(v => used.Contains(v.Id)).ToArray(), Faces = faces
        };
        
        result.Validate();
        
        return result;
    }

    private static Guid StableId(Guid parent, Guid[] vertices)
    {
        var key = parent.ToString("N") + ":" + string.Join(":", vertices.Order().Select(id => id.ToString("N")));
        return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0, 16));
    }

    private static int[] Polygon(Point[] points, int[] indices, Point normal)
    {
        var seed = Math.Abs(normal.Y) < .9 ? new Point(0, 1, 0) : new Point(1, 0, 0);
        
        var u = Point.Cross(seed, normal);
        u /= u.Length;
        
        var v = Point.Cross(normal, u);
        
        var sorted = indices
            .Select(index => (Index: index, X: Point.Dot(points[index], u), Y: Point.Dot(points[index], v)))
            .OrderBy(p => p.X).ThenBy(p => p.Y).ToArray();

        var hull = new List<int>();
        
        for (var i = 0; i < sorted.Length; i++)
        {
            while (hull.Count >= 2 && Cross(hull[^2], hull[^1], i) <= Epsilon * Epsilon)
            {
                hull.RemoveAt(hull.Count - 1);
            }
            
            hull.Add(i);
        }

        var lower = hull.Count;
        
        for (var i = sorted.Length - 2; i >= 0; i--)
        {
            while (hull.Count > lower && Cross(hull[^2], hull[^1], i) <= Epsilon * Epsilon)
            {
                hull.RemoveAt(hull.Count - 1);
            }
            
            hull.Add(i);
        }

        hull.RemoveAt(hull.Count - 1);
        
        return hull.Select(i => sorted[i].Index).ToArray();

        double Cross(int a, int b, int c)
        {
            return (sorted[b].X - sorted[a].X) * (sorted[c].Y - sorted[a].Y) -
                   (sorted[b].Y - sorted[a].Y) * (sorted[c].X - sorted[a].X);
        }
    }
}