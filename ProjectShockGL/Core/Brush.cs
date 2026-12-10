using System.Numerics;
using ProjectShockGL.Rendering;
using ProjectShockGL.Tools;

namespace ProjectShockGL.Core;

/// <summary>A convex brush with a matching ConvexCollider and optional rigidbody simulation.</summary>
public sealed class Brush : Object
{
    private BrushData _data = BrushData.CreateBox();
    
    private int _revision;
    private int _meshRevision = -1;
    
    private Vector3 _meshScale;
    private bool _meshEditor;
    private Batch[] _batches = [];
    
    private readonly HashSet<(string, TextureFormat)> _failedTextures = [];
    private sealed record Batch(Mesh Mesh, string Texture, TextureFormat Format, SurfaceMode Mode, float Cutoff, bool NoDraw);

    public bool Movable
    {
        get => !IsStatic;
        set
        {
            if (!ConfigureStatic(!value))
            {
                return;
            }
            
            if (!value)
            {
                SimulatePhysics = false;
            }
        }
    }

    public bool SimulatePhysics
    {
        get => GetComponent<Rigidbody>() is { IsEnabled: true, IsDestroyed: false };
        set
        {
            if (IsRuntimeStaticLocked)
            {
                return;
            }
            
            if (!value)
            {
                RemoveComponent<Rigidbody>();
                return;
            }

            var body = GetComponent<Rigidbody>();
            
            if (body is { IsDestroyed: true })
            {
                RemoveComponent<Rigidbody>();
                body = null;
            }

            body ??= AddComponent<Rigidbody>();
            body.IsEnabled = true;
            
            Movable = true;
        }
    }
    
    public BrushData Data { get => CaptureData(); set => SetData(value); }

    public override void Create()
    {
        base.Create();
        
        AddComponent<ConvexCollider>().SetGeometry(_data);
        AddComponent<BrushRenderer>();
        IsStatic = true;
    }

    public void SetData(BrushData data)
    {
        ObjectDisposedException.ThrowIf(IsDestroyed, this);

        if (IsRuntimeStaticLocked)
        {
            return;
        }
        
        ArgumentNullException.ThrowIfNull(data);
        
        data.Validate();
        
        var copy = Copy(data);
        Movable = copy.Movable;
        SimulatePhysics = copy.SimulatePhysics;
        GetComponent<ConvexCollider>()?.SetGeometry(copy);
        _data = copy;
        
        _revision++;
        _failedTextures.Clear();
    }

    public BrushData CaptureData()
    {
        return Copy(_data) with { Movable = Movable, SimulatePhysics = SimulatePhysics };
    }

    private static BrushData Copy(BrushData data)
    {
        return data with
        {
            Vertices = data.Vertices.Select(vertex => vertex with { }).ToArray(),
            Faces = data.Faces
                .Select(face => face with { VertexIds = [.. face.VertexIds], Settings = face.Settings with { } })
                .ToArray()
        };
    }

    public override (Vector3 min, Vector3 max) GetLocalBounds()
    {
        var min = new Vector3(float.MaxValue); var max = new Vector3(float.MinValue);
        
        foreach (var vertex in _data.Vertices)
        {
            min = Vector3.Min(min, vertex.Position); max = Vector3.Max(max, vertex.Position);
        }
        
        return (min, max);
    }

    private void Prepare()
    {
        if (_meshRevision == _revision && _meshScale == Transform.Scale && _meshEditor == Application.IsEditor)
        {
            return;
        }
        
        var faces = BrushMesh.Build(_data, Transform.Scale);
        var hidden = _data.Faces.Where(face => face.Settings.NoDraw).Select(face => face.Id).ToHashSet();
        var created = new List<Batch>();
        
        try
        {
            foreach (var group in faces.Where(face => Application.IsEditor || !hidden.Contains(face.FaceId)).GroupBy(face => (face.Texture, face.TextureFormat, face.SurfaceMode,
                face.AlphaCutoff, NoDraw: Application.IsEditor && hidden.Contains(face.FaceId), Separate: face.SurfaceMode == SurfaceMode.Transparent ? face.FaceId : Guid.Empty)))
            {
                var vertices = new List<float>(); var indices = new List<uint>();
                
                foreach (var face in group)
                {
                    var first = (uint)(vertices.Count / 8);
                    
                    vertices.AddRange(face.Vertices);
                    indices.AddRange(face.Indices.Select(index => index + first));
                }
                
                created.Add(new Batch(Content.CreateMesh(vertices.ToArray(), indices.ToArray()), group.Key.Texture,
                    group.Key.TextureFormat, group.Key.SurfaceMode, group.Key.AlphaCutoff, group.Key.NoDraw));
            }
        }
        catch
        {
            Cleanup.Run(created.Select<Batch, Action>(batch => batch.Mesh.Dispose).ToArray());
            throw;
        }
        
        var previous = _batches;
        
        _batches = created.ToArray();
        
        _meshRevision = _revision;
        _meshScale = Transform.Scale;
        _meshEditor = Application.IsEditor;
        
        Cleanup.Run(previous.Select<Batch, Action>(batch => batch.Mesh.Dispose).ToArray());
    }

    private Texture ResolveTexture(string name, TextureFormat format)
    {
        if (Application.IsEditor && _failedTextures.Contains((name, format)))
        {
            return Content.GetWhitePixel();
        }
        
        try
        {
            return name == "WhitePixel" ? Content.GetWhitePixel() : Content.LoadTexture(name, format)
                ?? throw new FileNotFoundException($"Brush texture '{name}' ({format}) was not found.");
        }
        catch (Exception error) when (Application.IsEditor)
        {
            Log.PrintWarning($"Brush '{Name}', texture '{name}': {error.Message}");
            
            _failedTextures.Add((name, format));
            
            return Content.GetWhitePixel();
        }
    }

    public override void Destroy()
    {
        try
        {
            base.Destroy();
        }
        finally
        {
            if (IsDestroyed)
            {
                var previous = _batches;
                _batches = [];
                
                Cleanup.Run(previous.Select<Batch, Action>(batch => batch.Mesh.Dispose).ToArray());
            }
        }
    }

    private sealed class BrushRenderer : RenderComponent
    {
        public override void Render(RenderQueue queue)
        {
            var brush = (Brush)Owner;
            brush.Prepare();
            
            var data = brush._data;
            
            Lit = data.Lit;
            
            var marker = Application.IsEditor && brush._batches.Any(batch => batch.NoDraw)
                ? NoDrawPreview.Resolve() : default;
            foreach (var batch in brush._batches)
            {
                queue.Add(new MeshCommand
                {
                    LightmapSurface = new LightmapSurfaceId(brush.Guid, 0, false),
                    LightmapEligible = brush.IsStatic && !IsDebug,
                    StaticBatchEligible = brush.IsStatic && !IsDebug,
                    UseDynamicAmbient = !brush.IsStatic && !IsDebug,
                    Mesh = batch.Mesh, Texture = batch.NoDraw ? marker.Texture : brush.ResolveTexture(batch.Texture, batch.Format),
                    Position = brush.Transform.Position, Rotation = brush.Transform.Rotation, Scale = brush.Transform.Scale,
                    Color = batch.NoDraw ? marker.Color : data.Color, Lit = !batch.NoDraw && ResolveLit(), BackfaceCulling = data.BackfaceCulling,
                    SurfaceMode = batch.NoDraw ? SurfaceMode.Opaque : batch.Mode, AlphaCutoff = batch.Cutoff,
                    Shader = batch.NoDraw ? null : ResolveShader(), ShaderParameters = batch.NoDraw || ShaderAsset == null && Shader == null ? null : ShaderParameters.Snapshot(),
                    IgnoreDepth = IgnoreDepth, RenderOrder = RenderOrder
                });
            }
        }
    }
}