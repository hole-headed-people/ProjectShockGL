using System.Numerics;
using System.Reflection;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ProjectShockGL;
using ProjectShockGL.Animation;

var count = 0;
void Check(bool value) { count++; if (!value) throw new Exception($"Failed check {count}"); }
void Near(Vector3 a, Vector3 b) => Check(Vector3.Distance(a, b) < .0001f);
var directory = Path.Combine(Path.GetTempPath(), "ShockGL-Gltf-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
var pathProperty = typeof(Content).GetProperty(nameof(Content.Path))!;
var previousPath = Content.Path;
try
{
    var f = Fixture.Create();
    var gltf = Path.Combine(directory, "Rig.gltf");
    f.WriteGltf(gltf);
    var asset = SkeletalMesh.Read(gltf);
    Check(asset.Skeleton.BoneCount == 5 && asset.JointBoneIndices.SequenceEqual(new[] { 3, 1 }));
    Check(asset.SourceNodeIndices.SequenceEqual(new[] { 0, 1, 2, 3, 4 }));
    Check(asset.SkinnedMeshBoneIndices.SequenceEqual(new[] { 4 }));
    Check(asset.Skeleton.Bones[2].Name == "Helper" && asset.Skeleton.Bones[3].ParentIndex == 2);
    Near(asset.Skeleton.CreatePose().GetBone("Tip").ModelMatrix.Translation, new Vector3(3, 3, 0));
    Near(asset.InverseBindMatrices[0].Translation, new Vector3(-3, -3, 0));
    Near(asset.InverseBindMatrices[1].Translation, new Vector3(-3, -1, 0));
    Check(asset.Clips.Count == 3 && asset.GetClip("Sway").Duration == 2);
    Check(!asset.TryGetClip("sway", out _));
    Check(asset.GetClip("Sway").TryGetTrack("Tip", out var track) && track!.Rotation != null && track.Position == null);
    Near(Vector3.Transform(Vector3.UnitX, track!.Rotation!.Sample(1)), new Vector3(MathF.Sqrt(.5f), MathF.Sqrt(.5f), 0));
    Check(asset.GetClip("Step").TryGetTrack("Helper", out var step));
    Near(step!.Position!.Sample(1), Vector3.Zero);
    Near(step.Position.Sample(2), Vector3.UnitX);
    Check(asset.GetClip("Cubic").TryGetTrack("Tip", out var cubic));
    Near(cubic!.Scale!.Sample(1), new Vector3(1.25f, 1, 1));
    Check(cubic.Scale.Interpolation == AnimationInterpolation.Cubic);
    Check(cubic.Scale.Keys[0].OutTangent == Vector3.UnitX);
    var pose1 = asset.Skeleton.CreatePose();
    var pose2 = asset.Skeleton.CreatePose();
    pose1.GetBone("Root").LocalPosition = new Vector3(50);
    Near(pose2.GetBone("Tip").ModelMatrix.Translation, new Vector3(3, 3, 0));
    try { ((IList<int>)asset.JointBoneIndices)[0] = 9; throw new Exception("Mutable data"); }
    catch (NotSupportedException) { count++; }

    var glb = Path.Combine(directory, "Rig.glb");
    f.WriteGlb(glb);
    Check(SkeletalMesh.Read(glb).GetClip("Sway").Duration == 2);
    f.WriteGltf(gltf, external: true);
    Near(SkeletalMesh.Read(gltf).InverseBindMatrices[0].Translation, new Vector3(-3, -3, 0));
    f.WriteGltf(gltf);

    void Bad(Action<JObject> mutate, string expected)
    {
        var broken = (JObject)f.Root.DeepClone();
        mutate(broken);
        var badPath = Path.Combine(directory, "Bad.gltf");
        Fixture.WriteJson(badPath, broken, f.Bytes);
        try { SkeletalMesh.Read(badPath); throw new Exception("Accepted broken data: " + expected); }
        catch (InvalidDataException e) { Check(e.Message.Contains(expected, StringComparison.OrdinalIgnoreCase) && e.Message.Contains("Bad.gltf")); }
    }
    Bad(r => ((JArray)r["skins"]!).Add(r["skins"]![0]!.DeepClone()), "Exactly one");
    Bad(r => r["skins"] = new JArray(), "Exactly one");
    Bad(r => r["skins"]![0]!["joints"] = new JArray(1, 1), "unique");
    Bad(r => r["skins"]![0]!["joints"] = new JArray(999), "index");
    Bad(r => r["skins"]![0]!["skeleton"] = 3, "ancestor");
    Bad(r => r["skins"]![0]!["joints"] = new JArray(3, 5), "common root");
    Bad(r => r["nodes"]![3]!["children"] = new JArray(0), "cycle");
    Bad(r => r["nodes"]![0]!["children"] = new JArray(1, 1), "parent");
    Bad(r => r["nodes"]![3]!["name"] = "Root", "unique");
    Bad(r => r["nodes"]![3]!["rotation"] = new JArray(0, 0, 0, 0), "unit quaternion");
    Bad(r => r["nodes"]![0]!["scale"] = new JArray(1, 2), "3 numbers");
    Bad(r => r["nodes"]![0]!["matrix"] = JArray.FromObject(Identity()), "combine matrix");
    Bad(r => { ((JObject)r["nodes"]![0]!).Remove("translation"); var m = Identity(); m[4] = .5f; r["nodes"]![0]!["matrix"] = JArray.FromObject(m); }, "shear");
    Bad(r => r["nodes"]![4]!["skin"] = 1, "missing skin");
    Bad(r => r["nodes"]![4]!["mesh"] = 99, "skinned mesh");
    Bad(r => r["animations"]![0]!["channels"]![0]!["target"]!["path"] = "weights", "only translation");
    Bad(r => r["animations"]![0]!["channels"]![0]!["target"]!["node"] = 5, "outside");
    Bad(r => r["animations"]![0]!["channels"]![0]!["sampler"] = 999, "sampler");
    Bad(r => ((JArray)r["animations"]![0]!["channels"]!).Add(r["animations"]![0]!["channels"]![0]!.DeepClone()), "repeats");
    Bad(r => r["animations"]![0]!["samplers"]![0]!["interpolation"] = "NOPE", "interpolation");
    Bad(r => r["animations"]![0]!["samplers"]![0]!["output"] = f.TimeAccessor, "VEC4");
    Bad(r => r["animations"]![0]!["name"] = "Step", "Duplicate animation");
    Bad(r => r["accessors"]![f.RotationAccessor]!["count"] = 1, "counts");
    Bad(r => r["accessors"]![f.TimeAccessor]!["componentType"] = 5123, "FLOAT");
    Bad(r => r["accessors"]![f.TimeAccessor]!["normalized"] = true, "non-normalized");
    Bad(r => r["accessors"]![f.TimeAccessor]!["byteOffset"] = 2, "aligned");
    Bad(r => r["accessors"]![f.TimeAccessor]!["count"] = 9999, "range");
    Bad(r => r["bufferViews"]![0]!["byteOffset"] = -1, "range");
    Bad(r => r["bufferViews"]![0]!["buffer"] = 99, "buffer");
    Bad(r => r["buffers"]![0]!["byteLength"] = f.Bytes.Length + 100, "shorter");
    Bad(r => r["buffers"]![0]!["uri"] = "../outside.bin", "inside");
    Bad(r => r["buffers"]![0]!["uri"] = "https://example.com/data.bin", "local");
    Bad(r => r["extensionsRequired"] = new JArray("KHR_draco_mesh_compression"), "extensions");
    Bad(r => r["asset"]!["version"] = "1.0", "2.0");

    void BadBytes(int byteOffset, float value, string expected)
    {
        var copy = (byte[])f.Bytes.Clone();
        BitConverter.GetBytes(value).CopyTo(copy, byteOffset);
        var badPath = Path.Combine(directory, "Bad.gltf");
        Fixture.WriteJson(badPath, f.Root, copy);
        try { SkeletalMesh.Read(badPath); throw new Exception("Accepted bad binary: " + expected); }
        catch (InvalidDataException e) { Check(e.Message.Contains(expected, StringComparison.OrdinalIgnoreCase)); }
    }
    BadBytes(f.TimeOffset + 4, 0, "strictly increasing");
    BadBytes(f.TimeOffset, -1, "nonnegative");
    BadBytes(f.RotationOffset, float.NaN, "non-finite");
    BadBytes(f.RotationOffset + 12, 0, "unit quaternions");
    BadBytes(f.BindOffset + 60, 2, "affine");

    var defaults = (JObject)f.Root.DeepClone();
    ((JObject)defaults["skins"]![0]!).Remove("inverseBindMatrices");
    ((JObject)defaults["nodes"]![2]!).Remove("name");
    ((JObject)defaults["animations"]![0]!).Remove("name");
    Fixture.WriteJson(gltf, defaults, f.Bytes);
    var fallback = SkeletalMesh.Read(gltf);
    Check(fallback.InverseBindMatrices.All(m => m == Matrix4x4.Identity));
    Check(fallback.Skeleton.Bones[2].Name == "Node_2" && fallback.Clips[0].Name == "Animation_0");
    var matrixSource = (JObject)f.Root.DeepClone();
    ((JObject)matrixSource["nodes"]![0]!).Remove("translation");
    var translated = Identity(); translated[12] = 3;
    matrixSource["nodes"]![0]!["matrix"] = JArray.FromObject(translated);
    Fixture.WriteJson(gltf, matrixSource, f.Bytes);
    Near(SkeletalMesh.Read(gltf).Skeleton.CreatePose().GetBone("Tip").ModelMatrix.Translation, new Vector3(3, 3, 0));

    // Exercise sparse replacements with no base bufferView.
    var sparse = Fixture.Create();
    var sparseValues = sparse.AddRawFloats([0, 0, 0, 1, 0, 0]);
    var sparseIndices = sparse.AddRawBytes([0, 1, 0, 0]);
    var sparseAccessor = (JObject)sparse.Root["accessors"]![sparse.PositionAccessor]!;
    sparseAccessor.Remove("bufferView");
    sparseAccessor["sparse"] = new JObject { ["count"] = 2,
        ["indices"] = new JObject { ["bufferView"] = sparseIndices, ["componentType"] = 5121 },
        ["values"] = new JObject { ["bufferView"] = sparseValues } };
    sparse.WriteGltf(gltf);
    Check(SkeletalMesh.Read(gltf).GetClip("Step").TryGetTrack("Helper", out var sparseTrack));
    Near(sparseTrack!.Position!.Sample(2), Vector3.UnitX);
    var badSparse = (JObject)sparse.Root.DeepClone();
    badSparse["accessors"]![sparse.PositionAccessor]!["sparse"]!["count"] = 3;
    Fixture.WriteJson(gltf, badSparse, sparse.Bytes);
    try { SkeletalMesh.Read(gltf); throw new Exception("Bad sparse accepted"); } catch (InvalidDataException e) { Check(e.Message.Contains("sparse")); }

    // Container errors must never be treated as a partially usable asset.
    f.WriteGlb(glb);
    var goodGlb = File.ReadAllBytes(glb);
    void BadGlb(Action<byte[]> mutate, string expected)
    {
        var bytes = (byte[])goodGlb.Clone();
        mutate(bytes);
        var badPath = Path.Combine(directory, "Bad.glb");
        File.WriteAllBytes(badPath, bytes);
        try { SkeletalMesh.Read(badPath); throw new Exception("Accepted broken GLB"); }
        catch (InvalidDataException e) { Check(e.Message.Contains(expected, StringComparison.OrdinalIgnoreCase)); }
    }
    BadGlb(bytes => bytes[0] = 0, "header");
    BadGlb(bytes => bytes[4] = 1, "version");
    BadGlb(bytes => bytes[8] = 0, "length");
    BadGlb(bytes => bytes[12] = 1, "chunk length");
    BadGlb(bytes => bytes[16] = 0, "JSON chunk");
    Bad(r => r["bufferViews"]![0]!["byteStride"] = 2, "byteStride");
    Bad(r => r["bufferViews"]![0]!["byteStride"] = 256, "byteStride");
    Bad(r => r["accessors"]![f.TimeAccessor]!["bufferView"] = 999, "bufferView");
    Bad(r => r["skins"]![0]!["inverseBindMatrices"] = f.RotationAccessor, "MAT4");
    Bad(r => r["accessors"]![(int)r["skins"]![0]!["inverseBindMatrices"]!]!["count"] = 1, "Not enough");
    Bad(r => { r["nodes"]![3]!["matrix"] = JArray.FromObject(Identity()); ((JObject)r["nodes"]![3]!).Remove("translation"); }, "must use TRS");

    var rotationFixture = Fixture.Create();
    var rotationValues = rotationFixture.AddAccessor([
        0,0,0,0, 0,0,0,1, 0,0,0,0,
        0,0,0,0, 0,0,.70710677f,.70710677f, 0,0,0,0], "VEC4", 6);
    rotationFixture.Root["animations"]![0]!["samplers"]![0]!["interpolation"] = "CUBICSPLINE";
    rotationFixture.Root["animations"]![0]!["samplers"]![0]!["output"] = rotationValues;
    rotationFixture.WriteGltf(gltf);
    Check(SkeletalMesh.Read(gltf).GetClip("Sway").TryGetTrack("Tip", out var rotationTrack));
    Near(Vector3.Transform(Vector3.UnitX, rotationTrack!.Rotation!.Sample(1)), new Vector3(MathF.Sqrt(.5f), MathF.Sqrt(.5f), 0));
    foreach (var componentType in new[] { 5120, 5121, 5122, 5123 })
    {
        var quantized = Fixture.Create();
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        var max = componentType switch { 5120 => 127, 5121 => 255, 5122 => 32767, _ => 65535 };
        foreach (var value in new[] { 0f,0f,0f,1f, 0f,0f,MathF.Sqrt(.5f),MathF.Sqrt(.5f) })
        {
            var integer = (int)MathF.Round(value * max);
            switch (componentType)
            {
                case 5120: writer.Write((sbyte)integer); break;
                case 5121: writer.Write((byte)integer); break;
                case 5122: writer.Write((short)integer); break;
                default: writer.Write((ushort)integer); break;
            }
        }
        var view = quantized.AddRawBytes(buffer.ToArray());
        var accessor = (JObject)quantized.Root["accessors"]![quantized.RotationAccessor]!;
        accessor["componentType"] = componentType;
        accessor["normalized"] = true;
        accessor["bufferView"] = view;
        quantized.WriteGltf(gltf);
        Check(SkeletalMesh.Read(gltf).GetClip("Sway").TryGetTrack("Tip", out var quantizedTrack));
        Near(Vector3.Transform(Vector3.UnitX, quantizedTrack!.Rotation!.Sample(1)), new Vector3(MathF.Sqrt(.5f), MathF.Sqrt(.5f), 0));
    }
    // Content uses one shared object; failed reload leaves the last valid cached resource intact.
    var contentRoot = Path.Combine(directory, "Content");
    var models = Path.Combine(contentRoot, "SkeletalMeshes", "Creatures");
    Directory.CreateDirectory(models);
    var modelPath = Path.Combine(models, "Rig.glb");
    f.WriteGlb(modelPath);
    pathProperty.SetValue(null, contentRoot);
    var cached = Content.LoadSkeletalMesh("Creatures/Rig");
    Check(ReferenceEquals(cached, Content.LoadSkeletalMesh("Creatures\\Rig.glb")));
    var refreshed = Content.LoadSkeletalMesh("Creatures/Rig", reload: true);
    Check(!ReferenceEquals(cached, refreshed));
    File.WriteAllText(modelPath, "broken");
    try { Content.LoadSkeletalMesh("Creatures/Rig", reload: true); throw new Exception("Broken reload accepted"); }
    catch (InvalidDataException) { count++; }
    Check(ReferenceEquals(refreshed, Content.LoadSkeletalMesh("Creatures/Rig")));
    f.WriteGlb(modelPath);
    f.WriteGltf(Path.ChangeExtension(modelPath, ".gltf"));
    try { Content.LoadSkeletalMesh("Creatures/Rig"); throw new Exception("Ambiguous name accepted"); }
    catch (InvalidDataException) { count++; }
    foreach (var name in new[] { "../Rig", "C:/Rig", "Creatures/Rig.obj" })
    {
        try { Content.LoadSkeletalMesh(name); throw new Exception("Bad path accepted"); }
        catch (InvalidDataException) { count++; }
    }
    Content.UnloadAll();
    Check(!ReferenceEquals(refreshed, Content.LoadSkeletalMesh("Creatures/Rig.glb")));
    Check(refreshed.Skeleton.CreatePose().Bones.Count == 5); // Existing CPU references stay valid.
    Console.WriteLine($"All {count} glTF skeleton checks passed.");
}
finally
{
    Content.UnloadAll();
    pathProperty.SetValue(null, previousPath);
    Directory.Delete(directory, recursive: true);
}

static float[] Identity() => [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1];

sealed class Fixture
{
    public JObject Root { get; } = JObject.Parse("""
    {"asset":{"version":"2.0"},"nodes":[
        {"name":"Armature","translation":[3,0,0],"children":[1]},
        {"name":"Root","translation":[0,1,0],"children":[2]},
        {"name":"Helper","translation":[0,1,0],"children":[3]},
        {"name":"Tip","translation":[0,1,0]},
        {"name":"Mesh","mesh":0,"skin":0},
        {"name":"Unrelated"}],
     "meshes":[{"primitives":[]}],"skins":[{"joints":[3,1],"skeleton":0}],
     "buffers":[],"bufferViews":[],"accessors":[],"animations":[]}
    """);
    private readonly MemoryStream _binary = new();
    public byte[] Bytes => _binary.ToArray();
    public int TimeAccessor, TimeOffset, RotationAccessor, RotationOffset, BindOffset, PositionAccessor;
    public int AddRawBytes(byte[] bytes)
    {
        while (_binary.Length % 4 != 0) _binary.WriteByte(0);
        var offset = (int)_binary.Length;
        _binary.Write(bytes);
        var views = (JArray)Root["bufferViews"]!;
        views.Add(new JObject { ["buffer"] = 0, ["byteOffset"] = offset, ["byteLength"] = bytes.Length });
        return views.Count - 1;
    }
    public int AddRawFloats(float[] values)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        foreach (var value in values) writer.Write(value);
        return AddRawBytes(buffer.ToArray());
    }
    public int AddAccessor(float[] values, string type, int count) => Accessor(values, type, count);
    private int Accessor(float[] values, string type, int count, int? stride = null)
    {
        var view = AddRawFloats(values);
        if (stride.HasValue) Root["bufferViews"]![view]!["byteStride"] = stride.Value;
        var accessors = (JArray)Root["accessors"]!;
        accessors.Add(new JObject { ["bufferView"] = view, ["componentType"] = 5126, ["count"] = count, ["type"] = type });
        return accessors.Count - 1;
    }
    public static Fixture Create()
    {
        var f = new Fixture();
        f.TimeOffset = (int)f._binary.Length;
        f.TimeAccessor = f.Accessor([0, 2], "SCALAR", 2);
        f.RotationOffset = (int)f._binary.Length;
        var q = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
        f.RotationAccessor = f.Accessor([0,0,0,1, q.X,q.Y,q.Z,q.W], "VEC4", 2);
        // Strided output intentionally has unused padding after every vec3.
        f.PositionAccessor = f.Accessor([0,0,0,99, 1,0,0,99], "VEC3", 2, 16);
        var cubic = f.Accessor([0,0,0, 1,1,1, 1,0,0, 0,0,0, 1,1,1, 0,0,0], "VEC3", 6);
        f.BindOffset = (int)f._binary.Length;
        var tip = new float[] {1,0,0,0, 0,1,0,0, 0,0,1,0, -3,-3,0,1};
        var root = new float[] {1,0,0,0, 0,1,0,0, 0,0,1,0, -3,-1,0,1};
        var bind = f.Accessor([..tip, ..root], "MAT4", 2);
        f.Root["skins"]![0]!["inverseBindMatrices"] = bind;
        JObject Animation(string name, string interpolation, int output, int node, string path) => new()
        {
            ["name"] = name,
            ["samplers"] = new JArray(new JObject { ["input"] = f.TimeAccessor, ["output"] = output, ["interpolation"] = interpolation }),
            ["channels"] = new JArray(new JObject { ["sampler"] = 0, ["target"] = new JObject { ["node"] = node, ["path"] = path } })
        };
        ((JArray)f.Root["animations"]!).Add(Animation("Sway", "LINEAR", f.RotationAccessor, 3, "rotation"));
        ((JArray)f.Root["animations"]!).Add(Animation("Step", "STEP", f.PositionAccessor, 2, "translation"));
        ((JArray)f.Root["animations"]!).Add(Animation("Cubic", "CUBICSPLINE", cubic, 3, "scale"));
        f.Root["buffers"] = new JArray(new JObject { ["byteLength"] = f.Bytes.Length });
        return f;
    }
    public static void WriteJson(string path, JObject source, byte[] bytes)
    {
        var copy = (JObject)source.DeepClone();
        if (((JArray)copy["buffers"]!).Count == 0)
            copy["buffers"] = new JArray(new JObject { ["byteLength"] = bytes.Length });
        if (copy["buffers"]![0]!["uri"] == null)
            copy["buffers"]![0]!["uri"] = "data:application/octet-stream;base64," + Convert.ToBase64String(bytes);
        File.WriteAllText(path, copy.ToString(Formatting.None));
    }
    public void WriteGltf(string path, bool external = false)
    {
        var copy = (JObject)Root.DeepClone();
        copy["buffers"] = new JArray(new JObject { ["byteLength"] = Bytes.Length });
        if (external)
        {
            File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(path)!, "Rig Buffer.bin"), Bytes);
            copy["buffers"] = new JArray(new JObject { ["byteLength"] = Bytes.Length, ["uri"] = "Rig%20Buffer.bin" });
        }
        WriteJson(path, copy, Bytes);
    }
    public void WriteGlb(string path)
    {
        var copy = (JObject)Root.DeepClone();
        copy["buffers"] = new JArray(new JObject { ["byteLength"] = Bytes.Length });
        var json = Encoding.UTF8.GetBytes(copy.ToString(Formatting.None));
        using var output = File.Create(path);
        using var writer = new BinaryWriter(output);
        var jsonLength = (json.Length + 3) & ~3;
        var binLength = (Bytes.Length + 3) & ~3;
        writer.Write(0x46546C67u); writer.Write(2u); writer.Write(12 + 8 + jsonLength + 8 + binLength);
        writer.Write(jsonLength); writer.Write(0x4E4F534Au); writer.Write(json);
        for (var i = json.Length; i < jsonLength; i++) writer.Write((byte)' ');
        writer.Write(binLength); writer.Write(0x004E4942u); writer.Write(Bytes);
        for (var i = Bytes.Length; i < binLength; i++) writer.Write((byte)0);
    }
}
