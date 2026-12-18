using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;

namespace KhmlExtract;

/// <summary>Turns exported .ueanim clips into glTF animations on an existing skeleton.</summary>
public static class Clips
{
    private const int FirstVersionWithPath = 10;

    private sealed record Keys(float[] Times, float[] Values);

    public static void Add(Glb glb, string name, string ueanim)
    {
        var nodes = new Dictionary<string, int>();
        foreach (var (node, i) in glb.Array("nodes").Select((n, i) => (n, i)))
            if ((string?)node!["name"] is { } bone) nodes[bone] = i;

        JsonArray samplers = [], channels = [];
        using var data = new MemoryStream();
        var view = glb.AddView([]);                  // filled in once every key has been written
        var times = new Dictionary<string, int>();   // most bones share the same key times

        int Accessor(float[] values, string type, int width, bool bounds)
        {
            var accessor = new JsonObject
            {
                ["bufferView"] = view, ["byteOffset"] = data.Length, ["componentType"] = 5126,
                ["count"] = values.Length / width, ["type"] = type,
            };
            if (bounds) { accessor["min"] = new JsonArray(values.Min()); accessor["max"] = new JsonArray(values.Max()); }
            data.Write(MemoryMarshal.AsBytes(values.AsSpan()));
            glb.Array("accessors").Add(accessor);
            return glb.Array("accessors").Count - 1;
        }

        void Channel(int node, string path, Keys keys, int width)
        {
            if (keys.Times.Length == 0) return;
            var id = Convert.ToBase64String(MemoryMarshal.AsBytes(keys.Times.AsSpan()));
            if (!times.TryGetValue(id, out var input)) times[id] = input = Accessor(keys.Times, "SCALAR", 1, true);
            var output = Accessor(keys.Values, width == 3 ? "VEC3" : "VEC4", width, false);
            samplers.Add(new JsonObject { ["input"] = input, ["output"] = output, ["interpolation"] = "LINEAR" });
            channels.Add(new JsonObject
            {
                ["sampler"] = samplers.Count - 1,
                ["target"] = new JsonObject { ["node"] = node, ["path"] = path },
            });
        }

        foreach (var (bone, position, rotation, scale) in Read(ueanim))
        {
            if (!nodes.TryGetValue(bone, out var node)) continue;
            Channel(node, "translation", position, 3);
            Channel(node, "rotation", rotation, 4);
            if (scale.Values.Any(v => Math.Abs(v - 1) > 1e-4)) Channel(node, "scale", scale, 3);
        }
        if (channels.Count == 0) return;
        glb.ReplaceView(view, data.ToArray());
        glb.Array("animations").Add(new JsonObject { ["name"] = name, ["samplers"] = samplers, ["channels"] = channels });
    }

    private static List<(string Bone, Keys Position, Keys Rotation, Keys Scale)> Read(string path)
    {
        using var r = new BinaryReader(new MemoryStream(File.ReadAllBytes(path)));
        string Text() { var n = r.ReadInt32(); return n <= 0 ? "" : Encoding.UTF8.GetString(r.ReadBytes(n)); }

        if (Encoding.ASCII.GetString(r.ReadBytes(8)) != "UEFORMAT") throw new InvalidDataException($"{path}: not a UEFormat file");
        Text();                                         // kind
        var version = r.ReadByte();
        Text();                                         // object name
        if (version >= FirstVersionWithPath) Text();
        if (r.ReadByte() != 0) throw new InvalidDataException($"{path}: compressed clips are not supported");

        var fps = 30f;
        var tracks = new List<(string, Keys, Keys, Keys)>();

        Keys ReadKeys(int width, Action<float[]> toGltf)
        {
            var n = r.ReadInt32();
            var time = new float[n];
            var values = new float[n * width];
            var key = new float[width];
            for (var i = 0; i < n; i++)
            {
                time[i] = r.ReadInt32() / fps;
                for (var k = 0; k < width; k++) key[k] = r.ReadSingle();
                toGltf(key);
                key.CopyTo(values, i * width);
            }
            return new Keys(time, values);
        }

        // Unreal is left handed with Z up, in centimetres; glTF is right handed with Y up, in metres
        Keys Positions() => ReadKeys(3, v => { (v[0], v[1], v[2]) = (v[0] * 0.01f, v[2] * 0.01f, v[1] * 0.01f); });
        Keys Rotations() => ReadKeys(4, q => { (q[0], q[1], q[2]) = (-q[0], -q[2], -q[1]); });
        Keys Scales() => ReadKeys(3, v => { (v[1], v[2]) = (v[2], v[1]); });

        for (var sections = r.ReadInt32(); sections > 0; sections--)
        {
            var section = Text();
            var length = r.ReadInt32();
            var end = r.BaseStream.Position + length;
            if (section == "METADATA")
            {
                r.ReadInt32();                          // frame count
                var rate = r.ReadSingle();
                if (rate > 0) fps = rate;
            }
            else if (section == "TRACKS")
            {
                for (var n = r.ReadInt32(); n > 0; n--) tracks.Add((Text(), Positions(), Rotations(), Scales()));
            }
            r.BaseStream.Position = end;
        }
        return tracks;
    }
}
