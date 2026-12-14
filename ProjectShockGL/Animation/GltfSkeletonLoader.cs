using System.Numerics;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static ProjectShockGL.Animation.GltfData;

namespace ProjectShockGL.Animation;

internal static class GltfSkeletonLoader
{
    internal static SkeletalMesh Read(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        try
        {
            return Load(new GltfData(path));
        }
        catch (Exception error) when (error is InvalidDataException or ArgumentException or JsonException or OverflowException or FormatException)
        {
            throw new InvalidDataException($"Skeletal mesh '{path}': {error.Message}", error);
        }
    }

    private static SkeletalMesh Load(GltfData data)
    {
        var root = data.Root;
        var skins = Array(root, "skins");

        if (skins.Count != 1)
        {
            throw Error("Exactly one skin (skeleton) is required.");
        }

        var skin = Obj(skins[0], "skins[0]");
        var nodes = Array(root, "nodes");

        var parents = Enumerable.Repeat(-1, nodes.Count).ToArray();

        var transforms = new BoneTransform[nodes.Count];
        var children = new int[nodes.Count][];

        for (var i = 0; i < nodes.Count; i++)
        {
            var node = Obj(nodes[i], $"nodes[{i}]");
            children[i] = Indices(GltfData.Array(node, "children"), nodes.Count, "node child");

            foreach (var child in children[i])
            {
                if (parents[child] != -1)
                {
                    throw Error($"Node {child} has more than one parent or repeated child reference.");
                }

                parents[child] = i;
            }

            transforms[i] = Transform(node, i);
        }

        // Validate the entire source forest, including nodes not used as joints.
        var queue = new Queue<int>(Enumerable.Range(0, nodes.Count).Where(i => parents[i] < 0));
        var visited = 0;

        while (queue.TryDequeue(out var node))
        {
            visited++;
            foreach (var child in children[node])
            {
                queue.Enqueue(child);
            }
        }

        if (visited != nodes.Count)
        {
            throw Error("Node hierarchy contains a cycle.");
        }

        var joints = Indices(Array(skin, "joints"), nodes.Count, "skin joint");

        if (joints.Length == 0 || joints.Distinct().Count() != joints.Length)
        {
            throw Error("Skin joints must be nonempty and unique.");
        }

        if (joints.Select(RootOf).Distinct().Count() != 1) throw Error("Skin joints must have a common root.");
        if (skin["skeleton"] != null)
        {
            var pivot = Int(skin, "skeleton");
            At(nodes, pivot, "skin.skeleton");
            foreach (var joint in joints)
            {
                var cursor = joint;
                while (cursor != -1 && cursor != pivot) cursor = parents[cursor];
                if (cursor != pivot) throw Error("skin.skeleton must be an ancestor of every joint.");
            }
        }
        var included = new HashSet<int>();
        void Include(int index) { while (index >= 0 && included.Add(index)) index = parents[index]; }
        foreach (var joint in joints) Include(joint);
        var meshNodes = new List<int>();
        for (var i = 0; i < nodes.Count; i++)
        {
            var node = (JObject)nodes[i];
            if (node["skin"] == null) continue;
            if (Int(node, "skin") != 0) throw Error($"Node {i} references a missing skin.");
            var meshes = GltfData.Array(root, "meshes");
            At(meshes, Int(node, "mesh"), "skinned mesh");
            meshNodes.Add(i);
            Include(i);
        }
        var sourceNodes = included.Order().ToArray();
        var boneIndices = sourceNodes.Select((node, index) => (node, index)).ToDictionary(x => x.node, x => x.index);
        var bones = sourceNodes.Select(node => new SkeletonBone(Name((JObject)nodes[node], "Node", node),
            parents[node] < 0 ? -1 : boneIndices[parents[node]], transforms[node])).ToArray();
        var skeleton = new Skeleton(bones);
        var matrices = Enumerable.Repeat(Matrix4x4.Identity, joints.Length).ToArray();
        if (skin["inverseBindMatrices"] != null)
        {
            var values = data.Floats(Int(skin, "inverseBindMatrices"), "MAT4");
            if (values.Length < joints.Length) throw Error("Not enough inverse bind matrices for skin.joints.");
            for (var i = 0; i < joints.Length; i++)
            {
                matrices[i] = Matrix(values[i]);
                if (!Affine(matrices[i]) || !Matrix4x4.Invert(matrices[i], out _))
                    throw Error($"Inverse bind matrix {i} must be affine and invertible.");
            }
        }
        var animations = GltfData.Array(root, "animations");
        var clips = new AnimationClip[animations.Count];
        for (var i = 0; i < animations.Count; i++)
            clips[i] = Clip(data, Obj(animations[i], $"animations[{i}]"), i, nodes, boneIndices, skeleton);
        return new SkeletalMesh(skeleton, clips, sourceNodes, joints.Select(j => boneIndices[j]).ToArray(), matrices,
            meshNodes.Select(n => boneIndices[n]).ToArray(), GltfSkinGeometry.Read(data, meshNodes, joints.Length));

        int RootOf(int index)
        {
            while (parents[index] >= 0)
            {
                index = parents[index];
            }

            return index;
        }
    }

    private static AnimationClip Clip(GltfData data, JObject animation, int index, JArray nodes,
        Dictionary<int, int> boneIndices, Skeleton skeleton)
    {
        var samplers = Array(animation, "samplers");
        var channels = Array(animation, "channels");

        if (samplers.Count == 0 || channels.Count == 0)
        {
            throw Error($"Animation {index} must have channels and samplers.");
        }

        var vectors = new Dictionary<(int Node, string Path), Vector3AnimationTrack>();
        var rotations = new Dictionary<int, QuaternionAnimationTrack>();
        var targets = new HashSet<(int Node, string Path)>();

        var duration = 0f;

        foreach (var item in channels)
        {
            var channel = Obj(item, "animation channel");
            var target = Obj(channel["target"], "animation target");
            var node = Int(target, "node");

            At(nodes, node, "animation target");

            var path = (string?)target["path"];

            if (path is not ("translation" or "rotation" or "scale"))
            {
                throw Error($"Animation {index}: only translation, rotation and scale channels are supported (got '{path}').");
            }

            if (!boneIndices.ContainsKey(node))
            {
                throw Error($"Animation {index} targets node {node} outside the imported skeleton hierarchy.");
            }

            if (((JObject)nodes[node])["matrix"] != null)
            {
                throw Error($"Animated node {node} must use TRS, not matrix.");
            }

            if (!targets.Add((node, path)))
            {
                throw Error($"Animation {index} repeats {path} for node {node}.");
            }

            var sampler = Obj(At(samplers, Int(channel, "sampler"), "animation sampler"), "animation sampler");

            var mode = ((string?)sampler["interpolation"] ?? "LINEAR") switch
            {
                "STEP" => AnimationInterpolation.Step,
                "LINEAR" => AnimationInterpolation.Linear,
                "CUBICSPLINE" => AnimationInterpolation.Cubic,
                var invalid => throw Error($"Unsupported interpolation '{invalid}'.")
            };

            var times = data.Floats(Int(sampler, "input"), "SCALAR").Select(t => t[0]).ToArray();
            var outputIndex = Int(sampler, "output");
            var output = data.Floats(outputIndex, path == "rotation" ? "VEC4" : "VEC3", path == "rotation");
            var multiplier = mode == AnimationInterpolation.Cubic ? 3 : 1;

            if ((long)times.Length * multiplier != output.Length)
            {
                throw Error("Animation input/output key counts do not match.");
            }

            for (var k = 0; k < times.Length; k++)
            {
                if (times[k] < 0 || (k > 0 && times[k] <= times[k - 1]))
                {
                    throw Error("Animation times must be nonnegative and strictly increasing.");
                }
            }

            duration = MathF.Max(duration, times[^1]);

            if (path == "rotation")
            {
                Quaternion Q(int k)
                {
                    return new Quaternion(output[k][0], output[k][1], output[k][2], output[k][3]);
                }

                Quaternion ValueQ(int k) => data.IsIntegerAccessor(outputIndex) ? Quaternion.Normalize(Q(k)) : Q(k);

                var keys = Enumerable.Range(0, times.Length).Select(k => mode == AnimationInterpolation.Cubic
                    ? new AnimationKey<Quaternion>(times[k], ValueQ(k * 3 + 1), Q(k * 3), Q(k * 3 + 2))
                    : new AnimationKey<Quaternion>(times[k], ValueQ(k))).ToArray();

                rotations.Add(node, new QuaternionAnimationTrack(keys, mode));
            }
            else
            {
                Vector3 V(int k)
                {
                    return new Vector3(output[k][0], output[k][1], output[k][2]);
                }

                var keys = Enumerable.Range(0, times.Length).Select(k => mode == AnimationInterpolation.Cubic
                    ? new AnimationKey<Vector3>(times[k], V(k * 3 + 1), V(k * 3), V(k * 3 + 2))
                    : new AnimationKey<Vector3>(times[k], V(k))).ToArray();

                vectors.Add((node, path), new Vector3AnimationTrack(keys, mode));
            }
        }

        var tracks = targets.Select(t => t.Node).Distinct().Order().Select(node =>
        {
            vectors.TryGetValue((node, "translation"), out var position);
            vectors.TryGetValue((node, "scale"), out var scale);
            rotations.TryGetValue(node, out var rotation);
            return new BoneAnimationTrack(skeleton.Bones[boneIndices[node]].Name, position, rotation, scale);
        });

        return new AnimationClip(Name(animation, "Animation", index), duration, tracks);
    }

    private static BoneTransform Transform(JObject node, int index)
    {
        if (node["matrix"] != null)
        {
            if (node["translation"] != null || node["rotation"] != null || node["scale"] != null)
            {
                throw Error($"Node {index} cannot combine matrix with TRS.");
            }

            var matrix = Matrix(Numbers(node["matrix"], 16, "node.matrix"));

            if (!Affine(matrix) || !Matrix4x4.Decompose(matrix, out var scale, out var rotation, out var position))
            {
                throw Error($"Node {index} matrix contains unsupported shear or cannot be represented as TRS.");
            }

            var transform = new BoneTransform(position, rotation, scale).Validated();
            var reconstructed = transform.ToMatrix();

            var original = Elements(matrix);
            var rebuilt = Elements(reconstructed);

            if (original.Where((v, i) => MathF.Abs(v - rebuilt[i]) > .0001f * MathF.Max(1, MathF.Abs(v))).Any())
            {
                throw Error($"Node {index} matrix contains unsupported shear.");
            }

            return transform;
        }
        var p = node["translation"] == null ? new float[3] : Numbers(node["translation"], 3, "node.translation");
        var r = node["rotation"] == null ? new float[] { 0, 0, 0, 1 } : Numbers(node["rotation"], 4, "node.rotation");
        var s = node["scale"] == null ? new float[] { 1, 1, 1 } : Numbers(node["scale"], 3, "node.scale");

        var q = new Quaternion(r[0], r[1], r[2], r[3]);

        if (MathF.Abs(q.LengthSquared() - 1) > .001f)
        {
            throw Error($"Node {index} rotation must be a unit quaternion.");
        }

        return new BoneTransform(new Vector3(p[0], p[1], p[2]), q, new Vector3(s[0], s[1], s[2])).Validated();
    }

    // glTF column-major arrays become System.Numerics row-vector matrices with the same linear element order.
    private static Matrix4x4 Matrix(float[] v)
    {
        return new Matrix4x4(v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7],
            v[8], v[9], v[10], v[11], v[12], v[13], v[14], v[15]);
    }

    private static float[] Elements(Matrix4x4 m)
    {
        return
        [
            m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24,
            m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44
        ];
    }

    private static bool Affine(Matrix4x4 m)
    {
        return m.M14 == 0 && m.M24 == 0 && m.M34 == 0 && m.M44 == 1;
    }

    private static string Name(JObject value, string prefix, int index)
    {
        if (value["name"] == null)
        {
            return $"{prefix}_{index}";
        }

        if (value["name"]!.Type != JTokenType.String || string.IsNullOrWhiteSpace((string?)value["name"]))
        {
            throw Error($"{prefix} {index} has an empty or invalid name.");
        }

        return (string)value["name"]!;
    }
    private static int[] Indices(JArray values, int count, string label)
    {
        return values.Select(v =>
        {
            if (v.Type != JTokenType.Integer || v.Value<long>() < 0 || v.Value<long>() >= count)
            {
                throw Error($"Invalid {label} index.");
            }

            return v.Value<int>();

        }).ToArray();
    }

    private static float[] Numbers(JToken? value, int count, string label)
    {
        if (value is not JArray array || array.Count != count)
        {
            throw Error($"{label} must contain {count} numbers.");
        }

        return array.Select(v =>
        {
            if (v.Type is not (JTokenType.Integer or JTokenType.Float))
            {
                throw Error($"{label} must be numeric.");
            }

            var number = v.Value<float>();

            if (!float.IsFinite(number))
            {
                throw Error($"{label} must be finite.");
            }

            return number;
        }).ToArray();
    }
}
