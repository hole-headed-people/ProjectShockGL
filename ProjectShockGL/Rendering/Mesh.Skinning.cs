using ProjectShockGL.Animation;
using Silk.NET.OpenGL;

namespace ProjectShockGL.Rendering;

public partial class Mesh
{
    private uint _skinningVbo;
    internal unsafe void SetSkinningData(IReadOnlyList<SkinnedVertex> vertices)
    {
        if (vertices.Count != _vertices.Length / 8) throw new ArgumentException("Skin data must match the mesh vertices.");
        var data = new float[vertices.Count * 8];
        for (var i = 0; i < vertices.Count; i++)
        {
            var vertex = vertices[i];
            for (var c = 0; c < 4; c++) data[i * 8 + c] = vertex.Joints[c];
            data[i * 8 + 4] = vertex.Weights.X; data[i * 8 + 5] = vertex.Weights.Y;
            data[i * 8 + 6] = vertex.Weights.Z; data[i * 8 + 7] = vertex.Weights.W;
        }
        _gl.BindVertexArray(_vao);
        _skinningVbo = _gl.GenBuffer();
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _skinningVbo);
        fixed (float* pointer = data)
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(data.Length * sizeof(float)), pointer, BufferUsageARB.StaticDraw);
        _gl.VertexAttribPointer(10, 4, VertexAttribPointerType.Float, false, 8 * sizeof(float), (void*)0);
        _gl.EnableVertexAttribArray(10);
        _gl.VertexAttribPointer(11, 4, VertexAttribPointerType.Float, false, 8 * sizeof(float), (void*)(4 * sizeof(float)));
        _gl.EnableVertexAttribArray(11);
    }
    private void ReleaseSkinningData()
    {
        if (_skinningVbo != 0) _gl.DeleteBuffer(_skinningVbo);
        _skinningVbo = 0;
    }
}
