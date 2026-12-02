// Frozen full-resolution implementation used only for before/after GPU measurements.
using System.Numerics;
using Silk.NET.OpenGL;

namespace ProjectShockGL.Rendering;

internal sealed class ReferenceBloomRenderer : IDisposable
{
    private readonly GL _gl;
    
    private uint[] _framebuffers = new uint[2];
    private uint[] _textures = new uint[2];
    
    private int _width;
    private int _height;
    
    private ShaderProgram _extract = null!;
    private ShaderProgram _blur = null!;

    internal int DrawCalls { get; private set; }

    public ReferenceBloomRenderer(GL gl) => _gl = gl;

    public void Prepare(int width, int height)
    {
        _extract = Content.LoadShaderProgram("PostProcess", "BloomReferenceExtract");
        _blur = Content.LoadShaderProgram("PostProcess", "BloomReferenceBlur");

        if (_width == width && _height == height)
        {
            return;
        }

        var framebuffers = new uint[2];
        var textures = new uint[2];
        
        var draw = _gl.GetInteger(GetPName.DrawFramebufferBinding);
        var read = _gl.GetInteger(GetPName.ReadFramebufferBinding);
        var texture = _gl.GetInteger(GetPName.TextureBinding2D);
        
        try
        {
            for (var i = 0; i < 2; i++)
            {
                textures[i] = _gl.GenTexture();
                
                _gl.BindTexture(TextureTarget.Texture2D, textures[i]);
                
                unsafe
                {
                    _gl.TexImage2D<byte>(TextureTarget.Texture2D, 0, InternalFormat.Rgba16f,
                        (uint)width, (uint)height, 0, PixelFormat.Rgba, PixelType.Float, null);
                }
                _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)GLEnum.Linear);
                _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)GLEnum.Linear);
                _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)GLEnum.ClampToEdge);
                _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)GLEnum.ClampToEdge);
                
                framebuffers[i] = _gl.GenFramebuffer();
                
                _gl.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffers[i]);
                _gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
                    TextureTarget.Texture2D, textures[i], 0);

                if (_gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete)
                {
                    throw new InvalidOperationException("Cannot create a bloom framebuffer.");
                }
            }
            
            Release();
            
            _framebuffers = framebuffers;
            _textures = textures;
            
            _width = width;
            _height = height;
        }
        catch
        {
            for (var i = 0; i < 2; i++)
            {
                if (framebuffers[i] != 0)
                {
                    _gl.DeleteFramebuffer(framebuffers[i]);
                }

                if (textures[i] != 0)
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

    // The postprocessor owns the fullscreen VAO and restores GL state around these passes.
    public uint Render(uint source, uint vao, float threshold, float radius)
    {
        DrawCalls = 0;
        
        _gl.Viewport(0, 0, (uint)_width, (uint)_height);
        
        _gl.ActiveTexture(TextureUnit.Texture0);
        
        _gl.BindVertexArray(vao);
        _gl.UseProgram(_extract.Handle);
        
        _extract.Write("uTexture", 0);
        _extract.Write("uThreshold", threshold);
        
        Draw(source, 0);

        _gl.UseProgram(_blur.Handle);
        
        _blur.Write("uTexture", 0);
        _blur.Write("uRadius", radius);
        _blur.Write("uStep", new Vector2(1f / _width, 0));
        
        Draw(_textures[0], 1);
        
        _blur.Write("uStep", new Vector2(0, 1f / _height));
        
        Draw(_textures[1], 0);
        
        return _textures[0];
    }

    private void Draw(uint texture, int target)
    {
        _gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, _framebuffers[target]);
        _gl.BindTexture(TextureTarget.Texture2D, texture);
        _gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        
        DrawCalls++;
    }

    private void Release()
    {
        for (var i = 0; i < 2; i++)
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
    }
}