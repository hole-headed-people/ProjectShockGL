using System.Numerics;
using Newtonsoft.Json;
using ProjectShockGL;
using ProjectShockGL.Core;
using ProjectShockGL.Rendering;
using ProjectShockGL.Tools;

var count = 0;
Run("Box has shared vertices, unique stable identities, dimensions and outward quads", () =>
{
    var box = BrushData.CreateBox(new Vector3(2, 4, 6));
    Check(box.Vertices.Length == 8 && box.Faces.Length == 6);
    Check(box.Vertices.Select(v => v.Id).Concat(box.Faces.Select(f => f.Id)).Distinct().Count() == 14);
    Check(box.Vertices.All(v => MathF.Abs(v.Position.X) == 1 && MathF.Abs(v.Position.Y) == 2 && MathF.Abs(v.Position.Z) == 3));
    Vector3[] normals = [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ];
    var points = box.Vertices.ToDictionary(v => v.Id, v => v.Position);
    for (var i = 0; i < 6; i++)
    {
        var ids = box.Faces[i].VertexIds;
        Check(ids.Length == 4);
        var normal = Vector3.Normalize(Vector3.Cross(points[ids[1]] - points[ids[0]], points[ids[2]] - points[ids[0]]));
        Check(Vector3.Distance(normal, normals[i]) < .00001f);
    }
    box.Validate();
    Check(BrushData.CreateBox().Vertices.Length == 8);
});
Run("Box factory rejects nonpositive, non-finite and unrepresentable dimensions", () =>
{
    foreach (var size in new[] { Vector3.Zero, new Vector3(-1, 1, 1), new Vector3(float.NaN, 1, 1),
        new Vector3(1, float.PositiveInfinity, 1), new Vector3(float.Epsilon, 1, 1) })
        Throws<ArgumentOutOfRangeException>(() => BrushData.CreateBox(size));
});
Run("Geometry validation supports small, large and translated coordinates", () =>
{
    foreach (var scale in new[] { 1e-20f, .01f, 1f, 1e20f, float.MaxValue })
        BrushData.CreateBox(new Vector3(scale)).Validate();
    var box = BrushData.CreateBox();
    (box with { Vertices = box.Vertices.Select(v => v with { Position = v.Position + new Vector3(1000000) }).ToArray() }).Validate();
    Throws<InvalidDataException>(() => BrushData.CreateBox(new Vector3(1e-8f, 1, 1)));
});
Run("Validation preserves all data and vertex or face array order is irrelevant", () =>
{
    var box = BrushData.CreateBox();
    var before = Json(box);
    box.Validate();
    Check(Json(box) == before);
    var reordered = box with { Vertices = box.Vertices.Reverse().ToArray(), Faces = box.Faces.Reverse().ToArray() };
    reordered.Validate();
    Check(reordered.Faces[0].VertexIds.SequenceEqual(box.Faces[^1].VertexIds));
});
Run("JSON roundtrip preserves identities, reference order and per-face overrides", () =>
{
    var box = BrushData.CreateBox(new Vector3(2, 3, 4)) with
    {
        Texture = "Walls/Base", TextureFormat = TextureFormat.Png, TextureScale = new Vector2(2, 3),
        Color = new Color(.2f, .4f, .6f, .8f), Lit = false, BackfaceCulling = false,
        SurfaceMode = SurfaceMode.Transparent, AlphaCutoff = .25f
    };
    var face = box.Faces[0] with { Settings = new BrushFaceData
    {
        Texture = "Walls/Side", TextureFormat = TextureFormat.Jpeg, TextureScale = new Vector2(.5f, 4),
        TextureOffset = new Vector2(-2, .7f), SurfaceMode = SurfaceMode.Cutout, AlphaCutoff = .3f
    } };
    box = box with { Faces = [face, .. box.Faces.Skip(1)] };
    box.Validate();
    var restored = JsonConvert.DeserializeObject<BrushData>(Json(box), JsonHelper.GetSettings())!;
    restored.Validate();
    Check(Json(restored) == Json(box));
    Check(restored.Vertices.Select(v => v.Id).SequenceEqual(box.Vertices.Select(v => v.Id)));
    Check(restored.Faces[0].Settings == face.Settings);
    Check(restored.Faces[1].Settings.Texture == null); // Inheritance is explicit, never flattened during validation.
});
Run("Invalid identities, positions and missing references are rejected", () =>
{
    var box = BrushData.CreateBox();
    Reject(box with { Vertices = null! });
    Reject(box with { Faces = null! });
    Reject(box with { Vertices = box.Vertices.Take(3).ToArray() });
    Reject(box with { Faces = box.Faces.Take(3).ToArray() });
    Reject(Vertex(box, 0, box.Vertices[0] with { Id = Guid.Empty }));
    Reject(Vertex(box, 0, box.Vertices[0] with { Id = box.Vertices[1].Id }));
    Reject(Vertex(box, 0, box.Vertices[0] with { Position = new Vector3(float.NaN) }));
    Reject(Vertex(box, 0, box.Vertices[0] with { Position = new Vector3(float.PositiveInfinity) }));
    Reject(Vertex(box, 0, box.Vertices[0] with { Position = box.Vertices[1].Position }));
    Reject(Vertex(box, 0, null!));
    Reject(Face(box, 0, null!));
    Reject(Face(box, 0, box.Faces[0] with { Id = Guid.Empty }));
    Reject(Face(box, 0, box.Faces[0] with { Id = box.Faces[1].Id }));
    Reject(Face(box, 0, box.Faces[0] with { VertexIds = [Guid.NewGuid(), .. box.Faces[0].VertexIds.Skip(1)] }));
    Reject(Face(box, 0, box.Faces[0] with { VertexIds = [box.Faces[0].VertexIds[0], box.Faces[0].VertexIds[0], box.Faces[0].VertexIds[2]] }));
    Reject(Face(box, 0, box.Faces[0] with { VertexIds = null! }));
    Reject(Face(box, 0, box.Faces[0] with { VertexIds = box.Faces[0].VertexIds.Take(2).ToArray() }));
    var json = Json(box).Replace(box.Vertices[0].Id.ToString(), Guid.Empty.ToString());
    Reject(JsonConvert.DeserializeObject<BrushData>(json, JsonHelper.GetSettings())!);
});
Run("Open, duplicated, inward-facing and unused topology is rejected", () =>
{
    var box = BrushData.CreateBox();
    Reject(box with { Faces = box.Faces.Skip(1).ToArray() });
    Reject(box with { Faces = [.. box.Faces, box.Faces[0] with { Id = Guid.NewGuid() }] });
    Reject(Face(box, 0, box.Faces[0] with { VertexIds = box.Faces[0].VertexIds.Reverse().ToArray() }));
    Reject(box with { Faces = box.Faces.Select(f => f with { VertexIds = f.VertexIds.Reverse().ToArray() }).ToArray() });
    Reject(box with { Vertices = [.. box.Vertices, new BrushVertexData { Id = Guid.NewGuid(), Position = Vector3.Zero }] });
});
Run("Nonplanar, concave, self-intersecting and zero-volume forms are rejected", () =>
{
    var box = BrushData.CreateBox();
    Reject(Vertex(box, 6, box.Vertices[6] with { Position = box.Vertices[6].Position + Vector3.UnitX * .2f }));
    Reject(box with { Vertices = box.Vertices.Select(v => v with { Position = new Vector3(v.Position.X, v.Position.Y, 0) }).ToArray() });
    var crossed = box.Faces[0].VertexIds;
    Reject(Face(box, 0, box.Faces[0] with { VertexIds = [crossed[0], crossed[2], crossed[1], crossed[3]] }));
    Reject(Prism([new(0,0), new(2,0), new(2,1), new(1,1), new(1,2), new(0,2)]));
});
Run("Convex prisms and tetrahedra are accepted", () =>
{
    Prism([new(0,0), new(2,0), new(1,2)]).Validate();
    Prism(Enumerable.Range(0, 7).Select(i => new Vector2(MathF.Cos(i * MathF.Tau / 7), MathF.Sin(i * MathF.Tau / 7))).ToArray()).Validate();
    var vertices = new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ }
        .Select(p => new BrushVertexData { Id = Guid.NewGuid(), Position = p }).ToArray();
    new BrushData
    {
        Vertices = vertices,
        Faces = new[] { new[] {0,2,1}, new[] {0,1,3}, new[] {0,3,2}, new[] {1,2,3} }
            .Select(loop => new BrushPolygonData { Id = Guid.NewGuid(), VertexIds = loop.Select(i => vertices[i].Id).ToArray() }).ToArray()
    }.Validate();
});
Run("Coplanar face subdivision and shared collinear edge vertices are accepted", () =>
{
    var box = BrushData.CreateBox();
    var loop = box.Faces[0].VertexIds;
    (box with { Faces = [
        new BrushPolygonData { Id = Guid.NewGuid(), VertexIds = [loop[0], loop[1], loop[2]] },
        new BrushPolygonData { Id = Guid.NewGuid(), VertexIds = [loop[0], loop[2], loop[3]] }, .. box.Faces.Skip(1)] }).Validate();
    var points = box.Vertices.ToDictionary(v => v.Id, v => v.Position);
    var midpoint = new BrushVertexData { Id = Guid.NewGuid(), Position = (points[loop[0]] + points[loop[1]]) * .5f };
    var faces = box.Faces.Select(face =>
    {
        var refs = new List<Guid>();
        for (var i = 0; i < face.VertexIds.Length; i++)
        {
            var a = face.VertexIds[i]; var b = face.VertexIds[(i + 1) % face.VertexIds.Length];
            refs.Add(a);
            if ((a == loop[0] && b == loop[1]) || (a == loop[1] && b == loop[0])) refs.Add(midpoint.Id);
        }
        return face with { VertexIds = refs.ToArray() };
    }).ToArray();
    (box with { Vertices = [.. box.Vertices, midpoint], Faces = faces }).Validate();
});
Run("Affine transformations retain valid convex topology", () =>
{
    var random = new System.Random(1984);
    var box = BrushData.CreateBox();
    for (var i = 0; i < 128; i++)
    {
        var rotation = Quaternion.CreateFromYawPitchRoll(random.NextSingle() * 6, random.NextSingle() * 6, random.NextSingle() * 6);
        var scale = new Vector3(.1f + random.NextSingle() * 10, .1f + random.NextSingle() * 10, .1f + random.NextSingle() * 10);
        var offset = new Vector3(random.NextSingle() * 10, random.NextSingle() * 10, random.NextSingle() * 10);
        (box with { Vertices = box.Vertices.Select(v => v with { Position = Vector3.Transform(v.Position * scale, rotation) + offset }).ToArray() }).Validate();
    }
});
Run("Invalid global and per-face surface settings are rejected", () =>
{
    var box = BrushData.CreateBox();
    Reject(box with { Texture = null! });
    Reject(box with { TextureFormat = (TextureFormat)99 });
    Reject(box with { SurfaceMode = (SurfaceMode)99 });
    Reject(box with { AlphaCutoff = float.NaN });
    Reject(box with { AlphaCutoff = 2 });
    Reject(box with { Color = new Color(float.PositiveInfinity, 1, 1) });
    Reject(box with { TextureScale = new Vector2(0, 1) });
    foreach (var settings in new BrushFaceData[]
    {
        new() { TextureScale = new Vector2(-1, 1) }, new() { TextureOffset = new Vector2(float.NaN) },
        new() { AlphaCutoff = -1 }, new() { TextureFormat = (TextureFormat)99 }, new() { SurfaceMode = (SurfaceMode)99 }
    }) Reject(Face(box, 0, box.Faces[0] with { Settings = settings }));
    Reject(Face(box, 0, box.Faces[0] with { Settings = null! }));
});
Run("Render mesh preserves topology and matches BrushBox normals, UVs and scale", () =>
{
    var size = new Vector3(2, 4, 6); var scale = new Vector3(2, 3, 4);
    var data = BrushData.CreateBox(size);
    var before = Json(data);
    var faces = BrushMesh.Build(data, scale);
    var legacy = BrushBoxMesh.Build(size, scale, 1);
    Check(faces.Length == 6 && faces.Sum(face => face.Indices.Length) == 36);
    Check(Json(data) == before);
    for (var f = 0; f < 6; f++)
    {
        var face = faces[f];
        Check(face.FaceId == data.Faces[f].Id && face.SurfaceMode == SurfaceMode.Opaque);
        for (var i = 0; i < 4; i++)
        {
            var at = i * 8;
            var match = Enumerable.Range(0, 4).Single(j =>
                Enumerable.Range(0, 3).All(c => legacy.Vertices[f * 32 + j * 8 + c] == face.Vertices[at + c]));
            for (var c = 3; c < 8; c++) Check(MathF.Abs(legacy.Vertices[f * 32 + match * 8 + c] - face.Vertices[at + c]) < .0001f);
        }
    }
    var changed = Face(data, 0, data.Faces[0] with { Settings = new BrushFaceData
    { Texture = "Walls/Side", TextureFormat = TextureFormat.Png, TextureScale = new Vector2(2, 3),
        TextureOffset = new Vector2(.5f, -.25f), SurfaceMode = SurfaceMode.Transparent, AlphaCutoff = .7f } });
    var result = BrushMesh.Build(changed, scale);
    Check(result[0].Texture == "Walls/Side" && result[0].TextureFormat == TextureFormat.Png &&
        result[0].SurfaceMode == SurfaceMode.Transparent && result[0].AlphaCutoff == .7f);
    for (var i = 0; i < 4; i++)
    {
        Check(MathF.Abs(result[0].Vertices[i * 8 + 6] - (faces[0].Vertices[i * 8 + 6] * 2 + .5f)) < .0001f);
        Check(MathF.Abs(result[0].Vertices[i * 8 + 7] - (faces[0].Vertices[i * 8 + 7] * 3 - .25f)) < .0001f);
    }
    foreach (var invalid in new[] { Vector3.Zero, new Vector3(float.NaN, 1, 1) })
        Throws<InvalidDataException>(() => BrushMesh.Build(data, invalid));
});
Run("Polygon triangulation and mirrored scale retain outward-facing triangles", () =>
{
    var data = Prism(Enumerable.Range(0, 7).Select(i => new Vector2(MathF.Cos(i * MathF.Tau / 7), MathF.Sin(i * MathF.Tau / 7))).ToArray());
    foreach (var scale in new[] { Vector3.One, new Vector3(-2, 3, 4), new Vector3(-2, -3, 4) })
    {
        var mesh = BrushMesh.Build(data, scale);
        Check(mesh[0].Indices.Length == 15 && mesh[1].Indices.Length == 15);
        foreach (var face in mesh)
        {
            Vector3 P(uint i) => new(face.Vertices[i * 8] * scale.X, face.Vertices[i * 8 + 1] * scale.Y, face.Vertices[i * 8 + 2] * scale.Z);
            var normal = Vector3.Normalize(new Vector3(face.Vertices[3] / scale.X, face.Vertices[4] / scale.Y, face.Vertices[5] / scale.Z));
            for (var t = 0; t < face.Indices.Length; t += 3)
                Check(Vector3.Dot(Vector3.Cross(P(face.Indices[t + 1]) - P(face.Indices[t]),
                    P(face.Indices[t + 2]) - P(face.Indices[t])), normal) > 0);
        }
    }
});
Run("Runtime Brush owns defensive geometry snapshots and provides matching local bounds and a convex collider", () =>
{
    var world = new World();
    try
    {
        var brush = world.Spawn<Brush>();
        var data = BrushData.CreateBox(new Vector3(2, 4, 6));
        brush.SetData(data);
        var expected = Json(brush.CaptureData());
        data.Vertices[0] = data.Vertices[0] with { Position = Vector3.Zero };
        data.Faces[0].VertexIds[0] = Guid.Empty;
        var copy = brush.CaptureData();
        copy.Vertices[0] = copy.Vertices[0] with { Position = Vector3.Zero };
        Check(Json(brush.CaptureData()) == expected);
        Check(brush.GetLocalBounds() == (new Vector3(-1, -2, -3), new Vector3(1, 2, 3)));
        Check(brush.Collider is ConvexCollider && brush.GetComponent<Rigidbody>() == null && brush.IsStatic);
        Throws<InvalidDataException>(() => brush.SetData(new BrushData()));
        Check(Json(brush.CaptureData()) == expected);
    }
    finally { world.Clear(); }
});
Run("Convex hull rebuild stretches a corner, preserves materials, deterministic face IDs and source data", () =>
{
    var box = BrushData.CreateBox();
    box = box with { Faces = box.Faces.Select((face, i) => face with { Settings = new BrushFaceData
    {
        Texture = "Face" + i, TextureScale = new Vector2(i + 1), TextureOffset = new(.1f * i, .2f),
        SurfaceMode = SurfaceMode.Transparent, AlphaCutoff = .25f
    } }).ToArray() };
    var original = Json(box);
    var points = box.Vertices.Select((v,i) => i == 6 ? v with { Position = v.Position + new Vector3(.3f,.4f,.2f) } : v).ToArray();
    var hull = BrushHull.Rebuild(box, points);
    hull.Validate();
    Check(hull.Faces.Length > 6 && hull.Faces.Any(face => face.VertexIds.Length == 3));
    Check(Json(box) == original && hull.Vertices.Single(v => v.Id == points[6].Id).Position == points[6].Position);
    Check(Json(BrushHull.Rebuild(box, points)) == Json(hull));
    foreach(var face in hull.Faces)
    {
        var inherited = box.Faces.Single(f => f.Settings.Texture == face.Settings.Texture);
        Check(inherited.Settings == face.Settings);
        Check(inherited.VertexIds.Count(face.VertexIds.Contains) == box.Faces.Max(f => f.VertexIds.Count(face.VertexIds.Contains)));
        if (box.Faces.Any(f => f.VertexIds.ToHashSet().SetEquals(face.VertexIds)))
            Check(box.Faces.Single(f => f.VertexIds.ToHashSet().SetEquals(face.VertexIds)).Id == face.Id);
    }
    Check(Json(BrushHull.Rebuild(box, box.Vertices)) == original);
    Check(JsonConvert.DeserializeObject<BrushData>(Json(hull), JsonHelper.GetSettings()) is { } saved && Json(saved) == Json(hull));
});
Run("Convex hull rebuild handles inward corners, coplanar edits, degenerate edits and varied scales", () =>
{
    foreach (var size in new[] { .00001f, 1f, 100000f })
    {
        var box = BrushData.CreateBox(new Vector3(size));
        var points = box.Vertices.Select((v,i) => i == 6 ? v with { Position = Vector3.Zero } : v).ToArray();
        var cut = BrushHull.Rebuild(box, points);
        Check(cut.Vertices.Length == 7 && !cut.Vertices.Any(v => v.Id == points[6].Id));
        cut.Validate();
        var movedFace = box.Vertices.Select((v,i) => (i is 2 or 3 or 6 or 7) ? v with { Position = v.Position + new Vector3(0,size*.25f,0) } : v).ToArray();
        Check(BrushHull.Rebuild(box,movedFace).Faces.Select(f=>f.Id).SequenceEqual(box.Faces.Select(f=>f.Id)));
        var flat = box.Vertices.Select(v => v with { Position = v.Position with { Y = 0 } }).ToArray();
        Throws<InvalidDataException>(() => BrushHull.Rebuild(box,flat));
        points[6] = points[6] with { Position = points[0].Position };
        Throws<InvalidDataException>(() => BrushHull.Rebuild(box,points));
    }
    var source = BrushData.CreateBox();
    var random = new System.Random(12);
    for (var i=0;i<60;i++)
    {
        var edited = source.Vertices.Select((v,n) => n == i%8 ? v with
        { Position = v.Position + new Vector3((float)random.NextDouble()-.5f,(float)random.NextDouble()-.5f,(float)random.NextDouble()-.5f) } : v).ToArray();
        BrushHull.Rebuild(source,edited).Validate();
    }
});
Run("Slice produces closed convex halves, conserves volume and inherits face settings", () =>
{
    double Volume(BrushData data)
    {
        var points=data.Vertices.ToDictionary(v=>v.Id,v=>v.Position);
        double result=0;
        foreach(var face in data.Faces)
        for(var i=1;i<face.VertexIds.Length-1;i++)
        {
            var a=points[face.VertexIds[0]];var b=points[face.VertexIds[i]];var c=points[face.VertexIds[i+1]];
            result+=Vector3.Dot(a,Vector3.Cross(b,c))/6d;
        }
        return result;
    }
    foreach(var scale in new[]{.001f,1f,1000f})
    {
        var box=BrushData.CreateBox(new Vector3(scale));
        box=box with { Faces=box.Faces.Select((f,i)=>f with {Settings=new BrushFaceData {Texture="Face"+i,TextureScale=new(i+1),TextureOffset=new(.1f,.2f)}}).ToArray() };
        foreach(var normal in new[]{Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ,new Vector3(1,1,0),new Vector3(1,1,1)})
        foreach(var offset in new[]{0f,.1f})
        {
            var point=new Vector3(offset*scale);
            var before=Json(box);
            var (negative,positive)=BrushSlice.Split(box,point,normal);
            negative.Validate();positive.Validate();
            Check(Json(box)==before);
            Check(Math.Abs((Volume(negative)+Volume(positive))/Volume(box)-1)<.00001);
            Check(negative.Vertices.All(v=>Vector3.Dot(v.Position-point,normal)<=scale*.00001f));
            Check(positive.Vertices.All(v=>Vector3.Dot(v.Position-point,normal)>=-scale*.00001f));
            foreach(var part in new[]{negative,positive})
            {
                foreach(var face in part.Faces)
                {
                    var original=box.Faces.FirstOrDefault(f=>f.Id==face.Id);
                    Check(original==null ? face.Settings==new BrushFaceData() : face.Settings==original.Settings);
                }
                BrushMesh.Build(part,new Vector3(-2,3,.5f));
            }
            var repeat=BrushSlice.Split(box,point,normal);
            Check(Json(repeat.Negative)==Json(negative) && Json(repeat.Positive)==Json(positive));
        }
        Throws<InvalidDataException>(()=>BrushSlice.Split(box,new Vector3(scale),Vector3.UnitX));
        Throws<InvalidDataException>(()=>BrushSlice.Split(box,new Vector3(scale*.5f,0,0),Vector3.UnitX));
        Throws<InvalidDataException>(()=>BrushSlice.Split(box,Vector3.Zero,Vector3.Zero));
        Throws<InvalidDataException>(()=>BrushSlice.Split(box,Vector3.Zero,new Vector3(float.NaN,0,0)));
    }
    var source=BrushData.CreateBox();
    var hull=BrushHull.Rebuild(source,source.Vertices.Select((v,i)=>i==6?v with {Position=v.Position+new Vector3(.3f,.2f,.1f)}:v).ToArray());
    var split=BrushSlice.Split(hull,Vector3.Zero,new Vector3(1,2,-1));
    split.Negative.Validate();split.Positive.Validate();
});
Run("Insert Vertices creates one closed surface with a cut loop, no internal caps and persistent control points", () =>
{
    foreach(var scale in new[]{.00001f,1f,10000f})
    {
        var box=BrushData.CreateBox(new Vector3(scale));
        var before=Json(box);
        var inserted=BrushSlice.InsertVertices(box,Vector3.Zero,Vector3.UnitX);
        inserted.Validate();
        Check(inserted.Vertices.Length==12 && inserted.Faces.Length==10 && Json(box)==before);
        Check(inserted.Vertices.Count(v=>v.PreserveOnEdit)==4);
        Check(inserted.Faces.All(f=>!f.VertexIds.All(id=>inserted.Vertices.Single(v=>v.Id==id).Position.X==0)));
        Check(inserted.Vertices.Select(v=>v.Position).Aggregate(Vector3.Min)==new Vector3(-scale*.5f));
        Check(inserted.Vertices.Select(v=>v.Position).Aggregate(Vector3.Max)==new Vector3(scale*.5f));
        var restored=JsonConvert.DeserializeObject<BrushData>(Json(inserted),JsonHelper.GetSettings())!;
        Check(Json(restored)==Json(inserted) && !Json(box).Contains("PreserveOnEdit"));
        var corner=inserted.Vertices.Single(v=>v.Id==box.Vertices[6].Id);
        var moved=inserted.Vertices.Select(v=>v.Id==corner.Id ? v with{Position=v.Position+Vector3.UnitX*scale*.3f}:v).ToArray();
        var hull=BrushHull.Rebuild(inserted,moved);hull.Validate();
        Check(inserted.Vertices.Where(v=>v.PreserveOnEdit).All(v=>hull.Vertices.Any(p=>p.Id==v.Id && p.PreserveOnEdit)));
        Check(Json(BrushHull.Rebuild(inserted,moved))==Json(hull));
    }
});
Run("Multiple inserted loops keep face-interior and collinear controls after hull editing and reject swallowed vertices", () =>
{
    var box=BrushData.CreateBox();
    var inserted=BrushSlice.InsertVertices(box,Vector3.Zero,Vector3.UnitX);
    inserted=BrushSlice.InsertVertices(inserted,Vector3.Zero,Vector3.UnitY);
    inserted.Validate();
    var original=Json(inserted);
    var corner=box.Vertices[6].Id;
    var hull=BrushHull.Rebuild(inserted,inserted.Vertices.Select(v=>v.Id==corner?v with{Position=v.Position+Vector3.UnitX*.3f}:v).ToArray());
    hull.Validate();
    Check(inserted.Vertices.Where(v=>v.PreserveOnEdit).All(v=>hull.Vertices.Any(p=>p.Id==v.Id)));
    var protectedVertex=inserted.Vertices.First(v=>v.PreserveOnEdit && v.Position.X==0 && v.Position.Y!=0);
    Throws<InvalidDataException>(()=>BrushHull.Rebuild(inserted,inserted.Vertices.Select(v=>v.Id==protectedVertex.Id ? v with{Position=v.Position*.5f}:v).ToArray()));
    Check(Json(inserted)==original);
    foreach(var part in new[]{BrushSlice.Clip(inserted,Vector3.Zero,Vector3.UnitZ),BrushSlice.Clip(inserted,Vector3.Zero,Vector3.UnitZ,true)})part.Validate();
});
Run("Insert Vertices retains face materials and aligned UVs with signed nonuniform scale", () =>
{
    var box=BrushData.CreateBox();
    box=box with {Faces=box.Faces.Select((f,i)=>f with{Settings=new BrushFaceData{Texture="Face"+i,TextureScale=new Vector2(2,3),TextureOffset=new Vector2(.2f,.7f),NoDraw=i==1}}).ToArray()};
    var scale=new Vector3(-2,3,.5f);
    var inserted=BrushSlice.InsertVertices(box,Vector3.Zero,Vector3.UnitX,scale);
    var oldMeshes=BrushMesh.Build(box,scale).ToDictionary(f=>f.FaceId);
    var newMeshes=BrushMesh.Build(inserted,scale).ToDictionary(f=>f.FaceId);
    foreach(var face in inserted.Faces)
    {
        var parent=box.Faces.Single(f=>f.Settings.Texture==face.Settings.Texture);
        Check(face.Settings.TextureScale==parent.Settings.TextureScale && face.Settings.NoDraw==parent.Settings.NoDraw);
        for(var i=0;i<face.VertexIds.Length;i++)
        {
            var old=Array.IndexOf(parent.VertexIds,face.VertexIds[i]);if(old<0)continue;
            var a=oldMeshes[parent.Id].Vertices;var b=newMeshes[face.Id].Vertices;
            Check(Math.Abs(a[old*8+6]-b[i*8+6])<.0001f && Math.Abs(a[old*8+7]-b[i*8+7])<.0001f);
        }
    }
    var negative=BrushSlice.Clip(box,Vector3.Zero,Vector3.UnitX);
    var positive=BrushSlice.Clip(box,Vector3.Zero,Vector3.UnitX,true);
    Check(negative.Vertices.All(v=>v.Position.X<=0) && positive.Vertices.All(v=>v.Position.X>=0));
    Throws<InvalidDataException>(()=>BrushSlice.InsertVertices(box,Vector3.UnitX,Vector3.UnitX));
});Console.WriteLine($"All {count} brush checks passed.");

void Run(string name, Action action) { action(); count++; Console.WriteLine($"PASS: {name}"); }
static void Check(bool condition) { if (!condition) throw new Exception("Brush check failed."); }
static string Json(BrushData data) => JsonConvert.SerializeObject(data, JsonHelper.GetSettings());
static void Reject(BrushData brush) => Throws<InvalidDataException>(brush.Validate);
static void Throws<T>(Action action) where T : Exception
{
    try { action(); } catch (T) { return; }
    throw new Exception($"Expected {typeof(T).Name}.");
}
static BrushData Vertex(BrushData brush, int index, BrushVertexData vertex) =>
    brush with { Vertices = brush.Vertices.Select((v, i) => i == index ? vertex : v).ToArray() };
static BrushData Face(BrushData brush, int index, BrushPolygonData face) =>
    brush with { Faces = brush.Faces.Select((f, i) => i == index ? face : f).ToArray() };
static BrushData Prism(Vector2[] outline)
{
    var vertices = outline.Select(p => new Vector3(p, -.5f)).Concat(outline.Select(p => new Vector3(p, .5f)))
        .Select(p => new BrushVertexData { Id = Guid.NewGuid(), Position = p }).ToArray();
    var n = outline.Length;
    var loops = new List<int[]> { Enumerable.Range(0, n).Reverse().ToArray(), Enumerable.Range(n, n).ToArray() };
    for (var i = 0; i < n; i++) loops.Add([i, (i+1)%n, (i+1)%n+n, i+n]);
    return new BrushData
    {
        Vertices = vertices,
        Faces = loops.Select(loop => new BrushPolygonData { Id = Guid.NewGuid(), VertexIds = loop.Select(i => vertices[i].Id).ToArray() }).ToArray()
    };
}