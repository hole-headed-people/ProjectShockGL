using System.Buffers.Binary;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace ProjectShockGL.Animation;

/// <summary>glTF container and typed accessor reader, including sparse overrides.</summary>
internal sealed class GltfData
{
    internal JObject Root { get; }

    private readonly byte[][] _buffers;
    private readonly JArray _views;
    private readonly JArray _accessors;

    internal GltfData(string path)
    {
        var bytes = File.ReadAllBytes(path);

        byte[]? binary = null;
        string json;

        if (Path.GetExtension(path).Equals(".glb", StringComparison.OrdinalIgnoreCase))
        {
            if (bytes.Length < 20 || U32(bytes, 0) != 0x46546C67 || U32(bytes, 4) != 2 || U32(bytes, 8) != bytes.Length)
            {
                throw Error("Invalid GLB header, version or length.");
            }

            json = "";

            var offset = 12;
            var chunks = 0;

            while (offset < bytes.Length)
            {
                if (bytes.Length - offset < 8)
                {
                    throw Error("Truncated GLB chunk header.");
                }

                var length = checked((int)U32(bytes, offset));
                var type = U32(bytes, offset + 4);

                offset += 8;

                if (length % 4 != 0 || length > bytes.Length - offset)
                {
                    throw Error("Invalid GLB chunk length.");
                }

                if (chunks == 0 && type != 0x4E4F534A)
                {
                    throw Error("GLB must start with a JSON chunk.");
                }

                if (type == 0x4E4F534A)
                {
                    if (chunks != 0)
                    {
                        throw Error("Duplicate GLB JSON chunk.");
                    }

                    json = new UTF8Encoding(false, true).GetString(bytes, offset, length);
                }
                else if (type == 0x004E4942)
                {
                    if (binary != null || chunks != 1)
                    {
                        throw Error("GLB BIN must be the second chunk and occur once.");
                    }

                    binary = bytes.AsSpan(offset, length).ToArray();
                }

                offset += length;
                chunks++;
            }
        }
        else if (System.IO.Path.GetExtension(path).Equals(".gltf", StringComparison.OrdinalIgnoreCase))
        {
            json = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
        }
        else
        {
            throw Error("Expected a .gltf or .glb file.");
        }

        Root = JObject.Parse(json, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });

        var asset = Obj(Root["asset"], "asset");

        if ((string?)asset["version"] != "2.0" ||
            (asset["minVersion"] != null && (string?)asset["minVersion"] != "2.0"))
        {
            throw Error("Only glTF 2.0 is supported.");
        }

        if (Array(Root, "extensionsRequired").Count != 0)
        {
            throw Error("Required glTF extensions are not supported by the skeleton loader.");
        }

        var buffers = Array(Root, "buffers");
        _buffers = new byte[buffers.Count][];

        var directory = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!;

        for (var i = 0; i < buffers.Count; i++)
        {
            var buffer = Obj(buffers[i], $"buffers[{i}]");
            var length = Int(buffer, "byteLength");

            if (length <= 0)
            {
                throw Error($"buffers[{i}].byteLength must be positive.");
            }

            var uri = (string?)buffer["uri"];
            byte[] data;

            if (uri == null)
            {
                if (i != 0 || binary == null || binary.Length - length is < 0 or > 3)
                {
                    throw Error("Missing or invalid GLB buffer.");
                }

                data = binary;
            }
            else if (uri.StartsWith("data:", StringComparison.Ordinal))
            {
                var comma = uri.IndexOf(',');

                if (comma < 0 || (uri[..comma] != "data:application/octet-stream;base64"
                                  && uri[..comma] != "data:application/gltf-buffer;base64"))
                {
                    throw Error("Expected a base64 glTF buffer data URI.");
                }

                data = Convert.FromBase64String(uri[(comma + 1)..]);
            }
            else
            {
                var relative = Uri.UnescapeDataString(uri).Replace('/', Path.DirectorySeparatorChar);

                if (Path.IsPathRooted(relative) || relative.Contains(':') || relative.Contains('?') ||
                    relative.Contains('#'))
                {
                    throw Error("External buffers must use local relative paths.");
                }

                var full = Path.GetFullPath(Path.Combine(directory, relative));

                if (!full.StartsWith(directory + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase))
                {
                    throw Error("External buffer must stay inside the glTF asset directory.");
                }

                data = File.ReadAllBytes(full);
            }

            if (data.Length < length)
            {
                throw Error($"buffers[{i}] is shorter than its declared byteLength.");
            }

            // Do not allow accessors to consume GLB padding or undeclared trailing bytes.
            _buffers[i] = data.AsSpan(0, length).ToArray();
        }

        _views = Array(Root, "bufferViews");
        _accessors = Array(Root, "accessors");
    }

    internal bool IsIntegerAccessor(int index) => Int(Obj(At(_accessors, index, "accessor"), "accessor"), "componentType") != 5126;

    internal float[][] Floats(int index, string type, bool allowNormalizedRotation = false, bool allowNormalizedUnsigned = false)
    {
        var accessor = Obj(At(_accessors, index, "accessor"), $"accessors[{index}]");
        var component = Int(accessor, "componentType");
        var normalized = (bool?)accessor["normalized"] == true;
        var allowedInteger = normalized && ((allowNormalizedRotation && component is 5120 or 5121 or 5122 or 5123)
            || (allowNormalizedUnsigned && component is 5121 or 5123));
        if ((string?)accessor["type"] != type || (!allowedInteger && (component != 5126 || normalized)))
            throw Error($"accessors[{index}] must be non-normalized FLOAT {type} or a supported normalized attribute.");
        var size = component switch { 5120 or 5121 => 1, 5122 or 5123 => 2, _ => 4 };
        return Decode(accessor, Width(type), size, (bytes, offset) =>
        {
            var value = component switch
            {
                5120 => MathF.Max(unchecked((sbyte)bytes[offset]) / 127f, -1),
                5121 => bytes[offset] / 255f,
                5122 => MathF.Max(BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(offset)) / 32767f, -1),
                5123 => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset)) / 65535f,
                _ => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(offset)))
            };
            if (!float.IsFinite(value)) throw Error("Accessor contains a non-finite float.");
            return value;
        });
    }

    internal uint[][] Unsigned(int index, string type, bool allowUInt32 = false)
    {
        var accessor = Obj(At(_accessors, index, "accessor"), $"accessors[{index}]");
        var component = Int(accessor, "componentType");
        if ((string?)accessor["type"] != type || (bool?)accessor["normalized"] == true
            || !(component is 5121 or 5123 || (allowUInt32 && component == 5125)))
            throw Error($"accessors[{index}] must be non-normalized unsigned {type}.");
        var size = component switch { 5121 => 1, 5123 => 2, _ => 4 };
        var values = Decode(accessor, Width(type), size, (bytes, offset) => component switch
        {
            5121 => (uint)bytes[offset],
            5123 => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(offset)),
            _ => U32(bytes, offset)
        });
        var maximum = component switch { 5121 => byte.MaxValue, 5123 => (uint)ushort.MaxValue, _ => uint.MaxValue };
        if (type == "SCALAR" && values.Any(v => v[0] == maximum))
            throw Error("Primitive indices must not use the component type's primitive-restart value.");
        return values;
    }

    private T[][] Decode<T>(JObject accessor, int width, int componentSize, Func<byte[], int, T> read) where T : struct
    {
        var count = Int(accessor, "count");
        if (count <= 0) throw Error("Accessor count must be positive.");
        var offset = Int(accessor, "byteOffset", 0);
        if (offset < 0 || offset % componentSize != 0) throw Error("Accessor byteOffset must be nonnegative and aligned.");
        byte[]? data = null;
        var start = 0;
        var stride = checked(width * componentSize);
        if (accessor["bufferView"] != null)
            (data, start, stride) = Region(Int(accessor, "bufferView"), offset, count, stride, componentSize, true);
        else if (offset != 0) throw Error("Accessor without bufferView cannot have byteOffset.");
        if (data == null && accessor["sparse"] == null) throw Error("Accessor must have bufferView or sparse data.");
        var values = new T[count][];
        for (var i = 0; i < count; i++)
        {
            values[i] = new T[width];
            if (data != null)
                for (var c = 0; c < width; c++) values[i][c] = read(data, start + i * stride + c * componentSize);
        }
        if (accessor["sparse"] != null)
        {
            var sparse = Obj(accessor["sparse"], "accessor.sparse");
            var size = Int(sparse, "count");
            if (size <= 0 || size > count) throw Error("Invalid sparse accessor count.");
            var indices = Obj(sparse["indices"], "sparse.indices");
            var component = Int(indices, "componentType");
            var indexSize = component switch { 5121 => 1, 5123 => 2, 5125 => 4, _ => throw Error("Invalid sparse index component type.") };
            var (indexData, indexStart, _) = Region(Int(indices, "bufferView"), Int(indices, "byteOffset", 0), size, indexSize, indexSize, false);
            var replacements = Obj(sparse["values"], "sparse.values");
            var (valueData, valueStart, _) = Region(Int(replacements, "bufferView"), Int(replacements, "byteOffset", 0), size, width * componentSize, componentSize, false);
            long previous = -1;
            for (var i = 0; i < size; i++)
            {
                var pos = indexStart + i * indexSize;
                long target = component switch { 5121 => indexData[pos], 5123 => BinaryPrimitives.ReadUInt16LittleEndian(indexData.AsSpan(pos)), _ => U32(indexData, pos) };
                if (target <= previous || target >= count) throw Error("Sparse indices must increase and stay inside accessor count.");
                for (var c = 0; c < width; c++) values[(int)target][c] = read(valueData, valueStart + (i * width + c) * componentSize);
                previous = target;
            }
        }
        return values;
    }

    private static int Width(string type) => type switch
    {
        "SCALAR" => 1, "VEC2" => 2, "VEC3" => 3, "VEC4" => 4, "MAT4" => 16,
        _ => throw Error("Unsupported accessor type.")
    };
    private (byte[] Data, int Start, int Stride) Region(int viewIndex, int offset, int count, int elementSize, int alignment, bool allowStride)
    {
        var view = Obj(At(_views, viewIndex, "bufferView"), "bufferView");

        var bufferIndex = Int(view, "buffer");

        if (bufferIndex < 0 || bufferIndex >= _buffers.Length)
        {
            throw Error("bufferView references a missing buffer.");
        }

        var data = _buffers[bufferIndex];

        var start = Int(view, "byteOffset", 0);
        var length = Int(view, "byteLength");
        var stride = Int(view, "byteStride", elementSize);

        if (start < 0 || length <= 0 || (long)start + length > data.Length || offset < 0
            || ((long)start + offset) % alignment != 0 || stride < elementSize
            || (view["byteStride"] != null && (!allowStride || stride < 4 || stride > 252 || stride % 4 != 0))
            || (long)offset + (long)(count - 1) * stride + elementSize > length)
        {
            throw Error("Accessor range, alignment or byteStride is invalid.");
        }

        return (data, checked(start + offset), stride);
    }

    internal static JArray Array(JObject value, string name)
    {
        return value[name] == null
            ? new JArray()
            : value[name] as JArray ?? throw Error($"{name} must be an array.");
    }

    internal static JObject Obj(JToken? value, string name)
    {
        return value as JObject ?? throw Error($"{name} must be an object.");
    }

    internal static int Int(JObject value, string name, int? fallback = null)
    {
        var token = value[name];

        if (token == null && fallback.HasValue)
        {
            return fallback.Value;
        }

        if (token?.Type != JTokenType.Integer)
        {
            throw Error($"{name} must be an integer.");
        }

        var result = token.Value<long>();

        if (result < int.MinValue || result > int.MaxValue)
        {
            throw Error($"{name} is out of range.");
        }

        return (int)result;
    }

    internal static JToken At(JArray values, int index, string name)
    {
        return index >= 0 && index < values.Count
            ? values[index]
            : throw Error($"Invalid {name} index {index}.");
    }

    internal static InvalidDataException Error(string message)
    {
        return new InvalidDataException(message);
    }

    private static uint U32(byte[] data, int offset)
    {
        return BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
    }
}
