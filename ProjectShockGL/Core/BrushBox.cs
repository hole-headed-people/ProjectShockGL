using System.Numerics;
using System.Collections.ObjectModel;
using ProjectShockGL.Rendering;

namespace ProjectShockGL.Core;

public class BrushBox : Object
{
    private Vector3 _size = Vector3.One;
    
    private float _textureScale = 1;
    
    private BoxCollider? _box;
    
    private Mesh? _mesh;
    
    private Vector3 _meshSize;
    private Vector3 _meshScale;
    private bool _meshEditor;
    
    private float _meshTextureScale;
    
    private readonly Dictionary<BrushFace, BrushFaceData> _faces = [];
    private readonly HashSet<(string Name, TextureFormat Format)> _failedTextures = [];
    
    private FaceBatch[] _faceBatches = [];
    
    private int _facesVersion;
    private int _meshFacesVersion = -1;
    
    private (string Name, TextureFormat Format) _meshTexture;
    
    private SurfaceMode _surfaceMode = SurfaceMode.Opaque;
    
    private float _alphaCutoff = 0.5f;
    
    private SurfaceMode _meshSurfaceMode;
    private float _meshAlphaCutoff;

    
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
    
    public Vector3 Size
    {
        get => _size;
        set
        {
            if (IsRuntimeStaticLocked)
            {
                return;
            }
            
            BrushBoxMesh.Validate(value, nameof(Size));
            
            _size = value;
            
            if (_box != null)
            {
                _box.HalfExtents = value * 0.5f;
            }
        }
    }
    
    public SurfaceMode SurfaceMode
    {
        get => _surfaceMode;
        set
        {
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
            _surfaceMode = value;
        }
    }

    public float AlphaCutoff
    {
        get => _alphaCutoff;
        set
        {
            if (!float.IsFinite(value) || value < 0 || value > 1) throw new ArgumentOutOfRangeException(nameof(value));
            _alphaCutoff = value;
        }
    }

    public string TextureName { get; set; } = "WhitePixel";
    
    public TextureFormat TextureFormat { get; set; } = TextureFormat.Jpeg;
    public Color Color { get; set; } = Color.White;
    
    public bool Lit { get; set; } = true;
    public ShaderAsset? ShaderAsset { get; set; }
    public ShaderParameters ShaderParameters { get; } = new();
    
    public float TextureScale
    {
        get => _textureScale;
        set
        {
            if (!float.IsFinite(value) || value <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(TextureScale));
            }
            
            _textureScale = value;
        }
    }

    public IReadOnlyDictionary<BrushFace, BrushFaceData> Faces { get; }

    private sealed record FaceBatch(Mesh Mesh, (string Name, TextureFormat Format) Texture, SurfaceMode SurfaceMode, float AlphaCutoff, bool NoDraw);

    public BrushBox()
    {
        Faces = new ReadOnlyDictionary<BrushFace, BrushFaceData>(_faces);
    }

    public override void Create()
    {
        base.Create();
        
        _box = AddComponent<BoxCollider>();
        _box.HalfExtents = Size * 0.5f;
        
        AddComponent<BrushRenderer>();
        
        IsStatic = !SimulatePhysics;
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
                ReleaseMeshes();
            }
        }
    }
    
    private void Prepare()
    {
        var textureKey = (TextureName, TextureFormat);

        if (_mesh != null && _meshSize == Size && _meshScale == Transform.Scale &&
            _meshTextureScale == TextureScale && _meshFacesVersion == _facesVersion && _meshTexture == textureKey &&
            _meshSurfaceMode == SurfaceMode && _meshAlphaCutoff == AlphaCutoff && _meshEditor == Application.IsEditor)
        {
            return;
        }

        var data = BrushBoxMesh.Build(Size, Transform.Scale, TextureScale, _faces);
        var created = new List<Mesh>();
        
        try
        {
            var fullMesh = Content.CreateMesh(data.Vertices, data.Indices);
            created.Add(fullMesh);
            
            var groups = Enumerable.Range(0, 6)
                .Where(index => Application.IsEditor || !_faces.TryGetValue((BrushFace)index, out var face) || !face.NoDraw)
                .GroupBy(index =>
            {
                _faces.TryGetValue((BrushFace)index, out var settings);
                
                var mode = settings?.SurfaceMode ?? SurfaceMode;
                
                return (Texture: BrushFaceData.GetTexture(settings, TextureName, TextureFormat),
                    Mode: mode, Cutoff: settings?.AlphaCutoff ?? AlphaCutoff,
                    Face: mode == SurfaceMode.Transparent ? index : -1, NoDraw: Application.IsEditor && settings?.NoDraw == true);
            }).ToArray();
            
            var batches = groups.Select(group =>
            {
                var faces = group.ToArray();
                var mesh = groups.Length == 1 && faces.Length == 6 ? fullMesh : Content.CreateMesh(
                    faces.SelectMany(index => data.Vertices.Skip(index * 32).Take(32)).ToArray(),
                    Enumerable.Range(0, faces.Length).SelectMany(index =>
                        new uint[] { (uint)(index * 4), (uint)(index * 4 + 1), (uint)(index * 4 + 2),
                            (uint)(index * 4), (uint)(index * 4 + 2), (uint)(index * 4 + 3) }).ToArray());
                
                if (mesh != fullMesh)
                {
                    created.Add(mesh);
                }
                
                return new FaceBatch(mesh, group.Key.Texture, group.Key.Mode, group.Key.Cutoff, group.Key.NoDraw);
            }).ToArray();

            ReleaseMeshes();
            
            _mesh = fullMesh;
            _faceBatches = batches;
            
            _meshSize = Size;
            _meshScale = Transform.Scale;
            _meshEditor = Application.IsEditor;
            _meshTextureScale = TextureScale;
            _meshFacesVersion = _facesVersion;
            
            _meshTexture = textureKey;
            _meshSurfaceMode = SurfaceMode;
            _meshAlphaCutoff = AlphaCutoff;
            
            _failedTextures.Clear();
        }
        catch
        {
            Cleanup.Run(created.Select<Mesh, Action>(mesh => mesh.Dispose).ToArray());
            
            throw;
        }
    }

    private Texture ResolveTexture((string Name, TextureFormat Format) key)
    {
        if (Application.IsEditor && _failedTextures.Contains(key))
        {
            return Content.GetWhitePixel();
        }
        
        try
        {
            return key.Name == "WhitePixel" ? Content.GetWhitePixel() : Content.LoadTexture(key.Name, key.Format)
                ?? throw new FileNotFoundException($"BrushBox texture '{key.Name}' ({key.Format}) was not found.");
        }
        catch (Exception error) when (Application.IsEditor)
        {
            Log.PrintWarning($"BrushBox '{Name}', texture '{key.Name}': {error.Message}");
            
            _failedTextures.Add(key);
            
            return Content.GetWhitePixel();
        }
    }

    private void ReleaseMeshes()
    {
        var owned = _faceBatches.Select(batch => batch.Mesh).Append(_mesh).OfType<Mesh>().Distinct().ToArray();
        
        _faceBatches = [];
        _mesh = null;
        
        Cleanup.Run(owned.Select<Mesh, Action>(mesh => mesh.Dispose).ToArray());
    }
    
    public void SetFace(BrushFace face, BrushFaceData? settings)
    {
        if (!Enum.IsDefined(face))
        {
            throw new ArgumentOutOfRangeException(nameof(face));
        }
        
        settings?.Validate();

        if (settings == null)
        {
            _faces.Remove(face);
        }
        else
        {
            _faces[face] = settings with { };
        }
        
        _facesVersion++;
        _failedTextures.Clear();
    }

    public void SetFaces(IReadOnlyDictionary<BrushFace, BrushFaceData> faces)
    {
        ArgumentNullException.ThrowIfNull(faces);
        
        var copy = faces.ToArray();
        
        foreach (var (face, settings) in copy)
        {
            if (!Enum.IsDefined(face) || settings == null)
            {
                throw new InvalidDataException("Invalid BrushBox face settings.");
            }
            
            settings.Validate();
        }
        
        _faces.Clear();

        foreach (var (face, settings) in copy)
        {
            _faces.Add(face, settings with { });
        }
        
        _facesVersion++;
        _failedTextures.Clear();
    }

    public Dictionary<BrushFace, BrushFaceData> CaptureFaces()
    {
        return _faces.ToDictionary(pair => pair.Key, pair => pair.Value with { });
    }

    private sealed class BrushRenderer : MeshComponent
    {
        public override void Render(RenderQueue queue)
        {
            var brush = (BrushBox)Owner;
            brush.Prepare();
            var originalShader = Shader;
            var marker = Application.IsEditor && brush._faceBatches.Any(batch => batch.NoDraw)
                ? NoDrawPreview.Resolve() : default;
            
            try
            {
                foreach (var batch in brush._faceBatches)
                {
                    Mesh = batch.Mesh;
                    Texture = batch.NoDraw ? marker.Texture : brush.ResolveTexture(batch.Texture);
                    Color = batch.NoDraw ? marker.Color : brush.Color;
                    Lit = !batch.NoDraw && brush.Lit;
                    Shader = batch.NoDraw ? null : originalShader;
                    ShaderAsset = batch.NoDraw ? null : brush.ShaderAsset;
                    ShaderParameters.CopyFrom(brush.ShaderParameters);
                    SurfaceMode = batch.NoDraw ? SurfaceMode.Opaque : batch.SurfaceMode;
                    AlphaCutoff = batch.AlphaCutoff;
                    
                    base.Render(queue);
                }
            }
            finally
            {
                Shader = originalShader;
                ShaderAsset = brush.ShaderAsset;
                Lit = brush.Lit;
                Color = brush.Color;
                Mesh = brush._mesh;
            }
        }
    }
}
