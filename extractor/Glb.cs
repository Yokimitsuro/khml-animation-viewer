using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;

namespace KhmlExtract;

/// <summary>Minimal binary glTF editor. Data no longer referred to is dropped on save.</summary>
public sealed class Glb
{
    private const uint Magic = 0x46546C67, JsonChunk = 0x4E4F534A, BinChunk = 0x004E4942;

    private readonly JsonObject _json;
    private readonly List<Memory<byte>> _views = [];

    private Glb(JsonObject json, Memory<byte> bin)
    {
        _json = json;
        foreach (var v in Array("bufferViews"))
            _views.Add(bin.Slice((int?)v!["byteOffset"] ?? 0, (int)v["byteLength"]!));
    }

    public static Glb Load(string path)
    {
        var d = File.ReadAllBytes(path);
        if (BinaryPrimitives.ReadUInt32LittleEndian(d) != Magic) throw new InvalidDataException($"{path} is not a .glb");
        var jsonLength = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(12));
        return new Glb(JsonNode.Parse(d.AsSpan(20, jsonLength))!.AsObject(), d.AsMemory(28 + jsonLength));
    }

    public JsonArray Array(string name)
    {
        if (_json[name] is not JsonArray a) _json[name] = a = [];
        return a;
    }

    public ReadOnlySpan<byte> View(int index) => _views[index].Span;

    /// <summary>Edit each element of an accessor in place. Interleaved data is handled; sparse data is not.</summary>
    public void EditElements(int accessor, int elementSize, Action<Span<byte>> edit)
    {
        var a = Array("accessors")[accessor]!;
        var view = (int)a["bufferView"]!;
        var stride = (int?)Array("bufferViews")[view]!["byteStride"] ?? elementSize;
        var start = (int?)a["byteOffset"] ?? 0;
        for (var i = 0; i < (int)a["count"]!; i++) edit(_views[view].Span.Slice(start + i * stride, elementSize));
    }

    public int AddView(byte[] data)
    {
        _views.Add(data);
        Array("bufferViews").Add(new JsonObject { ["buffer"] = 0, ["byteLength"] = data.Length });
        return _views.Count - 1;
    }

    public void ReplaceView(int index, byte[] data)
    {
        _views[index] = data;
        Array("bufferViews")[index]!["byteLength"] = data.Length;
    }

    public int AddImage(string name, byte[] png)
    {
        Array("images").Add(new JsonObject { ["name"] = name, ["bufferView"] = AddView(png), ["mimeType"] = "image/png" });
        return Array("images").Count - 1;
    }

    public int AddTexture(int image)
    {
        Array("textures").Add(new JsonObject { ["source"] = image });
        return Array("textures").Count - 1;
    }

    public void Save(string path)
    {
        DropUnusedImages();
        var views = new JsonArray();
        var order = new List<ReadOnlyMemory<byte>>();
        var remap = new Dictionary<int, int>();
        long length = 0;
        // sparse accessors (facial expressions) refer to data in two more places
        var sparse = Array("accessors").Select(a => a!["sparse"]).OfType<JsonObject>().ToList();
        foreach (var user in Array("accessors").Concat(sparse.Select(s => s["indices"])).Concat(sparse.Select(s => s["values"])).Concat(Array("images")))
        {
            if (user!["bufferView"] is not { } reference) continue;
            var index = (int)reference;
            if (!remap.TryGetValue(index, out var mapped))
            {
                remap[index] = mapped = views.Count;
                var view = Array("bufferViews")[index]!.DeepClone();
                view["byteOffset"] = length;
                views.Add(view);
                order.Add(_views[index]);
                length += Pad(_views[index].Length);
            }
            user["bufferView"] = mapped;
        }
        _json["bufferViews"] = views;
        _json["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = length });
        foreach (var name in new[] { "animations", "images", "textures", "samplers", "materials" })
            if (_json[name] is JsonArray { Count: 0 }) _json.Remove(name);   // glTF forbids empty arrays

        var json = Encoding.UTF8.GetBytes(_json.ToJsonString());
        var total = 12 + 8 + (long)Pad(json.Length) + 8 + length;
        if (total > uint.MaxValue) throw new InvalidDataException("the model is too large for a .glb file");

        using var f = new BinaryWriter(new BufferedStream(File.Create(path), 1 << 20));
        f.Write(Magic); f.Write(2u); f.Write((uint)total);
        f.Write(Pad(json.Length)); f.Write(JsonChunk);
        WritePadded(f, json, (byte)' ');
        f.Write((uint)length); f.Write(BinChunk);
        foreach (var view in order) WritePadded(f, view.Span, 0);
    }

    private void DropUnusedImages()
    {
        var images = Array("images");
        var remap = new Dictionary<int, int>();
        var kept = new JsonArray();
        foreach (var texture in Array("textures"))
        {
            if (texture!["source"] is not { } source) continue;
            if (!remap.TryGetValue((int)source, out var mapped))
            {
                remap[(int)source] = mapped = kept.Count;
                kept.Add(images[(int)source]!.DeepClone());
            }
            texture["source"] = mapped;
        }
        _json["images"] = kept;
    }

    private static int Pad(int n) => (n + 3) & ~3;

    private static void WritePadded(BinaryWriter f, ReadOnlySpan<byte> data, byte filler)
    {
        f.Write(data);
        for (var i = data.Length; i < Pad(data.Length); i++) f.Write(filler);
    }
}
