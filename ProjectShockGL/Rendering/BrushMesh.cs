using System.Numerics;
using ProjectShockGL.Core;

namespace ProjectShockGL.Rendering;

public sealed record BrushMeshFace(Guid FaceId, float[] Vertices, uint[] Indices,
    string Texture, TextureFormat TextureFormat, SurfaceMode SurfaceMode, float AlphaCutoff);

/// <summary>Builds render-only triangles and planar UVs without changing the editable brush topology.</summary>
public static class BrushMesh
{
    private readonly record struct D(double X, double Y, double Z)
    {
        public static D operator +(D a, D b)
        {
            return new D(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        }

        public static D operator -(D a, D b)
        {
            return new D(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        }

        public static D operator *(D a, double s)
        {
            return new D(a.X * s, a.Y * s, a.Z * s);
        }

        public static double Dot(D a, D b)
        {
            return a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        }

        public static D Cross(D a, D b)
        {
            return new D(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        }

        public D Unit()
        {
            return this * (1d / Math.Sqrt(Dot(this, this)));
        }
    }

    public static BrushMeshFace[] Build(BrushData data, Vector3 scale)
    {
        ArgumentNullException.ThrowIfNull(data);
        
        data.Validate();

        if (!BrushData.Finite(scale) || scale.X == 0f || scale.Y == 0f || scale.Z == 0f)
        {
            throw new InvalidDataException("Brush scale must be finite and nonzero on every axis.");
        }
        
        var points = data.Vertices.ToDictionary(vertex => vertex.Id, vertex => vertex.Position);
        
        var mirrored = (scale.X < 0f) ^ (scale.Y < 0f) ^ (scale.Z < 0f);
        var metricScale = Vector3.Abs(scale);
        
        var faces = new List<BrushMeshFace>();
        
        foreach (var face in data.Faces)
        {
            var positions = face.VertexIds.Select(id => points[id]).ToArray();
            
            var local = positions.Select(p => new D(p.X, p.Y, p.Z)).ToArray();
            var metric = positions.Select(p => new D((double)p.X * metricScale.X,
                (double)p.Y * metricScale.Y, (double)p.Z * metricScale.Z)).ToArray();
            
            var normal = Normal(local);
            var metricNormal = Normal(metric);
            
            // Dominant-axis projection matches the six BrushBox directions, with an orthonormal basis on sloped faces.
            var ax = Math.Abs(metricNormal.X); var ay = Math.Abs(metricNormal.Y); var az = Math.Abs(metricNormal.Z);
            var reference = ax >= ay && ax >= az ? new D(0, 0, metricNormal.X >= 0 ? -1 : 1) :
                ay >= az ? new D(1, 0, 0) : new D(metricNormal.Z >= 0 ? 1 : -1, 0, 0);
            
            var u = (reference - metricNormal * D.Dot(reference, metricNormal)).Unit();
            var v = D.Cross(metricNormal, u);
            
            // A face-relative origin also keeps UVs representable for geometry far from local zero.
            var projected = metric.Select(point => (U: D.Dot(point - metric[0], u), V: D.Dot(point - metric[0], v))).ToArray();
            
            var minU = projected.Min(p => p.U); var maxV = projected.Max(p => p.V);
            
            var density = face.Settings.TextureScale ?? data.TextureScale;
            var offset = face.Settings.TextureOffset;
            
            var vertices = new float[positions.Length * 8];
            
            for (var i = 0; i < positions.Length; i++)
            {
                var texU = (float)((projected[i].U - minU) * density.X + offset.X);
                var texV = (float)((maxV - projected[i].V) * density.Y + offset.Y);

                if (!float.IsFinite(texU) || !float.IsFinite(texV))
                {
                    throw new InvalidDataException($"Brush face '{face.Id}' UV coordinates overflowed.");
                }
                
                var at = i * 8;
                
                vertices[at] = positions[i].X; vertices[at + 1] = positions[i].Y; vertices[at + 2] = positions[i].Z;
                vertices[at + 3] = (float)normal.X; vertices[at + 4] = (float)normal.Y; vertices[at + 5] = (float)normal.Z;
                vertices[at + 6] = texU; vertices[at + 7] = texV;
            }
            
            var indices = new List<uint>();
            
            for (var i = 1; i < positions.Length - 1; i++)
            {
                var area = D.Cross(local[i] - local[0], local[i + 1] - local[0]);

                if (D.Dot(area, area) == 0d)
                {
                    continue;
                }
                
                indices.Add(0);
                indices.Add((uint)(mirrored ? i + 1 : i));
                indices.Add((uint)(mirrored ? i : i + 1));
            }
            
            var texture = BrushFaceData.GetTexture(face.Settings, data.Texture, data.TextureFormat);
            faces.Add(new BrushMeshFace(face.Id, vertices, indices.ToArray(), texture.Name, texture.Format,
                face.Settings.SurfaceMode ?? data.SurfaceMode, face.Settings.AlphaCutoff ?? data.AlphaCutoff));
            
            continue;

            D Normal(D[] vert)
            {
                var norm = new D();

                for (var i = 1; i < vert.Length - 1; i++)
                {
                    norm += D.Cross(vert[i] - vert[0], vert[i + 1] - vert[0]);
                }
                
                return norm.Unit();
            }
        }
        
        return faces.ToArray();
    }
}