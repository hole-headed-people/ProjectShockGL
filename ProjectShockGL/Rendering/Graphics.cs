using System.Numerics;

namespace ProjectShockGL.Rendering;

public enum Plane
{
    Xy, 
    Xz, 
    Yz
}

public class Graphics
{ 
    private Camera _camera = null!;
    
    private Vector2 _uiSize;
    
    private float[] _textVertices = [];
    
    private Renderer Renderer { get; }
    
    internal CameraFrustum Frustum { get; private set; }
    internal Vector3 CameraPosition => _camera.Transform.Position;
    internal Matrix4x4 BillboardModel(Vector3 position, Vector2 size) => CreateBillboardModel(_camera, position, size, BillboardMode.ViewAligned);
    
    public RenderStatistics Statistics => Renderer.Statistics;
    
    public Graphics(Renderer renderer)
    {
        Renderer = renderer;
    }

    internal void DrawInstances(InstancedMesh instances, Texture texture, Color color, bool lit, bool backfaceCulling, Texture? lightmap = null, ShaderProgram? shader = null, ShaderParameters? parameters = null)
    {
        Renderer.DrawInstances(instances, texture, color, lit, backfaceCulling, lightmap, shader, parameters);
    }

    public void BeginDraw(Camera camera)
    {
        _camera = camera;
        
        Frustum = new CameraFrustum(camera.GetViewMatrix() * camera.GetProjectionMatrix());
        Renderer.BeginFrame(camera);
    }

    public void DrawSelectionBounds(Vector3 min, Vector3 max, Matrix4x4 model,
        Vector2 logicalSize, Vector2 clipMin, Vector2 clipMax, float thickness = 1.5f)
    {
        Renderer.DrawSelectionBounds(min, max, model, logicalSize, clipMin, clipMax, thickness);
    }

    public void DrawGrid(float step, float radius, float fadeStart, float fadeEnd, Plane plane = Plane.Xz, bool planarFade = false)
    {
        Renderer.DrawGrid(step, radius, fadeStart, fadeEnd, plane, planarFade);
    }
    public void DrawLine2D(Vector3 from, Vector3 to, Plane plane, Texture texture, Color color, float thickness = 0.05f, bool ignoreDepth = false)
    {
        var normal = plane switch
        {
            Plane.Xy => Vector3.UnitZ,
            Plane.Xz => Vector3.UnitY,
            Plane.Yz => Vector3.UnitX,
            _ => Vector3.UnitY
        };

        DrawLine2DInternal(from, to, normal, texture, color, thickness, ignoreDepth);
    }
    
    private void DrawLine2DInternal(Vector3 from, Vector3 to, Vector3 normal, Texture texture, Color color, float thickness, bool ignoreDepth = false)
    {
        var dir = to - from;
        var length = dir.Length();
        
        if (length < 0.0001f)
        {
            return;
        }

        var forward = dir / length;
        var up = Vector3.Normalize(normal);
        var right = Vector3.Cross(forward, up);

        if (right.LengthSquared() < 0.0001f)
        {
            right = MathF.Abs(Vector3.Dot(forward, Vector3.UnitX)) < 0.9f
                ? Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitX))
                : Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitY));
        }
        else
        {
            right = Vector3.Normalize(right);
        }

        up = Vector3.Normalize(Vector3.Cross(right, forward));

        var center = (from + to) * 0.5f;

        var model = new Matrix4x4(
            right.X * thickness, right.Y * thickness, right.Z * thickness, 0f,
            forward.X * length,  forward.Y * length,  forward.Z * length,  0f,
            up.X,                up.Y,                up.Z,                0f,
            center.X,            center.Y,            center.Z,            1f
        );

        Renderer.DrawLineMesh(texture, model, color, ignoreDepth: ignoreDepth);
    }
    
    public void DrawLine(Vector3 from, Vector3 to, Texture texture, Color color, float thickness = 0.05f, bool lit = false,
        bool ignoreDepth = false, ShaderProgram? shader = null, ShaderParameters? shaderParameters = null)
    {
        var dir = to - from;
        var length = dir.Length();
        
        if (length < 0.0001f)
        {
            return;
        }

        var forward = dir / length;

        var cameraForward = _camera.Transform.Forward;
        var cameraUp = _camera.Transform.Up;
        
        var right = Vector3.Cross(forward, cameraForward);
        right = right.LengthSquared() < 0.0001f ? cameraUp : Vector3.Normalize(right);
        
        var up = Vector3.Normalize(Vector3.Cross(right, forward));

        var center = (from + to) * 0.5f;

        var model = new Matrix4x4(
            right.X * thickness, right.Y * thickness, right.Z * thickness, 0f,
            forward.X * length,  forward.Y * length,  forward.Z * length,  0f,
            up.X,                up.Y,                up.Z,                0f,
            center.X,            center.Y,            center.Z,            1f
        );

        Renderer.DrawLineMesh(texture, model, color, lit, ignoreDepth, shader: shader, shaderParameters: shaderParameters);
    }
    
    public void DrawBoxWireframe(
        Vector3 min, Vector3 max,
        Color color,
        float thickness = 0.02f, bool ignoreDepth = false)
    {
        DrawBoxWireframe(min, max, Matrix4x4.Identity, color, thickness, ignoreDepth);
    }

    public void DrawBoxWireframe(Vector3 min, Vector3 max, Matrix4x4 transform,
        Color color, float thickness = 0.02f, bool ignoreDepth = false)
    {
        var corners = new Vector3[]
        {
            new(min.X, min.Y, min.Z),
            new(max.X, min.Y, min.Z),
            new(max.X, max.Y, min.Z),
            new(min.X, max.Y, min.Z),
            new(min.X, min.Y, max.Z),
            new(max.X, min.Y, max.Z),
            new(max.X, max.Y, max.Z),
            new(min.X, max.Y, max.Z),
        };

        for (var i = 0; i < corners.Length; i++)
            corners[i] = Vector3.Transform(corners[i], transform);

        var edges = new (int a, int b)[]
        {
            (0, 1), (1, 2), (2, 3), (3, 0),
            (4, 5), (5, 6), (6, 7), (7, 4),
            (0, 4), (1, 5), (2, 6), (3, 7),
        };

        foreach (var (a, b) in edges)
        {
            DrawLine(corners[a], corners[b], Content.GetWhitePixel(), color, thickness, ignoreDepth: ignoreDepth);
        }
    }

    public void DrawQuad(Vector3 position, Quaternion rotation, Vector2 size, Texture texture, Color color, bool lit = false, bool ignoreDepth = false, ShaderProgram? shader = null, ShaderParameters? shaderParameters = null, SurfaceMode surfaceMode = SurfaceMode.Cutout, float alphaCutoff = 0.5f, bool dynamicAmbient = false)
    {
        var model = Matrix4x4.CreateScale(size.X, size.Y, 1f)
                    * Matrix4x4.CreateFromQuaternion(rotation)
                    * Matrix4x4.CreateTranslation(position);

        Renderer.DrawQuadMesh(texture, model, color, lit, ignoreDepth, shader: shader, shaderParameters: shaderParameters, surfaceMode: surfaceMode, alphaCutoff: alphaCutoff, dynamicAmbient: dynamicAmbient);
    }

    internal void DrawSkinnedMesh(Mesh mesh, ReadOnlySpan<Matrix4x4> joints, Matrix4x4 model, Texture texture,
        Color color, bool lit, bool ignoreDepth, bool backfaceCulling, SurfaceMode mode, float cutoff)
        => Renderer.DrawSkinnedMesh(mesh, joints, model, texture, color, lit, ignoreDepth, backfaceCulling, mode, cutoff);
    public void DrawMesh(Mesh mesh, Vector3 position, Quaternion rotation, Vector3 scale, Texture texture, Color color, bool lit = false, bool ignoreDepth = false, ShaderProgram? shader = null, ShaderParameters? shaderParameters = null, bool backfaceCulling = true, SurfaceMode surfaceMode = SurfaceMode.Cutout, float alphaCutoff = 0.5f, Texture? lightmap = null, Vector4? lightmapRect = null, bool dynamicAmbient = false, ParticleBlendMode particleBlendMode = ParticleBlendMode.Alpha)
    {
        var model = Matrix4x4.CreateScale(scale)
                  * Matrix4x4.CreateFromQuaternion(rotation)
                  * Matrix4x4.CreateTranslation(position);

        Renderer.DrawMesh(mesh, texture, model, color, lit, ignoreDepth, shader, shaderParameters, backfaceCulling, surfaceMode, alphaCutoff, lightmap, lightmapRect, dynamicAmbient, particleBlendMode);
    }

    public void DrawBillboard(Vector3 position, Vector2 size, Texture texture, Color color, bool lit = false, bool ignoreDepth = false, ShaderProgram? shader = null, ShaderParameters? shaderParameters = null, BillboardMode mode = BillboardMode.ViewAligned, SurfaceMode surfaceMode = SurfaceMode.Cutout, float alphaCutoff = 0.5f, bool dynamicAmbient = false, bool ignoreFog = false)
    {
        var model = CreateBillboardModel(_camera, position, size, mode);
        Renderer.DrawQuadMesh(texture, model, color, lit, ignoreDepth, shader: shader, shaderParameters: shaderParameters, surfaceMode: surfaceMode, alphaCutoff: alphaCutoff, dynamicAmbient: dynamicAmbient, ignoreFog: ignoreFog);
    }

    internal static Matrix4x4 CreateBillboardModel(Camera camera, Vector3 position, Vector2 size, BillboardMode mode)
    {
        var right = camera.Transform.Right * size.X;
        var up = camera.Transform.Up * size.Y;
        var forward = camera.Transform.Forward;

        if (mode == BillboardMode.YAxis)
        {
            var toCamera = camera.Transform.Position - position;
            toCamera.Y = 0;
            // Directly above/below, the horizontal direction is undefined. Use a stable world axis.
            forward = toCamera.LengthSquared() > 1e-8f ? Vector3.Normalize(toCamera) : Vector3.UnitZ;
            right = Vector3.Cross(Vector3.UnitY, forward) * size.X;
            up = Vector3.UnitY * size.Y;
        }

        return new Matrix4x4(
            right.X,   right.Y,   right.Z,   0f,
            up.X,      up.Y,      up.Z,      0f,
            forward.X, forward.Y, forward.Z, 0f,
            position.X, position.Y, position.Z, 1f
        );
    }
    public void EndDraw()
    {
        Renderer.EndFrame();
    }

    public void BeginWorld()
    {
        Renderer.BeginWorld();
    }

    public void EndWorld()
    {
        Renderer.EndWorld();
    }

    internal (Vector2 Min, Vector2 Max)? UIClip { get; set; }

    internal void ClipUI(Vector2 position, Vector2 size)
    {
        var max = position + size;
        
        UIClip = UIClip is { } parent
            ? (Vector2.Max(position, parent.Min), Vector2.Min(max, parent.Max))
            : (position, max);
    }

    public void BeginUI(Vector2 size)
    {
        Renderer.BeginUI(size);
        _uiSize = size;
    }

    public void EndUI()
    {
        Renderer.EndUI();
    }
    
    internal void DrawUIText(TextLayout layout, Texture texture, Vector2 origin, Vector2 size,
        UI.HorizontalAlignment horizontalAlignment, float verticalOffset, Color color, bool clipToRect, FontFilter filter)
    {
        var clipMin = Vector2.Zero;
        var clipMax = _uiSize;
        
        if (UIClip is { } parent)
        {
            clipMin = Vector2.Max(clipMin, parent.Min);
            clipMax = Vector2.Min(clipMax, parent.Max);
        }
        
        if (clipToRect)
        {
            clipMin = Vector2.Max(clipMin, origin);
            clipMax = Vector2.Min(clipMax, origin + size);
        }

        if (clipMax.X <= clipMin.X || clipMax.Y <= clipMin.Y)
        {
            return;
        }

        var range = layout.LineIndex.VisibleGlyphs(clipMin.Y - origin.Y - verticalOffset,
            clipMax.Y - origin.Y - verticalOffset);
        
        var used = 0;
        
        for (var i = range.Start; i < range.End; i++)
        {
            var placed = layout.Glyphs[i];
            
            var horizontal = horizontalAlignment switch
            {
                UI.HorizontalAlignment.Center => (size.X - layout.LineWidths[placed.Line]) * .5f,
                UI.HorizontalAlignment.Right => size.X - layout.LineWidths[placed.Line],
                _ => 0
            };
            
            var position = origin + placed.Position + new Vector2(horizontal, verticalOffset);
            
            var glyphSize = placed.Glyph.Size;
            
            var min = Vector2.Max(position, clipMin);
            var max = Vector2.Min(position + glyphSize, clipMax);

            if (max.X <= min.X || max.Y <= min.Y)
            {
                continue;
            }
            
            var from = (min - position) / glyphSize;
            var to = (max - position) / glyphSize;
            
            var uv = placed.Glyph.UvRect;
            
            var uvMin = new Vector2(uv.X, uv.Y) + new Vector2(uv.Z, uv.W) * from;
            var uvMax = new Vector2(uv.X, uv.Y) + new Vector2(uv.Z, uv.W) * to;

            if (_textVertices.Length - used < 32)
            {
                Array.Resize(ref _textVertices, Math.Max(128, checked(_textVertices.Length * 2)));
            }
            
            Vertex(min.X, max.Y, uvMin.X, uvMax.Y);
            Vertex(max.X, max.Y, uvMax.X, uvMax.Y);
            Vertex(max.X, min.Y, uvMax.X, uvMin.Y);
            Vertex(min.X, min.Y, uvMin.X, uvMin.Y);
        }

        if (used > 0)
        {
            Renderer.DrawUIText(_textVertices.AsSpan(0, used), texture, color, filter);
        }

        return;

        void Vertex(float x, float y, float u, float v)
        {
            _textVertices[used++] = x;
            _textVertices[used++] = y;
            _textVertices[used++] = 0;
            _textVertices[used++] = 0;
            _textVertices[used++] = 0;
            _textVertices[used++] = 1;
            _textVertices[used++] = u;
            _textVertices[used++] = v;
        }
    }
    
    public void DrawUIRect(Vector2 position, Vector2 size, Color color, Texture? texture = null, ShaderProgram? shader = null, ShaderParameters? shaderParameters = null)
    {
        if (UIClip.HasValue || shader != null)
        {
            DrawUIRegion(position, size, texture ?? Content.GetWhitePixel(), new Vector4(0, 0, 1, 1), color, shader: shader, shaderParameters: shaderParameters);
            return;
        }

        var model = Matrix4x4.CreateScale(size.X, -size.Y, 1f)
                    * Matrix4x4.CreateTranslation(new Vector3(position + size * 0.5f, 0f));
        
        Renderer.DrawQuadMesh(texture ?? Content.GetWhitePixel(), model, color, ignoreDepth: true);
    }
    
    public void DrawUIRegion(Vector2 position, Vector2 size, Texture texture, Vector4 uvRect, Color color,
        Vector2? clipPosition = null, Vector2? clipSize = null, ShaderProgram? shader = null, ShaderParameters? shaderParameters = null)
    {
        if (size.X <= 0 || size.Y <= 0)
        {
            return;
        }
        
        if (UIClip is { } parent)
        {
            var min = clipPosition.HasValue && clipSize.HasValue
                ? Vector2.Max(parent.Min, clipPosition.Value) : parent.Min;
            var max = clipPosition.HasValue && clipSize.HasValue
                ? Vector2.Min(parent.Max, clipPosition.Value + clipSize.Value) : parent.Max;
            clipPosition = min;
            clipSize = max - min;
        }

        if (shader != null)
        {
            var min = Vector2.Max(Vector2.Zero, position);
            var max = Vector2.Min(_uiSize, position + size);
            if (clipPosition.HasValue && clipSize.HasValue)
            {
                min = Vector2.Max(min, clipPosition.Value);
                max = Vector2.Min(max, clipPosition.Value + clipSize.Value);
            }
            if (max.X <= min.X || max.Y <= min.Y) return;
            var uiModel = Matrix4x4.CreateScale(size.X, -size.Y, 1) *
                Matrix4x4.CreateTranslation(new Vector3(position + size * .5f, 0));
            Renderer.DrawUIShader(texture, uiModel, uvRect, color, shader,
                shaderParameters ?? new ShaderParameters(), min, max, _uiSize);
            return;
        }
        if (clipPosition.HasValue && clipSize.HasValue)
        {
            var min = Vector2.Max(position, clipPosition.Value);
            var max = Vector2.Min(position + size, clipPosition.Value + clipSize.Value);

            if (max.X <= min.X || max.Y <= min.Y)
            {
                return;
            }
            
            var from = (min - position) / size;
            var to = (max - position) / size;
            
            uvRect = new Vector4(uvRect.X + uvRect.Z * from.X, uvRect.Y + uvRect.W * from.Y,
                uvRect.Z * (to.X - from.X), uvRect.W * (to.Y - from.Y));
            
            position = min;
            size = max - min;
        }
        
        var model = Matrix4x4.CreateScale(size.X, -size.Y, 1f)
                    * Matrix4x4.CreateTranslation(new Vector3(position + size * 0.5f, 0));
        
        Renderer.DrawQuadMesh(texture, model, color, ignoreDepth: true, uvRect: uvRect);
    }
}
