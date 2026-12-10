using System.Numerics;
using ProjectShockGL.Core;
using Silk.NET.OpenGL;

namespace ProjectShockGL.Rendering;

internal sealed class ShaderAssetBinding
{
    private readonly ShaderAsset _asset;
    internal bool IsUI { get; }
    private int _textureLimit = -1;
    private readonly Dictionary<string,Texture> _textures = new(StringComparer.Ordinal);
    private readonly IReadOnlyDictionary<string, string> _names;


    internal ShaderAssetBinding(ShaderAsset asset, IReadOnlyDictionary<string, string> names, bool ui = false)
    {
        _asset = asset;
        IsUI = ui;
        _names = names;
    }

    private object Value(string name, ShaderAssetParameter declaration, object? value)
    {
        object? normalized = declaration.Type switch
        {
            ShaderAssetParameterType.Bool when value is bool flag => flag ? 1 : 0,
            ShaderAssetParameterType.Bool when value is int flag && flag is 0 or 1 => flag,
            ShaderAssetParameterType.Int when value is int => value,
            ShaderAssetParameterType.Float when value is int number => (float)number,
            ShaderAssetParameterType.Float when value is float number && float.IsFinite(number) => value,
            ShaderAssetParameterType.Color when value is Color c => new Vector4(c.R, c.G, c.B, c.A),
            ShaderAssetParameterType.Color when value is Vector4 v && float.IsFinite(v.X) && float.IsFinite(v.Y) &&
                                                float.IsFinite(v.Z) && float.IsFinite(v.W) => value,
            ShaderAssetParameterType.Vector2 when value is Vector2 v && float.IsFinite(v.X) && float.IsFinite(v.Y) =>
                value,
            ShaderAssetParameterType.Vector3 when value is Vector3 v && float.IsFinite(v.X) && float.IsFinite(v.Y) &&
                                                  float.IsFinite(v.Z) => value,
            ShaderAssetParameterType.Texture when value == null || value is string || value is Texture => value,
            _ => throw new ArgumentException($"ShaderAsset parameter '{name}' requires {declaration.Type}.")
        };
        
        return normalized!;
    }

    private Dictionary<string, object?> Resolve(ShaderParameters? parameters)
    {
        var values =
            _asset.Parameters.ToDictionary(p => p.Key, p => (object?)p.Value.DefaultValue, StringComparer.Ordinal);

        if (parameters != null)
        {
            foreach (var pair in parameters.Values)
            {
                if (!_asset.Parameters.ContainsKey(pair.Key))
                {
                    throw new ArgumentException($"Unknown ShaderAsset parameter '{pair.Key}'.");
                }
                
                values[pair.Key] = pair.Value;
            }
        }

        foreach (var name in values.Keys.ToArray())
        {
            values[name] = Value(name, _asset.Parameters[name], values[name]);
        }
        
        return values;
    }

    internal void Apply(ShaderProgram program, ShaderParameters? parameters)
    {
        foreach (var (name, value) in Resolve(parameters))
        {
            if (_asset.Parameters[name].Type != ShaderAssetParameterType.Texture)
            {
                program.Write(_names[name], value!);
            }
        }
    }

    internal static ShaderParameters ConvertParameters(ShaderAsset asset, IReadOnlyDictionary<string, object> values) =>
        new ShaderAssetBinding(asset, new Dictionary<string, string>()).Convert(values);

    internal ShaderParameters Convert(IReadOnlyDictionary<string, object> values)
    {
        var result = new ShaderParameters();
        
        foreach (var (name, value) in values)
        {
            if (!_asset.Parameters.TryGetValue(name, out var parameter))
            {
                throw new InvalidDataException($"Unknown ShaderAsset parameter '{name}'.");
            }
            
            if (parameter.Type == ShaderAssetParameterType.Texture)
            {
                if (value is Texture texture)
                {
                    result.Set(name, texture);
                }
                else if (value is string reference)
                {
                    result.Set(name, reference);
                }
                else if (value is Newtonsoft.Json.Linq.JValue { Value: string referenceValue })
                {
                    result.Set(name, referenceValue);
                }
                else
                {
                    throw new InvalidDataException($"Texture parameter '{name}' requires a resource name.");
                }
            }
            else
                ShaderParameterJson.Add(result, name, value, parameter.Type switch
                {
                    ShaderAssetParameterType.Bool => UniformType.Bool, ShaderAssetParameterType.Int => UniformType.Int,
                    ShaderAssetParameterType.Float => UniformType.Float,
                    ShaderAssetParameterType.Color => UniformType.FloatVec4,
                    ShaderAssetParameterType.Vector2 => UniformType.FloatVec2, _ => UniformType.FloatVec3
                });
        }

        _ = Resolve(result);
        
        return result;
    }

    internal IDisposable? BindTextures(GL gl, ShaderProgram program, ShaderParameters? parameters, Texture fallback,
        Texture? excluded)
    {
        var values = Resolve(parameters);
        var textures = new List<(string Name, Texture Texture)>();
        
        foreach (var (name, value) in values)
        {
            if (_asset.Parameters[name].Type != ShaderAssetParameterType.Texture ||
                program.Location(_names[name]) < 0)
            {
                continue;
            }
            
            var texture = value switch
            {
                Texture t => t,
                string reference => LoadTexture(reference),
                _ => fallback
            };

            if (texture.Handle == 0)
            {
                throw new ObjectDisposedException($"Texture parameter '{name}'");
            }

            if (ReferenceEquals(texture, excluded))
            {
                texture = Content.GetWhitePixel();
            }
            
            textures.Add((_names[name], texture));
        }

        if (textures.Count == 0) return null;
        if (_textureLimit < 0) _textureLimit = gl.GetInteger(GetPName.MaxTextureImageUnits) - 2;
        if (textures.Count > _textureLimit)
        {
            throw new InvalidOperationException(
                "ShaderAsset uses too many textures (units 0 and 1 belong to the renderer).");
        }
        
        return new TextureScope(gl, program, textures);
    }

    private Texture LoadTexture(string name)
    {
        DetailAsset.ValidateReference(name, "ShaderAsset texture");
        if(name=="WhitePixel")return Content.GetWhitePixel();
        if(_textures.TryGetValue(name,out var cached)&&cached.Handle!=0)return cached;
        var root=Path.Combine(Content.Path,"Textures",name);
        var format=File.Exists(root+".png")?TextureFormat.Png:
            File.Exists(root+".jpg")?TextureFormat.Jpeg:throw new FileNotFoundException($"ShaderAsset texture '{name}' was not found.");
        return _textures[name]=Content.LoadTexture(name,format) ?? throw new FileNotFoundException($"ShaderAsset texture '{name}' was not found.");
    }
    private sealed class TextureScope : IDisposable
    {
        private readonly GL _gl;
        
        private readonly int _active;
        private readonly List<(int Unit, int Binding)> _previous = [];

        internal TextureScope(GL gl, ShaderProgram program, List<(string Name, Texture Texture)> textures)
        {
            _gl = gl;
            _active = gl.GetInteger(GetPName.ActiveTexture);
            
            try
            {
                for (var i = 0; i < textures.Count; i++)
                {
                    var unit = i + 2;
                    
                    gl.ActiveTexture((TextureUnit)((int)TextureUnit.Texture0 + unit));
                    
                    _previous.Add((unit, gl.GetInteger(GetPName.TextureBinding2D)));
                    
                    gl.BindTexture(TextureTarget.Texture2D, textures[i].Texture.Handle);
                    
                    program.Write(textures[i].Name, unit);
                }
            }
            catch
            {
                Dispose();
                throw;
            }
            finally
            {
                gl.ActiveTexture((TextureUnit)_active);
            }
        }

        public void Dispose()
        {
            foreach (var (unit, binding) in _previous)
            {
                _gl.ActiveTexture((TextureUnit)((int)TextureUnit.Texture0 + unit));
                _gl.BindTexture(TextureTarget.Texture2D, (uint)binding);
            }

            _gl.ActiveTexture((TextureUnit)_active);
        }
    }
}
