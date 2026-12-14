using System.Numerics;
using Silk.NET.OpenGL;

namespace ProjectShockGL.Rendering;

/// <summary>Reusable GL 3.3 texture buffer; four RGBA32F texels per bone, not a fixed uniform array.</summary>
internal sealed class SkinningPalette : IDisposable
{
    private readonly GL _gl;
    private uint _buffer;
    private uint _texture;
    private int _capacity;
    internal SkinningPalette(GL gl) { _gl = gl; }

    internal unsafe Binding Bind(ReadOnlySpan<Matrix4x4> matrices, ShaderProgram shader)
    {
        if (matrices.Length == 0 || (long)matrices.Length * 4 > _gl.GetInteger(GetPName.MaxTextureBufferSize))
            throw new InvalidOperationException("The skeleton joint palette exceeds the GPU texture buffer capacity.");
        var active = _gl.GetInteger(GetPName.ActiveTexture);
        var buffer = _gl.GetInteger((GetPName)0x8C2A /* GL_TEXTURE_BUFFER_BINDING */);
        _gl.ActiveTexture(TextureUnit.Texture2);
        var texture = _gl.GetInteger(GetPName.TextureBindingBuffer);
        var binding = new Binding(_gl, active, buffer, texture);
        try
        {
            if (_buffer == 0) _buffer = _gl.GenBuffer();
            if (_texture == 0) _texture = _gl.GenTexture();
            _gl.BindBuffer(BufferTargetARB.TextureBuffer, _buffer);
            fixed (Matrix4x4* pointer = matrices)
            {
                if (matrices.Length > _capacity)
                {
                    _gl.BufferData(BufferTargetARB.TextureBuffer, (nuint)(matrices.Length * sizeof(Matrix4x4)), pointer, BufferUsageARB.DynamicDraw);
                    _capacity = matrices.Length;
                }
                else _gl.BufferSubData(BufferTargetARB.TextureBuffer, 0, (nuint)(matrices.Length * sizeof(Matrix4x4)), pointer);
            }
            _gl.BindTexture(TextureTarget.TextureBuffer, _texture);
            _gl.TexBuffer(TextureTarget.TextureBuffer, SizedInternalFormat.Rgba32f, _buffer);
            _gl.UseProgram(shader.Handle);
            shader.Write("uJointMatrices", 2);
            _gl.BindBuffer(BufferTargetARB.TextureBuffer, (uint)buffer);
            _gl.ActiveTexture((TextureUnit)active);
            return binding;
        }
        catch { binding.Dispose(); throw; }
    }

    internal readonly record struct Binding(GL Gl, int Active, int Buffer, int Texture) : IDisposable
    {
        public void Dispose()
        {
            Gl.ActiveTexture(TextureUnit.Texture2);
            Gl.BindTexture(TextureTarget.TextureBuffer, (uint)Texture);
            Gl.BindBuffer(BufferTargetARB.TextureBuffer, (uint)Buffer);
            Gl.ActiveTexture((TextureUnit)Active);
        }
    }

    public void Dispose()
    {
        if (_texture != 0) _gl.DeleteTexture(_texture);
        if (_buffer != 0) _gl.DeleteBuffer(_buffer);
        _texture = _buffer = 0;
        _capacity = 0;
    }
}
