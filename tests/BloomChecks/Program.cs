using Texture = ProjectShockGL.Rendering.Texture;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using ProjectShockGL;
using ProjectShockGL.Rendering;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;

var root = Path.GetFullPath(args.FirstOrDefault() ?? ".");
var output = Path.Combine(root, "artifacts", "BloomBenchmark");
Directory.CreateDirectory(output);
var options = WindowOptions.Default;
options.IsVisible = false;
options.VSync = false;
options.Size = new Vector2D<int>(1920, 1080);
options.API = new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.Default, new APIVersion(3, 3));
using var window = Window.Create(options);
window.Initialize();
using var gl = window.CreateOpenGL();
var fixture = Path.Combine(AppContext.BaseDirectory, "BloomContent");
Directory.CreateDirectory(Path.Combine(fixture, "Shaders"));
foreach (var path in Directory.GetFiles(Path.Combine(root, "StarterContent", "Shaders")))
    File.Copy(path, Path.Combine(fixture, "Shaders", Path.GetFileName(path)), true);
foreach (var path in Directory.GetFiles(Path.Combine(root, "tests", "BloomChecks", "ReferenceShaders")))
    File.Copy(path, Path.Combine(fixture, "Shaders", Path.GetFileName(path)), true);
File.WriteAllText(Path.Combine(fixture, "Shaders", "BloomCompare.frag"), """
    #version 330 core
    in vec2 vTexCoord;
    out vec4 FragColor;
    uniform sampler2D uTexture;
    void main() { FragColor = texture(uTexture, vTexCoord); }
    """);
File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "DefaultSettings.ini"), "[Content]\nCustomPath=" + fixture + "\n");
Settings.Initialize();
Content.Initialize(gl);
gl.Disable(EnableCap.DepthTest);
gl.Disable(EnableCap.Blend);
gl.Disable(EnableCap.ScissorTest);
gl.Disable(EnableCap.CullFace);
var vao = gl.GenVertexArray();
var compare = Content.LoadShaderProgram("PostProcess", "BloomCompare");
var report = new StringBuilder();
unsafe { report.AppendLine("GPU: " + Marshal.PtrToStringUTF8((nint)gl.GetString(StringName.Renderer))); }
report.AppendLine("OpenGL GL_TIME_ELAPSED, median of 3 alternating batches of 8 warmed-up frames; Bloom passes only, not total frame time.");
report.AppendLine("Resolution | Radius | Reference ms | Optimized ms | Speedup | Active RGB MAE | Max RGB error | Energy change");
using var reference = new ReferenceBloomRenderer(gl);
using var optimized = new BloomRenderer(gl);
try
{
    foreach (var dimensions in new[] { (1280, 720), (1920, 1080), (321, 181), (1, 1) })
    {
        var (width, height) = dimensions;
        var pixels = Scene(width, height);
        using var source = Texture.FromRgba(gl, width, height, pixels);
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        reference.Prepare(width, height);
        foreach (var radius in new[] { 0f, 1f, 4f, 12f, 20f, 24f, 25f, 48f, 64f })
        {
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            optimized.Prepare(width, height, radius);
            uint Old() => reference.Render(source.Handle, vao, .2f, radius);
            uint New() => optimized.Render(source.Handle, vao, .2f, radius);
            var oldImage = Read(Old(), width, height);
            var newImage = Read(New(), width, height);
            double error = 0, maximum = 0, oldEnergy = 0, newEnergy = 0;
            var active = 0;
            for (var i = 0; i < oldImage.Length; i += 4)
            {
                var significant = Math.Max(oldImage[i], Math.Max(oldImage[i + 1], oldImage[i + 2])) > 1f / 255 ||
                    Math.Max(newImage[i], Math.Max(newImage[i + 1], newImage[i + 2])) > 1f / 255;
                for (var c = 0; c < 3; c++)
                {
                    var difference = Math.Abs(oldImage[i + c] - newImage[i + c]);
                    maximum = Math.Max(maximum, difference);
                    if (significant) { error += difference; active++; }
                    oldEnergy += oldImage[i + c]; newEnergy += newImage[i + c];
                    if (!float.IsFinite(newImage[i + c])) throw new Exception("Non-finite bloom output.");
                }
            }
            var mae = error / Math.Max(active, 1);
            var energy = oldEnergy > 1e-6 ? (newEnergy / oldEnergy - 1) * 100 : 0;
            var timed = width >= 1280 && (radius == 4 || radius == 20 || radius == 64);
            var (oldMs, newMs) = timed ? MeasurePair(Old, New) : (0d, 0d);
            var row = string.Create(CultureInfo.InvariantCulture,
                $"{width}x{height} | {radius} | {oldMs:F3} | {newMs:F3} | {(newMs > 0 ? oldMs / newMs : 0):F2}x | {mae:F5} | {maximum:F5} | {energy:F2}%");
            report.AppendLine(row);
            Console.WriteLine(row);
            if (width == 1920 && radius == 20)
            {
                SaveBmp(Path.Combine(output, "Reference.bmp"), pixels, oldImage, width, height);
                SaveBmp(Path.Combine(output, "Optimized.bmp"), pixels, newImage, width, height);
            }
            if (mae > .02 || Math.Abs(energy) > 1)
                throw new Exception("Bloom appearance differs too much from the reference: " + row);
            if (gl.GetError() != GLEnum.NoError) throw new Exception("OpenGL error during Bloom comparison.");
        }
    }
    {
        const int width = 129, height = 97;
        reference.Prepare(width, height);
        for (var phase = 0; phase < 4; phase++)
        {
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            var pixels = new byte[width * height * 4];
            var x = 62 + phase;
            var y = 48;
            var pixel = (y * width + x) * 4;
            pixels[pixel] = pixels[pixel + 1] = pixels[pixel + 2] = pixels[pixel + 3] = 255;
            using var source = Texture.FromRgba(gl, width, height, pixels);
            optimized.Prepare(width, height, 20);
            var oldImage = Read(reference.Render(source.Handle, vao, .8f, 20), width, height);
            var newImage = Read(optimized.Render(source.Handle, vao, .8f, 20), width, height);
            (double Energy, double X, double Y) Moment(float[] image)
            {
                double energy = 0, mx = 0, my = 0;
                for (var py = 0; py < height; py++)
                for (var px = 0; px < width; px++)
                {
                    var brightness = image[(py * width + px) * 4];
                    energy += brightness;
                    mx += px * brightness; my += py * brightness;
                }
                return (energy, mx / energy, my / energy);
            }
            var oldMoment = Moment(oldImage);
            var newMoment = Moment(newImage);
            if (newMoment.Energy < .19 || Math.Abs(newMoment.Energy / oldMoment.Energy - 1) > .015 ||
                Math.Abs(newMoment.X - x) > 1 || Math.Abs(newMoment.Y - y) > 1)
                throw new Exception($"A one-pixel light lost energy or moved: phase {phase}, {oldMoment}, {newMoment}");
        }
        Console.WriteLine("PASS: One-pixel lights retain threshold contribution, energy and position across reduction phases and odd dimensions.");
    }
    File.WriteAllText(Path.Combine(output, "Comparison.txt"), report.ToString());
    Console.WriteLine(report.ToString().Split('\n')[0]);
    Console.WriteLine("PASS: Bloom comparison completed.");
}
finally
{
    gl.DeleteVertexArray(vao);
    Content.UnloadAll();
}

(double Old, double New) MeasurePair(Func<uint> old, Func<uint> current)
{
    for (var i = 0; i < 5; i++) { old(); current(); }
    gl.Finish();
    var query = gl.GenQuery();
    double Sample(Func<uint> draw)
    {
        gl.BeginQuery(QueryTarget.TimeElapsed, query);
        for (var i = 0; i < 8; i++) draw();
        gl.EndQuery(QueryTarget.TimeElapsed);
        gl.GetQueryObject(query, QueryObjectParameterName.Result, out ulong nanoseconds);
        return nanoseconds / 1_000_000.0 / 8;
    }
    try
    {
        var before = new double[3];
        var after = new double[3];
        for (var batch = 0; batch < before.Length; batch++)
        {
            if (batch % 2 == 0) { before[batch] = Sample(old); after[batch] = Sample(current); }
            else { after[batch] = Sample(current); before[batch] = Sample(old); }
        }
        Array.Sort(before);
        Array.Sort(after);
        return (before[1], after[1]);
    }
    finally { gl.DeleteQuery(query); }
}

float[] Read(uint texture, int width, int height)
{
    var target = gl.GenTexture();
    var framebuffer = gl.GenFramebuffer();
    try
    {
        gl.BindTexture(TextureTarget.Texture2D, target);
        unsafe { gl.TexImage2D<byte>(TextureTarget.Texture2D, 0, InternalFormat.Rgba32f,
            (uint)width, (uint)height, 0, PixelFormat.Rgba, PixelType.Float, null); }
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, framebuffer);
        gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
            TextureTarget.Texture2D, target, 0);
        if (gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete) throw new Exception("Read target incomplete.");
        gl.Viewport(0, 0, (uint)width, (uint)height);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, texture);
        gl.BindVertexArray(vao);
        gl.UseProgram(compare.Handle);
        compare.Write("uTexture", 0);
        gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        var image = new float[width * height * 4];
        unsafe { fixed (float* data = image) gl.ReadPixels(0, 0, (uint)width, (uint)height, PixelFormat.Rgba, PixelType.Float, data); }
        return image;
    }
    finally
    {
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        gl.DeleteFramebuffer(framebuffer);
        gl.DeleteTexture(target);
    }
}

static byte[] Scene(int width, int height)
{
    var pixels = new byte[width * height * 4];
    for (var y = 0; y < height; y++)
    for (var x = 0; x < width; x++)
    {
        var i = (y * width + x) * 4;
        pixels[i] = 12; pixels[i + 1] = 10; pixels[i + 2] = 8; pixels[i + 3] = 255;
        if (x > width / 4 && x < width / 2 && y > height / 3 && y < height * 2 / 3)
            pixels[i] = pixels[i + 1] = pixels[i + 2] = 245;
        if (Math.Abs(x - width * .7) < 3 && y > height / 4 && y < height * 3 / 4)
        { pixels[i] = 255; pixels[i + 1] = 60; pixels[i + 2] = 12; }
        if (Math.Abs(x - width * .8) < 1 && Math.Abs(y - height * .3) < 1)
            pixels[i] = pixels[i + 1] = pixels[i + 2] = 255;
        if (Math.Abs(y - height * .8) < 2 && x > width / 5 && x < width * 4 / 5)
        { pixels[i] = 20; pixels[i + 1] = 80; pixels[i + 2] = 255; }
    }
    return pixels;
}

static void SaveBmp(string path, byte[] scene, float[] bloom, int width, int height)
{
    using var writer = new BinaryWriter(File.Create(path));
    var stride = (width * 3 + 3) & ~3;
    writer.Write((ushort)0x4d42); writer.Write(54 + stride * height);
    writer.Write(0); writer.Write(54); writer.Write(40); writer.Write(width); writer.Write(height);
    writer.Write((ushort)1); writer.Write((ushort)24); writer.Write(0); writer.Write(stride * height);
    writer.Write(0); writer.Write(0); writer.Write(0); writer.Write(0);
    for (var y = 0; y < height; y++)
    {
        for (var x = 0; x < width; x++)
        {
            var i = (y * width + x) * 4;
            foreach (var c in new[] { 2, 1, 0 })
                writer.Write((byte)Math.Clamp((int)Math.Round(scene[i + c] + bloom[i + c] * 255), 0, 255));
        }
        for (var pad = width * 3; pad < stride; pad++) writer.Write((byte)0);
    }
}