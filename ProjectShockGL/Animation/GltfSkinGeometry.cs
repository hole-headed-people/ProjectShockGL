using System.Numerics;
using Newtonsoft.Json.Linq;
using static ProjectShockGL.Animation.GltfData;

namespace ProjectShockGL.Animation;

internal static class GltfSkinGeometry
{
    internal static SkeletalMeshPrimitive[] Read(GltfData data, IEnumerable<int> meshNodes, int jointCount)
    {
        var result = new List<SkeletalMeshPrimitive>();

        foreach (var nodeIndex in meshNodes)
        {
            var node = Obj(At(Array(data.Root, "nodes"), nodeIndex, "mesh node"), "mesh node");
            var mesh = Obj(At(Array(data.Root, "meshes"), Int(node, "mesh"), "mesh"), "mesh");

            foreach (var item in Array(mesh, "primitives"))
            {
                var primitive = Obj(item, "mesh primitive");

                if (Array(primitive, "targets").Count != 0)
                {
                    throw Error("Morph targets are not supported for skeletal meshes.");
                }

                var attributes = Obj(primitive["attributes"], "primitive.attributes");
                var positions = data.Floats(Int(attributes, "POSITION"), "VEC3");

                var count = positions.Length;

                var normals = attributes["NORMAL"] == null ? null : data.Floats(Int(attributes, "NORMAL"), "VEC3");
                var uv = attributes["TEXCOORD_0"] == null ? null : data.Floats(Int(attributes, "TEXCOORD_0"), "VEC2", allowNormalizedUnsigned: true);

                if ((normals != null && normals.Length != count) || (uv != null && uv.Length != count))
                {
                    throw Error("All primitive attributes must have the same vertex count.");
                }

                var jointSets = new List<uint[][]>();
                var weightSets = new List<float[][]>();

                var set = 0;

                while (attributes[$"JOINTS_{set}"] != null || attributes[$"WEIGHTS_{set}"] != null)
                {
                    if (attributes[$"JOINTS_{set}"] == null || attributes[$"WEIGHTS_{set}"] == null)
                        throw Error($"JOINTS_{set} and WEIGHTS_{set} must be paired and consecutive.");
                    var joints = data.Unsigned(Int(attributes, $"JOINTS_{set}"), "VEC4");
                    var weights = data.Floats(Int(attributes, $"WEIGHTS_{set}"), "VEC4", allowNormalizedUnsigned: true);

                    if (joints.Length != count || weights.Length != count)
                    {
                        throw Error("Skin attributes must match the vertex count.");
                    }

                    jointSets.Add(joints);
                    weightSets.Add(weights);

                    set++;
                }

                if (set == 0)
                {
                    throw Error("Skinned primitives require JOINTS_0 and WEIGHTS_0.");
                }

                if (attributes.Properties().Any(p => (p.Name.StartsWith("JOINTS_", StringComparison.Ordinal)
                                                      || p.Name.StartsWith("WEIGHTS_", StringComparison.Ordinal))
                                                     && !Enumerable.Range(0, set).Any(i =>
                                                         p.Name == $"JOINTS_{i}" || p.Name == $"WEIGHTS_{i}")))
                {
                    throw Error("Joint and weight sets must be consecutive and paired.");
                }

                var vertices = new SkinnedVertex[count];

                for (var v = 0; v < count; v++)
                {
                    var influences = new Dictionary<uint, double>();

                    for (var s = 0; s < set; s++)
                    {
                        for (var c = 0; c < 4; c++)
                        {
                            var joint = jointSets[s][v][c];
                            var weight = weightSets[s][v][c];

                            if (joint >= jointCount || weight < 0)
                            {
                                throw Error("Skin joint index or weight is invalid.");
                            }

                            if (weight == 0)
                            {
                                continue;
                            }

                            if (!influences.TryAdd(joint, weight))
                            {
                                throw Error("A vertex has duplicate nonzero joint influences.");
                            }
                        }
                    }

                    var strongest = influences.OrderByDescending(p => p.Value).ThenBy(p => p.Key).Take(4).ToArray();

                    if (strongest.Length == 0)
                    {
                        throw Error("A skinned vertex must have at least one positive weight.");
                    }

                    var sum = strongest.Sum(p => p.Value);
                    var normal = normals == null ? Vector3.UnitZ : V(normals[v]);

                    if (normals != null && (!float.IsFinite(normal.LengthSquared()) || normal.LengthSquared() <= 0))
                    {
                        throw Error("Vertex normals must be finite nonzero vectors.");
                    }

                    vertices[v] = new SkinnedVertex(V(positions[v]), Vector3.Normalize(normal),
                        uv == null ? Vector2.Zero : new Vector2(uv[v][0], uv[v][1]),
                        new JointIndices(Joint(0), Joint(1), Joint(2), Joint(3)), new Vector4(Weight(0), Weight(1), Weight(2), Weight(3)));

                    continue;

                    float Weight(int c)
                    {
                        return c < strongest.Length ? (float)(strongest[c].Value / sum) : 0;
                    }

                    uint Joint(int c)
                    {
                        return c < strongest.Length ? strongest[c].Key : 0;
                    }
                }

                var indices = primitive["indices"] == null ? Enumerable.Range(0, count).Select(i => (uint)i).ToArray()
                    : data.Unsigned(Int(primitive, "indices"), "SCALAR", allowUInt32: true).Select(i => i[0]).ToArray();

                if (indices.Any(i => i >= count))
                {
                    throw Error("Primitive index is outside the vertex range.");
                }

                indices = Triangles(indices, Int(primitive, "mode", 4));

                if (normals == null)
                {
                    var flat = new SkinnedVertex[indices.Length];

                    for (var i = 0; i < indices.Length; i += 3)
                    {
                        var normal = Vector3.Cross(vertices[indices[i + 1]].Position - vertices[indices[i]].Position,
                            vertices[indices[i + 2]].Position - vertices[indices[i]].Position);

                        normal = normal.LengthSquared() > 0 && float.IsFinite(normal.LengthSquared()) ? Vector3.Normalize(normal) : Vector3.UnitZ;

                        for (var j = 0; j < 3; j++)
                        {
                            flat[i + j] = vertices[indices[i + j]] with { Normal = normal };
                        }
                    }

                    vertices = flat;
                    indices = Enumerable.Range(0, flat.Length).Select(i => (uint)i).ToArray();
                }

                var material = Int(primitive, "material", -1);

                if (material < -1 || (material >= 0 && material >= Array(data.Root, "materials").Count))
                {
                    throw Error("Invalid primitive material index.");
                }

                result.Add(new SkeletalMeshPrimitive(vertices, indices, nodeIndex, material));
            }
        }

        return result.ToArray();
    }

    private static Vector3 V(float[] v)
    {
        return new Vector3(v[0], v[1], v[2]);
    }

    private static uint[] Triangles(uint[] indices, int mode)
    {
        if (mode == 4)
        {
            if (indices.Length == 0 || indices.Length % 3 != 0)
            {
                throw Error("Triangle index count must be positive and divisible by three.");
            }

            return indices;
        }

        if (mode is not (5 or 6) || indices.Length < 3)
        {
            throw Error("Only triangle, triangle strip and triangle fan primitives are supported.");
        }

        var result = new uint[checked((indices.Length - 2) * 3)];

        for (var i = 0; i < indices.Length - 2; i++)
        {
            result[i * 3] = mode == 6 ? indices[0] : indices[i + (i % 2)];
            result[i * 3 + 1] = mode == 6 ? indices[i + 1] : indices[i + 1 - (i % 2)];
            result[i * 3 + 2] = indices[i + 2];
        }

        return result;
    }
}
