using System.Numerics;
using ProjectShockGL.Rendering;
using Object = ProjectShockGL.Core.Object;

namespace ProjectShockGL;

public class World
{
    private readonly StaticBatcher _staticBatches = new();
    private readonly DetailRenderer _detailRenderer = new();
    
    private readonly RenderQueue _worldCommands = new();
    
    private readonly List<Object> _objects;
    private readonly Queue<Object> _spawnedObjects;
    
    private WorldLightmaps? _lightmaps;
    private LightmapBakeSettings _lightmapSettings = new();
    
    private Object[]? _cachedObjectsArray;
    
    private int _cachedObjectsVersion = -1;
    private int _objectsVersion;
    private int _clearVersion;
    
    private float _killY = -1000f;
    
    public bool StaticBatchingEnabled { get; set; } = true;
    public string? LightmapAsset => _lightmaps?.Asset;
    public LightmapBakeSettings LightmapSettings
    {
        get => _lightmapSettings;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            value.Validate();
            
            _lightmapSettings = value;
        }
    }

    public void ApplyLightmap(string? asset)
    {
        var next = asset == null ? null : Content.LoadLightmap(asset);
        var previous = _lightmaps;
        
        try
        {
            _staticBatches.Clear();
            _detailRenderer.Clear();
        }
        catch
        {
            next?.Dispose();
            throw;
        }
        
        _lightmaps = next;

        try
        {
            previous?.Dispose();
        }
        catch (Exception error)
        {
            Log.PrintError("The new lightmap was applied, but previous resources could not be fully released.",error);
        }
    }
    
    internal HashSet<Guid> RemovedSaveableObjects { get; } = [];
    public DetailCollection Details { get; } = new();
    public bool SaveLevelState { get; set; } = true;

    public float KillY
    {
        get => _killY;
        set
        {
            if (!float.IsFinite(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }

            _killY = value;
        }
    }
    
    public HashSet<Guid> HiddenEditorObjects { get; } = [];
    public HashSet<Guid> HiddenEditorDetails { get; } = [];

    public static HashSet<string> HiddenEditorGroups { get; } = new(StringComparer.Ordinal);

    public World()
    {
        _objects = [];
        _spawnedObjects = [];
    }

    public void Update(float deltaSeconds, bool simulate = true, float? unscaledDeltaSeconds = null)
    {
        var routines = simulate ? GetAllObjects(true).SelectMany(obj => obj.CaptureCoroutines()).ToArray() : [];
        
        if (simulate)
        {
            Details.Seal();
            foreach (var obj in GetAllObjects(true))
            {
                obj.CompletePlacement();
            }
        }

        while (_spawnedObjects.Count > 0)
        {
            var obj = _spawnedObjects.Dequeue();

            if (obj.IsDestroyed)
            {
                continue;
            }
            
            _objects.Add(obj);
            _objectsVersion++;
            
            if (simulate)
            {
                obj.CompletePlacement();
                obj.InitializeActivity();
                obj.TryStart();
            }
        }
        
        var objectsToUpdate = GetAllObjects();
        var clearVersion = _clearVersion;
        
        foreach (var obj in objectsToUpdate)
        {
            if (!simulate)
            {
                continue;
            }
            
            if (_clearVersion != clearVersion)
            {
                break;
            }

            obj.InitializeActivity();
            obj.TryStart();

            if (_clearVersion != clearVersion)
            {
                break;
            }

            if (obj.IsStatic && !Application.IsEditor)
            {
                continue;
            }
            
            if (!obj.IsDestroyed && obj.IsActive)
            {
                obj.Update(deltaSeconds);
            }
        }

        foreach (var routine in routines)
        {
            routine.Tick(deltaSeconds, unscaledDeltaSeconds ?? deltaSeconds);
        }

        if (simulate && !Application.IsEditor && deltaSeconds > 0f && _clearVersion == clearVersion)
        {
            foreach (var entity in objectsToUpdate.OfType<Core.Entity>())
            {
                if (_clearVersion != clearVersion)
                {
                    break;
                }

                entity.CheckKillY(KillY);
            }
        }

        if (_objects.RemoveAll(obj => obj.IsDestroyed) > 0)
        {
            _objectsVersion++;
        }
    }

    internal void RenderCameraCaptures()
    {
        foreach (var obj in GetAllObjects())
        {
            obj.RenderCameraCaptures(this);
        }
    }
    public void Render(RenderQueue queue, bool? debugOnly = null)
    {
        var batch = StaticBatchingEnabled && !Application.IsEditor && debugOnly != true;

        if (!batch && debugOnly != true)
        {
            _staticBatches.Clear();
        }
        
        var target = _worldCommands;
        
        try
        {
            foreach (var obj in _objects)
            {
                if (!obj.IsDestroyed && obj.IsActive)
                {
                    obj.Render(target, debugOnly);
                }
            }

            if (debugOnly != true)
            {
                _lightmaps?.Apply(_worldCommands.Commands);
            }

            if (batch)
            {
                _staticBatches.Submit(_worldCommands.Commands, queue);
            }
            else
            {
                foreach (var command in _worldCommands.Commands)
                {
                    queue.Add(command);
                }
            }

            if (debugOnly != true)
            {
                _detailRenderer.Submit(Details, queue, _lightmaps, HiddenEditorDetails);
            }
        }
        finally
        {
            _worldCommands.Clear();
        }
    }
    public void DebugRender(DebugDraw draw)
    {
        if (!Application.IsEditor && !Application.IsDebug)
        {
            return;
        }

        foreach (var obj in GetAllObjects())
        {
            obj.DrawDebug(draw, false);
        }
    }

    public void DebugRenderSelected(DebugDraw draw, IEnumerable<Object> selected)
    {
        if (!Application.IsEditor)
        {
            return;
        }

        var objects = GetAllObjects().ToHashSet();

        foreach (var obj in selected.Distinct().ToArray())
        {
            if (objects.Contains(obj))
            {
                obj.DrawDebug(draw, true);
            }
        }
    }

    public T? Spawn<T>(Type? type) where T : Object
    {
        return Spawn<T>(type, null, type == null ? null : new ObjectSpawnSource(ClassName: type.AssemblyQualifiedName));
    }

    internal T? Spawn<T>(Type? type, Guid? guid, ObjectSpawnSource? source = null) where T : Object
    {
        if (type == null || !typeof(T).IsAssignableFrom(type))
        {
            return null;
        }

        if (Activator.CreateInstance(type) is not T obj)
        {
            return null;
        }
        
        return SpawnObject(obj, guid, source);
    }
    
    public T Spawn<T>() where T : Object, new()
    {
        return SpawnObject(new T(), null, new ObjectSpawnSource(ClassName: typeof(T).AssemblyQualifiedName));
    }

    internal T Spawn<T>(Guid? guid) where T : Object, new()
    {
        return SpawnObject(new T(), guid);
    }

    private T SpawnObject<T>(T obj, Guid? guid, ObjectSpawnSource? source = null) where T : Object
    {
        obj.Guid = guid is { } id && id != Guid.Empty ? id : Guid.NewGuid();
        
        obj.SpawnSource = source;
        obj.OwningWorld = this;
        
        _spawnedObjects.Enqueue(obj);

        try
        {
            CreateObject(obj);
        }
        catch
        {
            RemovedSaveableObjects.Remove(obj.Guid);
            throw;
        }

        if (obj.IsDestroyed)
        {
            RecordRemoval(obj);
        }
        else
        {
            RemovedSaveableObjects.Remove(obj.Guid);
            obj.OwningWorld = this;
        }
        
        return obj;
    }

    internal void RecordRemoval(Object obj)
    {
        if (obj.Saveable && !Application.IsEditor)
        {
            RemovedSaveableObjects.Add(obj.Guid);
        }
    }

    public T Spawn<T>(Vector3 position, Quaternion rotation) where T : Object, new()
    {
        var obj = Spawn<T>();
        
        obj.Transform.Position = position;
        obj.Transform.Rotation = rotation;
        
        return obj;
    }

    private static void CreateObject(Object obj)
    {
        try
        {
            obj.Create();
        }
        
        catch (Exception creationError)
        {
            try
            {
                obj.Release();
            }
            catch (Exception cleanupError)
            {
                throw new AggregateException(creationError, cleanupError);
            }
            
            throw;
        }
    }

    public void Destroy(Object? obj)
    {
        if (obj == null || obj.IsDestroyed)
        {
            return;
        }

        if (obj.IsStatic && !Application.IsEditor)
        {
            return;
        }
        
        obj.Release();
    }
    
    public void MoveToIndex(Object obj, int index)
    {
        var active = _objects.Where(item => !item.IsDestroyed).ToList();
        var pending = _spawnedObjects.Where(item => !item.IsDestroyed).ToList();

        if (!active.Remove(obj) && !pending.Remove(obj))
        {
            throw new InvalidOperationException("The object is not in this world.");
        }
        
        index = Math.Clamp(index, 0, active.Count + pending.Count);

        if (index <= active.Count)
        {
            active.Insert(index, obj);
        }
        else
        {
            pending.Insert(index - active.Count, obj);
        }
        
        _objects.Clear();
        _objects.AddRange(active);
        _spawnedObjects.Clear();

        foreach (var item in pending)
        {
            _spawnedObjects.Enqueue(item);
        }
        
        _objectsVersion++;
        _cachedObjectsArray = null;
    }

    public void Clear()
    {
        var objects = _objects.Concat(_spawnedObjects).Distinct().ToArray();
        
        _objects.Clear();
        _spawnedObjects.Clear();
        
        RemovedSaveableObjects.Clear();
        HiddenEditorObjects.Clear();
        HiddenEditorDetails.Clear();
        
        Details.Reset();
        
        _objectsVersion++;
        _clearVersion++;
        
        _cachedObjectsArray = null;

        List<Exception> errors = [];
        
        _worldCommands.Clear();

        try
        {
            _staticBatches.Clear();
        }
        catch (Exception error)
        {
            errors.Add(error);
        }

        try
        {
            _detailRenderer.Clear();
        }
        catch (Exception error)
        {
            errors.Add(error);
        }

        try
        {
            _lightmaps?.Dispose();
        }
        catch (Exception error)
        {
            errors.Add(error);
        }
        
        _lightmaps = null;

        foreach (var obj in objects)
        {
            obj.OwningWorld = null;
        }
        
        foreach (var obj in objects)
        {
            if (!obj.IsDestroyed)
            {
                try
                {
                    obj.Release();
                }
                catch (Exception error)
                {
                    errors.Add(error);
                }
            }
        }

        if (errors.Count > 0)
        {
            throw new AggregateException("World cleanup failed.", errors);
        }
    }

    public T? Find<T>() where T : Object
    {
        foreach (var obj in GetAllObjects(true))
        {
            if (!obj.IsDestroyed && obj is T match)
            {
                return match;
            }
        }
        
        return null;
    }

    public T[] FindAll<T>() where T : Object
    {
        var list = new List<T>();

        foreach (var obj in GetAllObjects(true))
        {
            if (!obj.IsDestroyed && obj is T match)
            {
                list.Add(match);
            }
        }
        
        return list.ToArray();
    }

    public Object? Find(string name)
    {
        foreach (var obj in GetAllObjects(true))
        {
            if (!obj.IsDestroyed && obj.Name == name)
            {
                return obj;
            }
        }
        
        return null;
    }

    public Object[] FindAll(string name)
    {
        var list = new List<Object>();

        foreach (var obj in GetAllObjects(true))
        {
            if (!obj.IsDestroyed && obj.Name == name)
            {
                list.Add(obj);
            }
        }
        
        return list.ToArray();
    }
    
    public Rendering.LightmapGeometry PrepareLightmapGeometry(LightmapPreparationOptions? options = null)
    {
        return LightmapGeometry.Prepare(this, options);
    }

    public Object[] GetAllObjects(bool includePending = false)
    {
        if (includePending)
        {
            return _objects.Concat(_spawnedObjects).Where(obj => !obj.IsDestroyed).ToArray();
        }
        if (_cachedObjectsArray != null && _cachedObjectsVersion == _objectsVersion)
        {
            return _cachedObjectsArray;
        }

        _cachedObjectsArray = _objects.ToArray();
        _cachedObjectsVersion = _objectsVersion;

        return _cachedObjectsArray;
    }

    internal void ReplaceWith(World replacement)
    {
        if (ReferenceEquals(this, replacement))
        {
            return;
        }

        var objects = replacement.GetAllObjects(includePending: true);
        
        replacement._staticBatches.Clear();
        replacement._detailRenderer.Clear();
        
        Clear();
        Details.TakeFrom(replacement.Details);
        
        _lightmapSettings = replacement.LightmapSettings;
        _lightmaps = replacement._lightmaps;
        
        replacement._lightmaps = null;
        
        replacement._objects.Clear();
        replacement._spawnedObjects.Clear();
        replacement._objectsVersion++;

        RemovedSaveableObjects.UnionWith(replacement.RemovedSaveableObjects);
        
        replacement.RemovedSaveableObjects.Clear();

        foreach (var obj in objects)
        {
            obj.OwningWorld = this;
            
            _spawnedObjects.Enqueue(obj);
        }
    }
}
