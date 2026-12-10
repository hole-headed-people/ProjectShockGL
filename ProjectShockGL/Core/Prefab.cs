using System.Numerics;
using Newtonsoft.Json;
using ProjectShockGL.Tools;

namespace ProjectShockGL.Core;

public static class Prefab
{
    internal static Placeable WithTransform(Placeable source, Vector3 position, Quaternion rotation)
    {
        var serializer = JsonSerializer.Create(JsonHelper.GetSettings());
        
        var json = Newtonsoft.Json.Linq.JObject.FromObject(source, serializer);
        
        json["Position"] = Newtonsoft.Json.Linq.JToken.FromObject(position, serializer);
        json["Rotation"] = Newtonsoft.Json.Linq.JToken.FromObject(rotation, serializer);
        
        return json.ToObject<Placeable>(serializer)!;
    }

    public static Object[] InstantiateAll(string name, World? world = null, Vector3? position = null, Quaternion? rotation = null)
    {
        return InstantiateAll(
            Content.LoadPrefabData(name) ?? throw new FileNotFoundException($"Prefab '{name}' not found."),
            world ?? Game.Instance.World, position, rotation, name);
    }

    public static Object[] InstantiateAll(PrefabData template, World world, Vector3? position = null, Quaternion? rotation = null)
    {
        return InstantiateAll(template, world, position, rotation, null);
    }

    private static Object[] InstantiateAll(PrefabData template, World world, Vector3? position, Quaternion? rotation,
        string? prefabName)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(world);

        if (template.Placeables == null || template.Placeables.Length == 0 || template.Placeables.Any(p => p == null))
        {
            throw new InvalidDataException("Prefab needs at least one placement.");
        }
        
        var origin = position ?? template.Pivot;
        var orientation = rotation ?? Quaternion.Identity;

        if (!float.IsFinite(orientation.LengthSquared()) || orientation.LengthSquared() < 1e-8f)
        {
            throw new ArgumentOutOfRangeException(nameof(rotation));
        }
        
        orientation = Quaternion.Normalize(orientation);
        EntityAssetReferences.Refresh();
        var prepared = ObjectLinks.Prepare(template.Placeables, world);
        var objectNames = template.Placeables.Select((source, index) => (source.Name, NewName: prepared[index].Name))
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Name))
            .ToDictionary(pair => pair.Name, pair => pair.NewName, StringComparer.Ordinal);
        
        var existing = world.GetAllObjects(true).ToHashSet();
        
        try
        {
            return prepared.Select((source, index) =>
            {
                var instance = Instantiate(source, world, origin + Vector3.Transform(source.Position, orientation),
                    Quaternion.Normalize(orientation * source.Rotation), null, null, prepared: true);

                if (prefabName != null)
                {
                    instance.SpawnSource = new ObjectSpawnSource(prefabName, index) { ObjectNames = objectNames };
                }

                return instance;
            }).ToArray();
        }
        catch (Exception error)
        {
            var errors = new List<Exception> { error };

            foreach (var created in world.GetAllObjects(true).Where(o => !existing.Contains(o)))
            {
                try
                {
                    created.Release();
                }
                catch (Exception cleanup)
                {
                    errors.Add(cleanup);
                }
            }

            if (errors.Count > 1)
            {
                throw new AggregateException("Prefab set creation failed.", errors);
            }
            
            throw;
        }
    }
    public static Object Instantiate(string name, World? world = null, Vector3? position = null, Quaternion? rotation = null)
    {
        world ??= Game.Instance.World;
        
        var source = Content.LoadPrefab(name) ?? throw new FileNotFoundException($"Prefab '{name}' not found.");
        
        var instance = Instantiate(source, world, position, rotation);
        instance.SpawnSource = new ObjectSpawnSource(name, 0)
        { ObjectNames = string.IsNullOrWhiteSpace(source.Name) ? null : new Dictionary<string, string> { [source.Name] = instance.Name } };
        return instance;
    }

    public static Object Instantiate(Placeable template, World world, Vector3? position = null, Quaternion? rotation = null)
    {
        return Instantiate(template, world, position, rotation, null, null);
    }

    internal static Object RestoreMember(string name, int index, World world, Guid guid, SavedObjectState state)
    {
        var template = Content.LoadPrefabData(name) ?? throw new FileNotFoundException($"Prefab '{name}' not found.");

        if (index < 0 || index >= template.Placeables.Length)
        {
            throw new InvalidDataException($"Prefab '{name}' has no member at index {index}.");
        }

        var source = template.Placeables[index];
        if (state.SpawnSource?.ObjectNames is { } names)
        {
            source = ObjectLinks.Remap(source, names);
        }
        return Instantiate(source, world, state.Position, state.Rotation, guid, state, prepared: true);
    }

    private static Object Instantiate(Placeable template, World world, Vector3? position, Quaternion? rotation,
        Guid? guid, SavedObjectState? state, bool prepared = false)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(world);
        
        var settings = JsonHelper.GetSettings();
        var copy = JsonConvert.DeserializeObject<Placeable>(JsonConvert.SerializeObject(template, settings), settings)!;
        if (!prepared && state == null)
        {
            copy = ObjectLinks.Prepare([copy], world)[0];
        }

        var placement = new Placeable
        {
            Guid = guid, AssetId = copy.AssetId, Name = state?.Name ?? copy.Name, Type = copy.Type, Path = copy.Path,
            Position = position ?? copy.Position, Rotation = rotation ?? copy.Rotation, Scale = state?.Scale ?? copy.Scale,
            IsActive = state?.IsActive ?? copy.IsActive, SimulatePhysics = copy.SimulatePhysics,
            RigidbodyMass = copy.RigidbodyMass,
            RigidbodyAngularDamping = copy.RigidbodyAngularDamping,
            RigidbodyConstraints = copy.RigidbodyConstraints,
            RenderSurfaces = copy.RenderSurfaces,
            BackfaceCulling = copy.BackfaceCulling,
            Layer = copy.Layer,
            CollidesWith = copy.CollidesWith,
            SurfaceType = copy.SurfaceType,
            Friction = copy.Friction,
            Brush = copy.Brush, ConvexBrush = copy.ConvexBrush, Properties = copy.Properties, Outputs = copy.Outputs
        };
        
        var existing = world.GetAllObjects(true).ToHashSet();
        
        try
        {
            return guid.HasValue ? LevelManager.RestoreObject(world, placement) : LevelManager.CreateObject(world, placement);
        }
        catch (Exception creationError)
        {
            var errors = new List<Exception> { creationError };
            
            foreach (var created in world.GetAllObjects(true).Where(o => !existing.Contains(o)))
            {
                try
                {
                    created.Release();
                }
                catch (Exception cleanupError)
                {
                    errors.Add(cleanupError);
                }
                
            }

            if (errors.Count > 1)
            {
                throw new AggregateException("Prefab creation and cleanup failed.", errors);
            }
            
            throw;
        }
    }
}
