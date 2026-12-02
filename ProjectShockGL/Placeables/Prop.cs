using System.Numerics;
using Newtonsoft.Json.Linq;
using ProjectShockGL.Core;
using ProjectShockGL.Rendering;

namespace ProjectShockGL.Placeables;

public class Prop : Entity
{
    private MeshComponent _meshComponent = null!;
    private Collider? _collider;

    public override void Create()
    {
        base.Create();
        
        _meshComponent = AddComponent<MeshComponent>();

        _meshComponent.BackfaceCulling = true;
        _meshComponent.Lit = true;

        _meshComponent.SurfaceMode = SurfaceMode.Opaque;
    }

    public override void Load(Dictionary<string, object> arguments)
    {
        base.Load(arguments);

        var collisionType = ColliderType.None;

        if (arguments.TryGetValue("CollisionType", out var collision) &&
            (!Enum.TryParse(collision?.ToString(), ignoreCase: true, out collisionType) ||
             !Enum.IsDefined(collisionType)))
        {
            throw new InvalidDataException($"Unknown Prop CollisionType '{collision}'. Expected None, Box, Sphere or Capsule.");
        }

        if (arguments.TryGetValue("Mesh", out var mesh))
        {
            var name = (string)mesh;
            
            if (!string.IsNullOrWhiteSpace(name))
            {
                _meshComponent.Mesh = Content.LoadMesh(name);
            }
        }

        if (arguments.TryGetValue("Texture", out var texture))
        {
            var name = (string)texture;

            if (!string.IsNullOrWhiteSpace(name))
            {
                _meshComponent.Texture = Content.LoadTexture(name);
            }
        }

        LoadShader(arguments);

        var model = _meshComponent.Mesh;

        SetCollision(model == null ? ColliderType.None : collisionType,
            model?.BoundsMin ?? Vector3.Zero, model?.BoundsMax ?? Vector3.Zero);
        
        if (_collider != null)
        {
            if (Rigidbody == null)
            {
                AddComponent<Rigidbody>();
            }
        }
        else
        {
            RemoveComponent<Rigidbody>();
        }
    }

    private void LoadShader(Dictionary<string, object> arguments)
    {
        var vertex = ShaderName(arguments, "VertexShader");
        var fragment = ShaderName(arguments, "FragmentShader");
        
        var values = new Dictionary<string, object>();

        if (arguments.TryGetValue("ShaderParameters", out var parameters) && parameters != null)
        {
            values = parameters switch
            {
                JObject json => json.ToObject<Dictionary<string, object>>()!,
                IDictionary<string, object> dictionary => new Dictionary<string, object>(dictionary),
                _ => throw new InvalidDataException("Prop ShaderParameters must be a JSON object.")
            };
        }

        ShaderProgram? shader = null;
        
        var converted = new ShaderParameters();

        if (vertex != null || fragment != null || values.Count > 0)
        {
            shader = Content.LoadShaderProgram(vertex ?? "Lit", fragment ?? "Lit");
            converted = shader.ConvertParameters(values);
        }

        _meshComponent.Shader = shader;
        _meshComponent.ShaderParameters.CopyFrom(converted);
    }

    private static string? ShaderName(Dictionary<string, object> arguments, string key)
    {
        if (!arguments.TryGetValue(key, out var value) || value == null)
        {
            return null;
        }

        if (value is not string name)
        {
            throw new InvalidDataException($"Prop {key} must be a shader name.");
        }
        
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }
    
    private void SetCollision(ColliderType type, Vector3 min, Vector3 max)
    {
        if (_collider != null)
        {
            RemoveComponent<Collider>();
            
            _collider = null;
        }

        var center = (min + max) * 0.5f;
        var halfExtents = (max - min) * 0.5f;

        switch (type)
        {
            case ColliderType.Box:
                var box = AddComponent<BoxCollider>();
                box.HalfExtents = halfExtents;
                
                _collider = box;
                
                break;
            case ColliderType.Sphere:
                var sphere = AddComponent<SphereCollider>();
                sphere.Radius = halfExtents.Length();
                
                _collider = sphere;
                
                break;
            case ColliderType.Capsule:
                var capsule = AddComponent<CapsuleCollider>();
                
                capsule.Radius = new Vector2(halfExtents.X, halfExtents.Z).Length();
                capsule.Height = 2 * (halfExtents.Y + capsule.Radius);
                
                _collider = capsule;
                
                break;
        }

        if (_collider != null)
        {
            _collider.Center = center;
        }
    }
}