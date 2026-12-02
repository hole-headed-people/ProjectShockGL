using System.Numerics;
using Silk.NET.OpenGL;

namespace ProjectShockGL.Rendering;

internal sealed class PostProcessor : IDisposable
{
    private readonly GL _gl;

    private uint _framebuffer;
    private uint _color;
    private uint _depth;
    private uint _vao;
    
    private int _width;
    private int _height;
    
    private int _destination;
    private int _readFramebuffer;
    
    internal int DrawCalls { get; private set; }
    private bool _capturing;
    
    private ShaderProgram _shader = null!;
    
    private readonly ShaderParameters _parameters = new();

    private readonly float _resolutionScale;
    private readonly GLEnum _filter;
    private readonly int[] _viewport = new int[4];
    private bool _applyEffects;
    private bool _typedEffects;
    private readonly BloomRenderer _bloom;
    private float _bloomIntensity;
    private float _bloomThreshold;
    private float _bloomRadius;

    public PostProcessor(GL gl)
    {
        _gl = gl;
        _bloom = new BloomRenderer(gl);
        
        var scale = Settings.GetFloat("Rendering", "ResolutionScale", 1f);
        _resolutionScale = float.IsFinite(scale) ? Math.Clamp(scale, 0.1f, 1f) : 1f;
        
        var filter = Settings.GetString("Rendering", "ResolutionFilter", "Linear");
        _filter = filter.Equals("Nearest", StringComparison.OrdinalIgnoreCase) ? GLEnum.Nearest : GLEnum.Linear;
    }

    public void Begin(int width, int height)
    {
        DrawCalls = 0;
        if (_capturing)
        {
            throw new InvalidOperationException("A world pass is already active.");
        }

        if ((!PostProcessSettings.Enabled && _resolutionScale == 1f) || width <= 0 || height <= 0)
        {
            return;
        }

        _applyEffects = PostProcessSettings.Enabled;
        _typedEffects = PostProcessSettings.Mode == ProjectShockGL.Core.PostProcessMode.Effects;
        _bloomIntensity = 0;
        
        if (_applyEffects)
        {
            _shader = PostProcessSettings.Shader ?? Content.LoadShaderProgram("PostProcess");
        
            ObjectDisposedException.ThrowIf(_shader.Handle == 0, _shader);
            
            _parameters.CopyFrom(PostProcessSettings.Parameters);
            if (_typedEffects)
            {
                PostProcessSettings.Effects.WriteParameters(_parameters);
                var bloom = PostProcessSettings.Effects.Bloom;
                _bloomIntensity = bloom.Enabled && float.IsFinite(bloom.Intensity) ? Math.Clamp(bloom.Intensity, 0, 16) : 0;
                _bloomThreshold = float.IsFinite(bloom.Threshold) ? Math.Clamp(bloom.Threshold, 0, 16) : .8f;
                _bloomRadius = float.IsFinite(bloom.Radius) ? Math.Clamp(bloom.Radius, 0, 64) : 1;
            }
        }

        _gl.GetInteger(GetPName.Viewport, _viewport.AsSpan());
        
        width = Math.Max(1, (int)MathF.Round(width * _resolutionScale));
        height = Math.Max(1, (int)MathF.Round(height * _resolutionScale));
        
        _destination = _gl.GetInteger(GetPName.DrawFramebufferBinding);
        _readFramebuffer = _gl.GetInteger(GetPName.ReadFramebufferBinding);

        if (_width != width || _height != height)
        {
            Resize(width, height);
        }
        
        if (_bloomIntensity > 0) _bloom.Prepare(width, height, _bloomRadius);
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _framebuffer);
        _gl.Viewport(0, 0, (uint)width, (uint)height);
        
        _gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        
        _capturing = true;
    }

    private void Resize(int width, int height)
    {
        uint framebuffer = 0;
        uint color = 0;
        uint depth = 0;
        
        var texture = _gl.GetInteger(GetPName.TextureBinding2D);
        var renderbuffer = _gl.GetInteger(GetPName.RenderbufferBinding);
        
        try
        {
            framebuffer = _gl.GenFramebuffer();
            _gl.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
            
            color = _gl.GenTexture();
            _gl.BindTexture(TextureTarget.Texture2D, color);
            
            unsafe
            {
                _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, (uint)width, (uint)height,
                    0, PixelFormat.Rgba, PixelType.UnsignedByte, null);
            }
            
            _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)_filter);
            _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)_filter);
            _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)GLEnum.ClampToEdge);
            _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)GLEnum.ClampToEdge);
            _gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
                TextureTarget.Texture2D, color, 0);
            
            depth = _gl.GenRenderbuffer();
            
            _gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, depth);
            _gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.Depth24Stencil8, (uint)width, (uint)height);
            _gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthStencilAttachment,
                RenderbufferTarget.Renderbuffer, depth);

            if (_gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete)
            {
                throw new InvalidOperationException("Cannot create the world postprocessing framebuffer.");
            }

            if (_vao == 0)
            {
                _vao = _gl.GenVertexArray();
            }

            ReleaseTarget();
            
            (_framebuffer, _color, _depth) = (framebuffer, color, depth);
            (_width, _height) = (width, height);
        }
        catch
        {
            if (framebuffer != 0)
            {
                _gl.DeleteFramebuffer(framebuffer);
            }

            if (color != 0)
            {
                _gl.DeleteTexture(color);
            }

            if (depth != 0)
            {
                _gl.DeleteRenderbuffer(depth);
            }
            
            throw;
        }
        finally
        {
            _gl.BindTexture(TextureTarget.Texture2D, (uint)texture);
            _gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, (uint)renderbuffer);
            
            RestoreFramebuffer();
        }
    }

    public void End(float time, float unscaledTime)
    {
        if (!_capturing)
        {
            return;
        }
        
        _capturing = false;
        
        var depthTest = _gl.IsEnabled(EnableCap.DepthTest);
        var cull = _gl.IsEnabled(EnableCap.CullFace);
        var blend = _gl.IsEnabled(EnableCap.Blend);
        var scissor = _gl.IsEnabled(EnableCap.ScissorTest);
        var program = _gl.GetInteger(GetPName.CurrentProgram);
        var vao = _gl.GetInteger(GetPName.VertexArrayBinding);
        var activeTexture = _gl.GetInteger(GetPName.ActiveTexture);
        
        _gl.ActiveTexture(TextureUnit.Texture0);
        
        var texture = _gl.GetInteger(GetPName.TextureBinding2D);
        var bloomBinding = 0;
        if (_bloomIntensity > 0)
        {
            _gl.ActiveTexture(TextureUnit.Texture1);
            bloomBinding = _gl.GetInteger(GetPName.TextureBinding2D);
            _gl.ActiveTexture(TextureUnit.Texture0);
        }
        
        try
        {
            _gl.Disable(EnableCap.ScissorTest);
            
            _gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _framebuffer);
            _gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, (uint)_destination);
            _gl.BlitFramebuffer(0, 0, _width, _height, _viewport[0], _viewport[1],
                _viewport[0] + _viewport[2], _viewport[1] + _viewport[3],
                ClearBufferMask.DepthBufferBit, BlitFramebufferFilter.Nearest);
            
            _gl.Viewport(_viewport[0], _viewport[1], (uint)_viewport[2], (uint)_viewport[3]);

            if (!_applyEffects)
            {
                _gl.BlitFramebuffer(0, 0, _width, _height, _viewport[0], _viewport[1],
                    _viewport[0] + _viewport[2], _viewport[1] + _viewport[3],
                    ClearBufferMask.ColorBufferBit, (BlitFramebufferFilter)_filter);
                return;
            }

            _gl.Disable(EnableCap.DepthTest);
            _gl.Disable(EnableCap.CullFace);
            _gl.Disable(EnableCap.Blend);
            
            if (_bloomIntensity > 0)
            {
                var bloomTexture = _bloom.Render(_color, _vao, _bloomThreshold, _bloomRadius);
                DrawCalls += _bloom.DrawCalls;
                _gl.ActiveTexture(TextureUnit.Texture1);
                _gl.BindTexture(TextureTarget.Texture2D, bloomTexture);
                _gl.ActiveTexture(TextureUnit.Texture0);
                _gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, (uint)_destination);
                _gl.Viewport(_viewport[0], _viewport[1], (uint)_viewport[2], (uint)_viewport[3]);
            }
            _gl.UseProgram(_shader.Handle);
            
            _shader.Apply(_parameters);
            if (_typedEffects)
            {
                _shader.Write("uBloomTexture", 1);
                _shader.Write("uBloomIntensity", _bloomIntensity);
            }
            
            _shader.Write("uTexture", 0);
            _shader.Write("uTime", time);
            _shader.Write("uUnscaledTime", unscaledTime);
            _shader.Write("uScreenSize", new Vector2(_width, _height));
            _shader.Write("uTexelSize", new Vector2(1f / _width, 1f / _height));
            
            _gl.BindTexture(TextureTarget.Texture2D, _color);
            _gl.BindVertexArray(_vao);
            _gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
            DrawCalls++;
        }
        finally
        {
            RestoreFramebuffer();
            _gl.Viewport(_viewport[0], _viewport[1], (uint)_viewport[2], (uint)_viewport[3]);
            
            _gl.BindVertexArray((uint)vao);
            if (_bloomIntensity > 0)
            {
                _gl.ActiveTexture(TextureUnit.Texture1);
                _gl.BindTexture(TextureTarget.Texture2D, (uint)bloomBinding);
            }
            _gl.ActiveTexture(TextureUnit.Texture0);
            _gl.BindTexture(TextureTarget.Texture2D, (uint)texture);
            
            _gl.ActiveTexture((TextureUnit)activeTexture);
            
            _gl.UseProgram((uint)program);
            
            Restore(EnableCap.DepthTest, depthTest);
            Restore(EnableCap.CullFace, cull);
            Restore(EnableCap.Blend, blend);
            Restore(EnableCap.ScissorTest, scissor);
        }
    }

    private void Restore(EnableCap capability, bool enabled)
    {
        if (enabled)
        {
            _gl.Enable(capability);
        }
        else
        {
            _gl.Disable(capability);
        }
    }

    private void RestoreFramebuffer()
    {
        _gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, (uint)_destination);
        _gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, (uint)_readFramebuffer);
    }

    private void ReleaseTarget()
    {
        if (_framebuffer != 0)
        {
            _gl.DeleteFramebuffer(_framebuffer);
        }

        if (_color != 0)
        {
            _gl.DeleteTexture(_color);
        }

        if (_depth != 0)
        {
            _gl.DeleteRenderbuffer(_depth);
        }
        
        _framebuffer = _color = _depth = 0;
    }

    public void Dispose()
    {
        if (_capturing)
        {
            RestoreFramebuffer();
            _gl.Viewport(_viewport[0], _viewport[1], (uint)_viewport[2], (uint)_viewport[3]);
            _capturing = false;
        }
        
        ReleaseTarget();
        _bloom.Dispose();

        if (_vao != 0)
        {
            _gl.DeleteVertexArray(_vao);
        }
        
        _vao = 0;
        _width = _height = 0;
    }
}
