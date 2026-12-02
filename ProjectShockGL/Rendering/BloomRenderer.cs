using System.Numerics;
using Silk.NET.OpenGL;

namespace ProjectShockGL.Rendering;

internal sealed class BloomRenderer : IDisposable
{
    private const int MaxLevel = 4;
    
    private readonly GL _gl;
    
    private uint[] _framebuffers = new uint[(MaxLevel + 1) * 2];
    private uint[] _textures = new uint[(MaxLevel + 1) * 2];
    
    private int _width;
    private int _height;
    
    private int _firstLevel;
    private int _activeLevel;
    
    private float _radius = float.NaN;
    private float _blurRadius;
    
    private ShaderProgram _extract = null!;
    private ShaderProgram _downsample = null!;
    private ShaderProgram _blur = null!;

    internal int DrawCalls { get; private set; }

    public BloomRenderer(GL gl)
    {
        _gl = gl;
    }

    public void Prepare(int width, int height, float radius)
    {
        _extract = Content.LoadShaderProgram("PostProcess", "BloomExtract");
        _blur = Content.LoadShaderProgram("PostProcess", "BloomBlur");
        
        _firstLevel = radius > 2 ? 1 : 0;
        
        var level = _firstLevel;

        while (level < MaxLevel && radius / (1 << level) > 6 &&
               (Size(width, level) > 1 || Size(height, level) > 1))
        {
            level++;
        }

        if (level > _firstLevel)
        {
            _downsample = Content.LoadShaderProgram("PostProcess", "BloomDownsample");
        }
        
        if (_radius != radius || _activeLevel != level)
        {
            _radius = radius;
            _blurRadius = level == 0 ? radius : ReducedRadius(radius, 1 << level);
        }
        
        _activeLevel = level;
        
        var resized = width != _width || height != _height;
        var allocate = resized;

        for (var i = _firstLevel; i <= _activeLevel; i++)
        {
            allocate |= _textures[i * 2] == 0;
        }

        if (!allocate)
        {
            return;
        }

        var framebuffers = resized ? new uint[_framebuffers.Length] : (uint[])_framebuffers.Clone();
        var textures = resized ? new uint[_textures.Length] : (uint[])_textures.Clone();
        
        var draw = _gl.GetInteger(GetPName.DrawFramebufferBinding);
        var read = _gl.GetInteger(GetPName.ReadFramebufferBinding);
        var texture = _gl.GetInteger(GetPName.TextureBinding2D);
        
        try
        {
            for (var i = _firstLevel; i <= _activeLevel; i++)
            {
                if (textures[i * 2] != 0)
                {
                    continue;
                }
                
                for (var side = 0; side < 2; side++)
                {
                    var index = i * 2 + side;
                    
                    textures[index] = _gl.GenTexture();
                    
                    _gl.BindTexture(TextureTarget.Texture2D, textures[index]);
                    
                    unsafe
                    {
                        _gl.TexImage2D<byte>(TextureTarget.Texture2D, 0, InternalFormat.Rgba16f,
                            (uint)Size(width, i), (uint)Size(height, i), 0, PixelFormat.Rgba, PixelType.Float, null);
                    }
                    
                    _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)GLEnum.Linear);
                    _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)GLEnum.Linear);
                    _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)GLEnum.ClampToEdge);
                    _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)GLEnum.ClampToEdge);
                    
                    framebuffers[index] = _gl.GenFramebuffer();
                    
                    _gl.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffers[index]);
                   
                    _gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
                        TextureTarget.Texture2D, textures[index], 0);

                    if (_gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete)
                    {
                        throw new InvalidOperationException("Cannot create a bloom framebuffer.");
                    }
                }
            }

            if (resized)
            {
                Release();
            }
            
            _framebuffers = framebuffers;
            _textures = textures;
            
            _width = width;
            _height = height;
        }
        catch
        {
            for (var i = 0; i < textures.Length; i++)
            {
                if (framebuffers[i] != 0 && framebuffers[i] != _framebuffers[i])
                {
                    _gl.DeleteFramebuffer(framebuffers[i]);
                }

                if (textures[i] != 0 && textures[i] != _textures[i])
                {
                    _gl.DeleteTexture(textures[i]);
                }
            }
            
            throw;
        }
        finally
        {
            _gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, (uint)draw);
            _gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, (uint)read);
            _gl.BindTexture(TextureTarget.Texture2D, (uint)texture);
        }
    }

    private static int Size(int size, int level)
    {
        return Math.Max(1, (size + (1 << level) - 1) >> level);
    }

    // Account for the blur already introduced by reduction and linear reconstruction.
    private static float ReducedRadius(float radius, int scale)
    {
        var target = Math.Max(0, Variance(radius) / (scale * scale) - .25);
        
        var low = 0f;
        var high = radius / scale;
        
        for (var i = 0; i < 16; i++)
        {
            var middle = (low + high) * .5f;

            if (Variance(middle) < target)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }
        
        return (low + high) * .5f;
    }

    private static float Variance(float radius)
    {
        if (radius <= 0)
        {
            return 0;
        }
        
        var sigma = Math.Max(radius * .5f, .5f);

        var weight = 1f;
        var variance = 0f;
        
        for (var i = 1; i <= Math.Ceiling(radius); i++)
        {
            var sample = MathF.Exp(-i * i / (2 * sigma * sigma));
            
            weight += 2 * sample;
            variance += 2 * i * i * sample;
        }
        
        return variance / weight;
    }

    // The postprocessor owns the fullscreen VAO and restores GL state around these passes.
    public uint Render(uint source, uint vao, float threshold, float radius)
    {
        DrawCalls = 0;
        
        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.BindVertexArray(vao);
        _gl.UseProgram(_extract.Handle);
        
        _extract.Write("uTexture", 0);
        _extract.Write("uThreshold", threshold);
        _extract.Write("uDownsample", _firstLevel > 0 ? 1 : 0);
        _extract.Write("uTargetSize", new Vector2(Size(_width, _firstLevel), Size(_height, _firstLevel)));
        
        Draw(source, _firstLevel * 2);
        
        for (var level = _firstLevel + 1; level <= _activeLevel; level++)
        {
            _gl.UseProgram(_downsample.Handle);
            
            _downsample.Write("uTexture", 0);
            _downsample.Write("uTargetSize", new Vector2(Size(_width, level), Size(_height, level)));
            
            Draw(_textures[(level - 1) * 2], level * 2);
        }
        
        var target = _activeLevel * 2;

        if (radius <= 0)
        {
            return _textures[target];
        }
        
        _gl.UseProgram(_blur.Handle);
        
        _blur.Write("uTexture", 0);
        _blur.Write("uRadius", _blurRadius);
        _blur.Write("uStep", new Vector2(1f / Size(_width, _activeLevel), 0));
        
        Draw(_textures[target], target + 1);
        
        _blur.Write("uStep", new Vector2(0, 1f / Size(_height, _activeLevel)));
        
        Draw(_textures[target + 1], target);
        
        return _textures[target];
    }

    private void Draw(uint texture, int target)
    {
        var level = target / 2;
        
        _gl.Viewport(0, 0, (uint)Size(_width, level), (uint)Size(_height, level));
        
        _gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, _framebuffers[target]);
        _gl.BindTexture(TextureTarget.Texture2D, texture);
        
        _gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        
        DrawCalls++;
    }

    private void Release()
    {
        for (var i = 0; i < _textures.Length; i++)
        {
            if (_framebuffers[i] != 0)
            {
                _gl.DeleteFramebuffer(_framebuffers[i]);
            }

            if (_textures[i] != 0)
            {
                _gl.DeleteTexture(_textures[i]);
            }
            
            _framebuffers[i] = _textures[i] = 0;
        }
    }

    public void Dispose()
    {
        Release();
        
        _width = _height = 0;
        _radius = float.NaN;
    }
}