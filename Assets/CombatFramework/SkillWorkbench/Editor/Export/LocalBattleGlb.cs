using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

internal sealed class LocalBattleGlb
{
    private readonly MemoryStream binary = new MemoryStream();
    private readonly List<object> views = new List<object>(), accessors = new List<object>();
    private readonly List<object> nodes = new List<object>(), meshes = new List<object>(), skins = new List<object>();
    private readonly List<object> images = new List<object>(), textures = new List<object>(), materials = new List<object>();
    private readonly List<object> animations = new List<object>();
    private readonly Dictionary<Material, int> materialIndices = new Dictionary<Material, int>();
    private readonly Transform[] transforms;
    private readonly Dictionary<Transform, int> indices;
    private readonly Pose[] rest;

    private readonly struct Pose
    {
        internal readonly Vector3 Position, Scale;
        internal readonly Quaternion Rotation;
        internal Pose(Transform t) { Position = t.localPosition; Scale = t.localScale; Rotation = t.localRotation; }
        internal void Apply(Transform t) { t.SetLocalPositionAndRotation(Position, Rotation); t.localScale = Scale; }
    }

    private static Dictionary<string, object> Object(params object[] pairs)
    {
        var map = new Dictionary<string, object>();
        for (int i = 0; i < pairs.Length; i += 2) map.Add((string)pairs[i], pairs[i + 1]);
        return map;
    }

    private static int Add(List<object> list, object item) { list.Add(item); return list.Count - 1; }
    private static float[] Position(Vector3 v) => new[] { -v.x, v.y, v.z };
    private static float[] Scale(Vector3 v) => new[] { v.x, v.y, v.z };
    private static float[] Rotation(Quaternion q) => new[] { q.x, -q.y, -q.z, q.w };

    internal LocalBattleGlb(GameObject root)
    {
        transforms = root.GetComponentsInChildren<Transform>(true);
        indices = transforms.Select((value, index) => (value, index)).ToDictionary(x => x.value, x => x.index);
        rest = transforms.Select(t => new Pose(t)).ToArray();
        for (int i = 0; i < transforms.Length; i++)
        {
            var t = transforms[i];
            var pose = rest[i];
            var node = Object("name", t.name.Replace("(Clone)", ""), "translation", Position(pose.Position),
                "rotation", Rotation(pose.Rotation), "scale", Scale(pose.Scale));
            if (t.childCount != 0) node.Add("children", Enumerable.Range(0, t.childCount).Select(j => indices[t.GetChild(j)]).ToArray());
            Add(nodes, node);
        }
    }

    private int View(byte[] data)
    {
        while (binary.Position % 4 != 0) binary.WriteByte(0);
        int offset = checked((int)binary.Position);
        binary.Write(data, 0, data.Length);
        return Add(views, Object("buffer", 0, "byteOffset", offset, "byteLength", data.Length));
    }

    private int Access(Array data, int components, string type, int componentType, float[] min = null, float[] max = null)
    {
        int length = Buffer.ByteLength(data);
        var bytes = new byte[length];
        Buffer.BlockCopy(data, 0, bytes, 0, length);
        var result = Object("bufferView", View(bytes), "componentType", componentType, "count", data.Length / components, "type", type);
        if (min != null) { result.Add("min", min); result.Add("max", max); }
        return Add(accessors, result);
    }

    private int Floats(float[] data, int components, string type, float[] min = null, float[] max = null) =>
        Access(data, components, type, 5126, min, max);

    private int Material(Renderer renderer)
    {
        var material = renderer.sharedMaterial;
        if (!material) throw new InvalidDataException("Missing GLB material on " + renderer.name);
        if (materialIndices.TryGetValue(material, out var found)) return found;
        var source = material.HasProperty("_BaseMap") ? material.GetTexture("_BaseMap") : material.mainTexture;
        if (!source) source = material.mainTexture;
        if (!source) throw new InvalidDataException("Missing GLB texture on " + renderer.name);
        var bytes = LocalBattleActorExport.MaterialPixels(material, source);
        bool jpeg = bytes.Length > 2 && bytes[0] == 0xff && bytes[1] == 0xd8;
        var image = Add(images, Object("bufferView", View(bytes), "mimeType", jpeg ? "image/jpeg" : "image/png"));
        var texture = Add(textures, Object("source", image));
        var result = Object("name", material.name, "alphaMode", "MASK",
            "alphaCutoff", material.HasProperty("_Cutoff") ? Mathf.Max(.01f, material.GetFloat("_Cutoff")) : .01f,
            "pbrMetallicRoughness", Object("baseColorTexture", Object("index", texture), "metallicFactor", 0, "roughnessFactor", 1),
            "extensions", Object("KHR_materials_unlit", Object()));
        return materialIndices[material] = Add(materials, result);
    }

    internal void AddRenderer(Renderer renderer, IReadOnlyList<GameObject> weapons)
    {
        var skin = renderer as SkinnedMeshRenderer;
        var mesh = skin ? skin.sharedMesh : renderer.GetComponent<MeshFilter>()?.sharedMesh;
        if (!mesh || mesh.subMeshCount != 1) throw new InvalidDataException("A single mesh material is required on " + renderer.name);
        var bounds = mesh.bounds;
        var positions = mesh.vertices.SelectMany(Position).ToArray();
        var min = new[] { -bounds.max.x, bounds.min.y, bounds.min.z };
        var max = new[] { -bounds.min.x, bounds.max.y, bounds.max.z };
        var attrs = Object("POSITION", Floats(positions, 3, "VEC3", min, max));
        if (mesh.normals.Length == mesh.vertexCount) attrs.Add("NORMAL", Floats(mesh.normals.SelectMany(Position).ToArray(), 3, "VEC3"));
        attrs.Add("TEXCOORD_0", Floats(mesh.uv.SelectMany(v => new[] { v.x, 1 - v.y }).ToArray(), 2, "VEC2"));
        var triangles = mesh.triangles;
        for (int i = 0; i < triangles.Length; i += 3) (triangles[i + 1], triangles[i + 2]) = (triangles[i + 2], triangles[i + 1]);
        int trianglesAccessor = mesh.vertexCount <= ushort.MaxValue
            ? Access(triangles.Select(v => (ushort)v).ToArray(), 1, "SCALAR", 5123)
            : Access(triangles.Select(v => (uint)v).ToArray(), 1, "SCALAR", 5125);
        var node = (Dictionary<string, object>)nodes[indices[renderer.transform]];
        if (skin)
        {
            var weights = mesh.boneWeights;
            var bones = skin.bones;
            if (weights.Length != mesh.vertexCount || bones.Length != mesh.bindposes.Length ||
                bones.Any(bone => !bone || !indices.ContainsKey(bone)))
                throw new InvalidDataException($"Incomplete GLB skin on {renderer.name}: {weights.Length}/{mesh.vertexCount} weights, " +
                    $"{bones.Length}/{mesh.bindposes.Length} bones, {bones.Count(b => !b || !indices.ContainsKey(b))} outside the exported hierarchy.");
            attrs.Add("JOINTS_0", Access(weights.SelectMany(w => new[] {(ushort)w.boneIndex0, (ushort)w.boneIndex1,
                (ushort)w.boneIndex2, (ushort)w.boneIndex3}).ToArray(), 4, "VEC4", 5123));
            attrs.Add("WEIGHTS_0", Floats(weights.SelectMany(w => new[] {w.weight0, w.weight1, w.weight2, w.weight3}).ToArray(), 4, "VEC4"));
            var matrices = mesh.bindposes.SelectMany(Matrix).ToArray();
            node.Add("skin", Add(skins, Object("joints", bones.Select(b => indices[b]).ToArray(),
                "inverseBindMatrices", Floats(matrices, 16, "MAT4"))));
        }
        var weapon = weapons.FirstOrDefault(w => renderer.transform.IsChildOf(w.transform));
        if (weapon) node.Add("extras", Object("attachment", weapon.name.Replace("(Clone)", ""), "bone", weapon.transform.parent.name));
        var primitive = Object("attributes", attrs, "indices", trianglesAccessor, "material", Material(renderer));
        node.Add("mesh", Add(meshes, Object("name", mesh.name, "primitives", new[] {primitive})));
    }

    private static IEnumerable<float> Matrix(Matrix4x4 matrix)
    {
        for (int col = 0; col < 4; col++)
            for (int row = 0; row < 4; row++)
                yield return (row == 0) != (col == 0) ? -matrix[row, col] : matrix[row, col];
    }

    internal void AddAnimation(GameObject subject, AnimationClip clip, string assetId, float sampleRate)
    {
        for (int i = 0; i < transforms.Length; i++) rest[i].Apply(transforms[i]);
        float duration = Mathf.Max(.001f, clip.length);
        int count = Mathf.Max(2, Mathf.CeilToInt(clip.length * sampleRate) + 1);
        var times = Enumerable.Range(0, count).Select(i => duration * i / (count - 1)).ToArray();
        var samples = new Pose[transforms.Length][];
        for (int i = 0; i < samples.Length; i++) samples[i] = new Pose[count];
        for (int frame = 0; frame < count; frame++)
        {
            clip.SampleAnimation(subject, Mathf.Min(times[frame], clip.length));
            for (int i = 0; i < transforms.Length; i++) samples[i][frame] = new Pose(transforms[i]);
        }
        var channels = new List<object>();
        var samplers = new List<object>();
        int input = -1, constantInput = -1;
        for (int i = 0; i < transforms.Length; i++)
        {
            var positions = samples[i].Select(p => Position(p.Position)).ToArray();
            var scales = samples[i].Select(p => Scale(p.Scale)).ToArray();
            var rotations = samples[i].Select(p => Rotation(p.Rotation)).ToArray();
            for (int frame = 1; frame < count; frame++)
            {
                if (Dot(rotations[frame - 1], rotations[frame]) < 0)
                    for (int n = 0; n < 4; n++) rotations[frame][n] = -rotations[frame][n];
            }
            Track(i, "translation", positions, Position(rest[i].Position));
            Track(i, "rotation", rotations, Rotation(rest[i].Rotation));
            Track(i, "scale", scales, Scale(rest[i].Scale));
        }
        if (channels.Count == 0)
            Track(0, "translation", new[] {Position(rest[0].Position)}, new[] {float.MaxValue, 0f, 0f});
        Add(animations, Object("name", clip.name, "samplers", samplers, "channels", channels,
            "extras", Object("assetId", assetId, "duration", duration)));

        void Track(int node, string path, float[][] values, float[] initial)
        {
            bool constant = values.Skip(1).All(v => Equal(v, values[0]));
            if (constant && Equal(values[0], initial)) return;
            if (constant && constantInput < 0) constantInput = Floats(new[] {0f}, 1, "SCALAR", new[] {0f}, new[] {0f});
            if (!constant && input < 0) input = Floats(times, 1, "SCALAR", new[] {0f}, new[] {duration});
            int components = initial.Length;
            int output = Floats((constant ? values.Take(1) : values).SelectMany(v => v).ToArray(), components, "VEC" + components);
            int sampler = Add(samplers, Object("input", constant ? constantInput : input, "interpolation", "LINEAR", "output", output));
            Add(channels, Object("sampler", sampler, "target", Object("node", node, "path", path)));
        }
    }

    private static bool Equal(float[] a, float[] b)
    {
        for (int i = 0; i < a.Length; i++) if (Math.Abs(a[i] - b[i]) > .000001f) return false;
        return true;
    }

    private static float Dot(float[] a, float[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2] + a[3] * b[3];

    internal byte[] Encode(IEnumerable<Transform> anchors, string idle)
    {
        var sockets = new Dictionary<string, object>();
        foreach (var anchor in anchors) if (!sockets.ContainsKey(anchor.name)) sockets.Add(anchor.name, indices[anchor]);
        var gltf = Object("asset", Object("version", "2.0", "generator", "Skill Workbench"), "scene", 0,
            "scenes", new[] {Object("nodes", new[] {0})}, "nodes", nodes, "meshes", meshes,
            "materials", materials, "textures", textures, "images", images, "animations", animations,
            "bufferViews", views, "accessors", accessors, "buffers", new[] {Object("byteLength", binary.Length)},
            "extensionsUsed", new[] {"KHR_materials_unlit"}, "extras", Object("anchors", sockets, "idle", idle));
        if (skins.Count > 0) gltf.Add("skins", skins);
        byte[] json = Encoding.UTF8.GetBytes(Json(gltf));
        int jsonLength = (json.Length + 3) & ~3, binSize = checked(((int)binary.Length + 3) & ~3);
        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output, Encoding.UTF8, true);
        writer.Write(0x46546c67u); writer.Write(2u); writer.Write(28 + jsonLength + binSize);
        writer.Write(jsonLength); writer.Write(0x4e4f534au); writer.Write(json);
        for (int i = json.Length; i < jsonLength; i++) writer.Write((byte)32);
        writer.Write(binSize); writer.Write(0x004e4942u); writer.Write(binary.ToArray());
        for (long i = binary.Length; i < binSize; i++) writer.Write((byte)0);
        return output.ToArray();
    }

    internal static string Json(object value)
    {
        var output = new StringBuilder();
        Append(value);
        return output.ToString();

        void Append(object item)
        {
            if (item is string text)
            {
                output.Append('"');
                foreach (char c in text)
                {
                    if (c == '"' || c == '\\') output.Append('\\').Append(c);
                    else if (c < 32 || c == '\u2028' || c == '\u2029') output.Append("\\u").Append(((int)c).ToString("x4"));
                    else output.Append(c);
                }
                output.Append('"');
            }
            else if (item is IDictionary map)
            {
                output.Append('{');
                bool comma = false;
                foreach (DictionaryEntry entry in map)
                {
                    if (comma) output.Append(',');
                    Append(entry.Key); output.Append(':'); Append(entry.Value); comma = true;
                }
                output.Append('}');
            }
            else if (item is IEnumerable list)
            {
                output.Append('[');
                bool comma = false;
                foreach (var entry in list)
                {
                    if (comma) output.Append(',');
                    Append(entry); comma = true;
                }
                output.Append(']');
            }
            else if (item is IFormattable number)
            {
                if (item is float f && (float.IsNaN(f) || float.IsInfinity(f))) throw new InvalidDataException("Non-finite GLB data");
                output.Append(number.ToString(null, CultureInfo.InvariantCulture));
            }
            else throw new InvalidDataException("Unsupported GLB JSON value");
        }
    }
}
