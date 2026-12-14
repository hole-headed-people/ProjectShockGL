using System.Numerics;
using System.Security.Cryptography;
using System.Text;

namespace ProjectShockGL.Core;

public enum BrushSliceMode { Split, InsertVertices, Clip }

/// <summary>Clips a convex brush by a plane in its local coordinates.</summary>
public static class BrushSlice
{
    public static (BrushData Negative, BrushData Positive) Split(BrushData source, Vector3 point, Vector3 normal)
    {
        source.Validate();

        if (!Finite(point) || !Finite(normal) || normal.LengthSquared() < 1e-12f)
        {
            throw new InvalidDataException("Slice plane requires a finite point and a nonzero normal.");
        }

        normal = Vector3.Normalize(normal);

        if (!Finite(normal))
        {
            throw new InvalidDataException("Invalid slice normal.");
        }

        var vertices = source.Vertices.ToDictionary(v => v.Id);
        
        var min = source.Vertices.Select(v => v.Position).Aggregate(Vector3.Min);
        var max = source.Vertices.Select(v => v.Position).Aggregate(Vector3.Max);
        
        var extent = Math.Max((double)max.X - min.X, Math.Max((double)max.Y - min.Y, (double)max.Z - min.Z));

        var distances = vertices.ToDictionary(pair => pair.Key, pair => Distance(pair.Value.Position));
        
        const double epsilon = 1e-6;

        if (!distances.Values.Any(d => d < -epsilon) || !distances.Values.Any(d => d > epsilon))
        {
            throw new InvalidDataException("The plane must cross the brush, leaving volume on both sides.");
        }
        
        foreach (var id in distances.Keys.ToArray())
        {
            if (Math.Abs(distances[id]) <= epsilon)
            {
                distances[id] = 0;
            }
        }
        
        var intersections = new Dictionary<(Guid, Guid), Guid>();

        BrushData Half(bool positive)
        {
            var faces = new List<BrushPolygonData>();
            foreach (var face in source.Faces)
            {
                var loop = new List<Guid>();
                for (var i = 0; i < face.VertexIds.Length; i++)
                {
                    var a = face.VertexIds[i];
                    var b = face.VertexIds[(i + 1) % face.VertexIds.Length];
                    var insideA = positive ? distances[a] >= 0 : distances[a] <= 0;
                    var insideB = positive ? distances[b] >= 0 : distances[b] <= 0;
                    if (insideA) loop.Add(a);
                    if (insideA != insideB) loop.Add(Intersection(a, b));
                }

                var ids = loop.Where((id, i) => i == 0 || loop[i - 1] != id).ToList();
                if (ids.Count > 1 && ids[0] == ids[^1]) ids.RemoveAt(ids.Count - 1);
                if (ids.Count >= 3)
                    faces.Add(face with { VertexIds = ids.ToArray(), Settings = face.Settings with { } });
            }

            var boundary = faces.SelectMany(f => f.VertexIds).Distinct().Where(id => distances[id] == 0).ToArray();
            if (boundary.Length < 3) throw new InvalidDataException("The cut has no polygonal area.");
            var outward = positive ? -normal : normal;
            var u = Vector3.Normalize(Vector3.Cross(Math.Abs(outward.Y) < .9f ? Vector3.UnitY : Vector3.UnitX,
                outward));
            var v = Vector3.Cross(outward, u);
            // Project relative to a nearby point to avoid loss of precision far from local zero.
            var origin = vertices[boundary[0]].Position;

            (double X, double Y) Project(Guid id)
            {
                var p = vertices[id].Position;
                var x = ((double)p.X - origin.X) / extent;
                var y = ((double)p.Y - origin.Y) / extent;
                var z = ((double)p.Z - origin.Z) / extent;
                return (x * u.X + y * u.Y + z * u.Z, x * v.X + y * v.Y + z * v.Z);
            }

            var projected = boundary.Select(id => (Id: id, P: Project(id))).ToArray();
            var cx = projected.Average(p => p.P.X);
            var cy = projected.Average(p => p.P.Y);
            var cap = projected.OrderBy(p => Math.Atan2(p.P.Y - cy, p.P.X - cx)).Select(p => p.Id).ToArray();
            faces.Add(new BrushPolygonData
            {
                Id = Id("cap:" + string.Join(":", cap.Order()) + ":" + positive), VertexIds = cap, Settings = new()
            });
            var used = faces.SelectMany(f => f.VertexIds).ToHashSet();
            var result = source with
            {
                Vertices = vertices.Values.Where(vertex => used.Contains(vertex.Id))
                    .Select(vertex => vertex with { }).ToArray(),
                Faces = faces.ToArray()
            };
            result.Validate();
            return result;
        }

        return (Half(false), Half(true));

        Guid Intersection(Guid a, Guid b)
        {
            if (distances[a] == 0)
            {
                return a;
            }

            if (distances[b] == 0)
            {
                return b;
            }
            
            var key = a.CompareTo(b) < 0 ? (a, b) : (b, a);

            if (intersections.TryGetValue(key, out var existing))
            {
                return existing;
            }
            
            var t = distances[a] / (distances[a] - distances[b]);
            
            var p = vertices[a].Position;
            var q = vertices[b].Position;
            
            var position = new Vector3((float)(p.X + ((double)q.X - p.X) * t), (float)(p.Y + ((double)q.Y - p.Y) * t),
                (float)(p.Z + ((double)q.Z - p.Z) * t));
            
            var id = Id(
                FormattableString.Invariant(
                    $"edge:{key.Item1:N}:{key.Item2:N}:{position.X:R}:{position.Y:R}:{position.Z:R}"));
            
            vertices.Add(id, new BrushVertexData { Id = id, Position = position, PreserveOnEdit = true });
            distances.Add(id, 0);
            intersections.Add(key, id);
            
            return id;
        }

        double Distance(Vector3 p)
        {
            return (((double)p.X - point.X) * normal.X + ((double)p.Y - point.Y) * normal.Y +
                    ((double)p.Z - point.Z) * normal.Z) / extent;
        }
    }

    /// <summary>Adds the cut loop to the surface of ONE closed brush, without internal cap faces.</summary>
    public static BrushData InsertVertices(BrushData source, Vector3 point, Vector3 normal, Vector3? meshScale = null)
    {
        return InsertVertices(source, Split(source, point, normal), meshScale ?? Vector3.One);
    }

    internal static BrushData InsertVertices(BrushData source, (BrushData Negative, BrushData Positive) split, Vector3 meshScale)
    {
        var sourceIds = source.Faces.Select(f => f.Id).ToHashSet();
        var faces = new List<BrushPolygonData>();
        var identities = new HashSet<Guid>();
        var inherited = new Dictionary<Guid, Guid>();

        foreach (var face in split.Negative.Faces.Concat(split.Positive.Faces).Where(f => sourceIds.Contains(f.Id)))
        {
            var id = identities.Add(face.Id) ? face.Id
                : Id("insert:" + face.Id.ToString("N") + ":" + string.Join(":", face.VertexIds.Order()));

            inherited[id] = face.Id;
            faces.Add(face with { Id = id, VertexIds = face.VertexIds.ToArray(), Settings = face.Settings with { } });
        }

        var vertices = split.Negative.Vertices.Concat(split.Positive.Vertices).DistinctBy(v => v.Id)
            .Select(v => v with { }).ToArray();

        var result = source with
        {
            Vertices = vertices,
            Faces = faces.ToArray()
        };

        result.Validate();

        // Subdivision must not restart the texture at the bounds of each new coplanar face.
        var originalMeshes = ProjectShockGL.Rendering.BrushMesh.Build(source, meshScale).ToDictionary(f => f.FaceId);
        var splitMeshes = ProjectShockGL.Rendering.BrushMesh.Build(result, meshScale).ToDictionary(f => f.FaceId);
        var originalFaces = source.Faces.ToDictionary(f => f.Id);

        result = result with { Faces = result.Faces.Select(face =>
        {
            var parent = originalFaces[inherited[face.Id]];
            var vertex = face.VertexIds.First(parent.VertexIds.Contains);
            var originalAt = Array.IndexOf(parent.VertexIds, vertex) * 8 + 6;
            var splitAt = Array.IndexOf(face.VertexIds, vertex) * 8 + 6;
            var a = originalMeshes[parent.Id].Vertices;
            var b = splitMeshes[face.Id].Vertices;
            var delta = new Vector2(a[originalAt] - b[splitAt], a[originalAt + 1] - b[splitAt + 1]);
            return face with { Settings = face.Settings with { TextureOffset = face.Settings.TextureOffset + delta } };
        }).ToArray() };

        result.Validate();

        return result;
    }

    public static BrushData Clip(BrushData source, Vector3 point, Vector3 normal, bool keepPositive = false)
    {
        var split = Split(source, point, normal);
        return keepPositive ? split.Positive : split.Negative;
    }
    private static bool Finite(Vector3 v)
    {
        return float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    }

    private static Guid Id(string key)
    {
        return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(key)).AsSpan(0, 16));
    }
}