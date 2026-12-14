using System.Numerics;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

sealed class SkinFixture
{
    public JObject Root { get; }
    private readonly MemoryStream _bytes = new();
    public int Position, Normal, Uv, Joints0, Joints1, Weights0, Weights1;
    public SkinFixture()
    {
        var nodes = new JArray();
        nodes.Add(new JObject { ["name"] = "Root", ["children"] = new JArray(1,2,3,4,5,6,7) });
        for (var i = 1; i < 8; i++) nodes.Add(new JObject { ["name"] = "Bone" + i });
        // Mesh node translation must NOT be applied on top of skinned joint transforms.
        nodes.Add(new JObject { ["name"] = "Mesh", ["skin"] = 0, ["mesh"] = 0, ["translation"] = new JArray(100,0,0) });
        Root = new JObject { ["asset"] = new JObject { ["version"] = "2.0" }, ["nodes"] = nodes,
            ["skins"] = new JArray(new JObject { ["joints"] = new JArray(0,1,2,3,4,5,6,7) }),
            ["buffers"] = new JArray(), ["bufferViews"] = new JArray(), ["accessors"] = new JArray(),
            ["meshes"] = new JArray(new JObject { ["primitives"] = new JArray() }) };
        Position = Floats([-.4f,-.4f,0, .4f,-.4f,0, 0,.4f,0], "VEC3");
        Normal = Floats([0,0,1, 0,0,1, 0,0,1], "VEC3");
        Uv = Floats([0,0, 1,0, .5f,1], "VEC2");
        Joints0 = Unsigned(Repeat<uint>([0,1,2,3]), "VEC4", 5121);
        Joints1 = Unsigned(Repeat<uint>([4,5,6,7]), "VEC4", 5123);
        Weights0 = Floats(Repeat<float>([.05f,.1f,.15f,.2f]), "VEC4");
        Weights1 = Floats(Repeat<float>([.3f,.09f,.06f,.05f]), "VEC4");
        var indices = Unsigned([0,1,2], "SCALAR", 5125);
        ((JArray)Root["meshes"]![0]!["primitives"]!).Add(new JObject {
            ["attributes"] = new JObject { ["POSITION"] = Position, ["NORMAL"] = Normal, ["TEXCOORD_0"] = Uv,
                ["JOINTS_0"] = Joints0, ["WEIGHTS_0"] = Weights0, ["JOINTS_1"] = Joints1, ["WEIGHTS_1"] = Weights1 },
            ["indices"] = indices });
    }
    public JObject Attributes => (JObject)Root["meshes"]![0]!["primitives"]![0]!["attributes"]!;
    public JObject Primitive => (JObject)Root["meshes"]![0]!["primitives"]![0]!;
    public static T[] Repeat<T>(T[] v) => [..v, ..v, ..v];
    public int Floats(float[] values, string type, bool stride = false)
    {
        using var buffer = new MemoryStream(); using var writer = new BinaryWriter(buffer);
        var width = type switch { "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, _ => 16 };
        for (var i = 0; i < values.Length; i++) { writer.Write(values[i]); if (stride && i % width == width - 1) writer.Write(99f); }
        return Accessor(buffer.ToArray(), type, 5126, values.Length / width, false, stride ? (width + 1) * 4 : null);
    }
    public int Unsigned(uint[] values, string type, int component, bool normalized = false)
    {
        using var buffer = new MemoryStream(); using var writer = new BinaryWriter(buffer);
        foreach (var value in values)
            if (component == 5121) writer.Write((byte)value); else if (component == 5123) writer.Write((ushort)value); else writer.Write(value);
        var width = type == "VEC4" ? 4 : type == "VEC2" ? 2 : 1;
        return Accessor(buffer.ToArray(), type, component, values.Length / width, normalized);
    }
    public int Accessor(byte[] bytes, string type, int component, int count, bool normalized, int? stride = null)
    {
        while (_bytes.Length % 4 != 0) _bytes.WriteByte(0);
        var offset = (int)_bytes.Length; _bytes.Write(bytes);
        var views = (JArray)Root["bufferViews"]!;
        var view = new JObject { ["buffer"] = 0, ["byteOffset"] = offset, ["byteLength"] = bytes.Length };
        if (stride.HasValue) view["byteStride"] = stride.Value;
        views.Add(view);
        var accessors = (JArray)Root["accessors"]!;
        accessors.Add(new JObject { ["bufferView"] = views.Count - 1, ["componentType"] = component,
            ["type"] = type, ["count"] = count, ["normalized"] = normalized });
        return accessors.Count - 1;
    }
    public string Write(string directory, string name = "Skin.gltf")
    {
        var bytes = _bytes.ToArray();
        Root["buffers"] = new JArray(new JObject { ["byteLength"] = bytes.Length,
            ["uri"] = "data:application/octet-stream;base64," + Convert.ToBase64String(bytes) });
        var path = Path.Combine(directory, name);
        if (name.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
        {
            Root["buffers"]![0]!["uri"]!.Parent!.Remove();
            var json = System.Text.Encoding.UTF8.GetBytes(Root.ToString(Formatting.None));
            var paddedJson = (json.Length + 3) & ~3; var paddedBin = (bytes.Length + 3) & ~3;
            using var output = File.Create(path); using var writer = new BinaryWriter(output);
            writer.Write(0x46546C67u); writer.Write(2u); writer.Write(28 + paddedJson + paddedBin);
            writer.Write(paddedJson); writer.Write(0x4E4F534Au); writer.Write(json);
            for (var i = json.Length; i < paddedJson; i++) writer.Write((byte)' ');
            writer.Write(paddedBin); writer.Write(0x004E4942u); writer.Write(bytes);
            for (var i = bytes.Length; i < paddedBin; i++) writer.Write((byte)0);
        }
        else File.WriteAllText(path, Root.ToString(Formatting.None));
        return path;
    }
}
