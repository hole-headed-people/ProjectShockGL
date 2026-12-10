namespace ProjectShockGL.Core;

internal static class BrushGeometryValidation
{
    // Distances are normalized by the largest bounding-box dimension, avoiding a fixed world-unit threshold.
    private const double Epsilon = 1e-6;

    private readonly record struct Point(double X, double Y, double Z)
    {
        public static Point operator +(Point a, Point b)
        {
            return new Point(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        }

        public static Point operator -(Point a, Point b)
        {
            return new Point(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        }

        public static Point operator /(Point a, double b)
        {
            return new Point(a.X / b, a.Y / b, a.Z / b);
        }

        public double Length => Math.Sqrt(Dot(this, this));
        public static double Dot(Point a, Point b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static Point Cross(Point a, Point b) => new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
    }

    public static void Validate(BrushData brush)
    {
        ValidateMaterial(brush);

        if (brush.Vertices == null || brush.Vertices.Length < 4)
        {
            throw new InvalidDataException("A convex brush requires at least four vertices.");
        }

        if (brush.Faces == null || brush.Faces.Length < 4)
        {
            throw new InvalidDataException("A convex brush requires at least four faces.");
        }

        var vertices = new Dictionary<Guid, int>();
        var points = new Point[brush.Vertices.Length];
        
        var min = new Point(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
        var max = new Point(double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity);
        
        for (var i = 0; i < points.Length; i++)
        {
            var vertex = brush.Vertices[i];

            if (vertex == null || vertex.Id == Guid.Empty || !vertices.TryAdd(vertex.Id, i))
            {
                throw new InvalidDataException($"Brush vertex {i} has a missing or duplicate identity.");
            }

            if (!BrushData.Finite(vertex.Position))
            {
                throw new InvalidDataException($"Brush vertex '{vertex.Id}' has a non-finite position.");
            }
            
            var p = vertex.Position;
            
            points[i] = new Point(p.X, p.Y, p.Z);
            
            min = new Point(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z));
            max = new Point(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z));
        }
        
        var extent = max - min;
        var scale = Math.Max(extent.X, Math.Max(extent.Y, extent.Z));

        if (scale <= 0d)
        {
            throw new InvalidDataException("Brush vertices do not define a volume.");
        }
        
        var center = (max + min) / 2d;
        var interior = new Point();
        
        for (var i = 0; i < points.Length; i++)
        {
            points[i] = (points[i] - center) / scale;
            interior += points[i];
            
            for (var j = 0; j < i; j++)
            {
                if ((points[i] - points[j]).Length <= Epsilon)
                {
                    throw new InvalidDataException("Brush contains coincident or indistinguishable vertices.");
                }
            }
        }
        
        interior /= points.Length;

        var faceIds = new HashSet<Guid>();
        var used = new HashSet<int>();
        
        var edges = new Dictionary<(int A, int B), (int From, int To, int Face, int Count)>();
        
        var neighbors = Enumerable.Range(0, brush.Faces.Length).Select(_ => new List<int>()).ToArray();
        var volume = 0d;
        
        for (var f = 0; f < brush.Faces.Length; f++)
        {
            var face = brush.Faces[f];

            if (face == null || face.Id == Guid.Empty || !faceIds.Add(face.Id))
            {
                throw new InvalidDataException($"Brush face {f} has a missing or duplicate identity.");
            }

            if (face.Settings == null)
            {
                throw new InvalidDataException($"Brush face '{face.Id}' has no surface settings.");
            }
            
            face.Settings.Validate();

            if (face.VertexIds == null || face.VertexIds.Length < 3 || face.VertexIds.Length > points.Length)
            {
                throw new InvalidDataException($"Brush face '{face.Id}' requires at least three distinct vertex references.");
            }

            var loop = new int[face.VertexIds.Length];
            var unique = new HashSet<int>();
            
            for (var i = 0; i < loop.Length; i++)
            {
                if (!vertices.TryGetValue(face.VertexIds[i], out loop[i]) || !unique.Add(loop[i]))
                {
                    throw new InvalidDataException($"Brush face '{face.Id}' contains a missing or repeated vertex reference.");
                }
                
                used.Add(loop[i]);
            }
            
            var origin = points[loop[0]];
            var normal = new Point();

            for (var i = 1; i < loop.Length - 1; i++)
            {
                normal += Point.Cross(points[loop[i]] - origin, points[loop[i + 1]] - origin);
            }
            
            var length = normal.Length;

            if (length <= Epsilon * Epsilon)
            {
                throw new InvalidDataException($"Brush face '{face.Id}' has zero or negligible area.");
            }
            
            normal /= length;

            foreach (var index in loop)
            {
                if (Math.Abs(Point.Dot(normal, points[index] - origin)) > Epsilon)
                {
                    throw new InvalidDataException($"Brush face '{face.Id}' is not planar.");
                }
            }

            if (Point.Dot(normal, interior - origin) >= -Epsilon)
            {
                throw new InvalidDataException($"Brush face '{face.Id}' is inward-facing or the brush has negligible thickness.");
            }
            
            foreach (var point in points)
            {
                if (Point.Dot(normal, point - origin) > Epsilon)
                {
                    throw new InvalidDataException($"Brush is not convex at face '{face.Id}'.");
                }
            }

            for (var i = 0; i < loop.Length; i++)
            {
                var a = loop[i];
                var b = loop[(i + 1) % loop.Length];
                
                var edge = points[b] - points[a];
                
                foreach (var index in loop)
                {
                    if (Point.Dot(Point.Cross(edge, points[index] - points[a]), normal) < -Epsilon * edge.Length)
                    {
                        throw new InvalidDataException($"Brush face '{face.Id}' is concave or self-intersecting.");
                    }
                }
                
                var key = (Math.Min(a, b), Math.Max(a, b));
                
                if (edges.TryGetValue(key, out var previous))
                {
                    if (previous.Count != 1 || previous.From != b || previous.To != a)
                    {
                        throw new InvalidDataException("Every brush edge must belong to exactly two oppositely wound faces.");
                    }
                    
                    edges[key] = (previous.From, previous.To, previous.Face, 2);
                    
                    neighbors[f].Add(previous.Face);
                    neighbors[previous.Face].Add(f);
                }
                else
                {
                    edges.Add(key, (a, b, f, 1));
                }
            }
            
            for (var i = 1; i < loop.Length - 1; i++)
            {
                volume += Point.Dot(origin - interior,
                    Point.Cross(points[loop[i]] - interior, points[loop[i + 1]] - interior)) / 6d;
            }
        }

        if (used.Count != points.Length)
        {
            throw new InvalidDataException("Brush contains unused vertices.");
        }

        if (edges.Values.Any(edge => edge.Count != 2))
        {
            throw new InvalidDataException("Brush has open boundary edges.");
        }

        if (points.Length - edges.Count + brush.Faces.Length != 2)
        {
            throw new InvalidDataException("Brush topology must describe one closed convex shell.");
        }
        
        var visited = new HashSet<int> { 0 };
        var pending = new Queue<int>();
        pending.Enqueue(0);
        
        while (pending.TryDequeue(out var face))
        {
            foreach (var neighbor in neighbors[face])
            {
                if (visited.Add(neighbor))
                {
                    pending.Enqueue(neighbor);
                }
            }
        }

        if (visited.Count != brush.Faces.Length)
        {
            throw new InvalidDataException("Brush faces must form a connected shell.");
        }

        if (volume <= Epsilon * Epsilon * Epsilon)
        {
            throw new InvalidDataException("Brush has zero or negligible volume.");
        }
    }

    private static void ValidateMaterial(BrushData brush)
    {
        if (brush.Texture == null || !Enum.IsDefined(brush.TextureFormat) || !Enum.IsDefined(brush.SurfaceMode) ||
            !float.IsFinite(brush.AlphaCutoff) || brush.AlphaCutoff < 0f || brush.AlphaCutoff > 1f ||
            !float.IsFinite(brush.Color.R) || !float.IsFinite(brush.Color.G) || !float.IsFinite(brush.Color.B) ||
            !float.IsFinite(brush.Color.A))
        {
            throw new InvalidDataException("Invalid brush surface settings.");
        }

        if (!float.IsFinite(brush.TextureScale.X) || !float.IsFinite(brush.TextureScale.Y) ||
            brush.TextureScale.X <= 0f || brush.TextureScale.Y <= 0f)
        {
            throw new InvalidDataException("Brush texture scale must be finite and positive.");
        }
    }
}