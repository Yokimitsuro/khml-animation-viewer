using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse_Conversion;
using CUE4Parse_Conversion.Options;

namespace KhmlExtract;

/// <summary>Exports every model and its clips, then assembles one .glb per model.</summary>
public sealed class Extraction(GameFiles files, string output, Report report)
{
    private const int UnsignedByte = 5121, Float = 5126;   // glTF component types
    private const int Batch = 40;   // bounds how many decoded assets are in memory at once
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly string _work = Path.Combine(output, "work");

    public async Task<int> Run()
    {
        var models = Catalog.Build(files.Packages);
        await Export("Exporting models", models.Select(m => m.Mesh), EMeshFormat.Gltf2);
        await Export("Exporting animations", models.SelectMany(m => m.Clips), EMeshFormat.UEFormat);

        Directory.CreateDirectory(Path.Combine(output, "anims"));
        var clipCounts = new int?[models.Count];
        var labels = new ConcurrentDictionary<string, Gesture>();
        var materials = new Materials(files);
        var done = 0;
        report.Step("Building models", 0, models.Count);
        var threads = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 6) };
        Parallel.For(0, models.Count, threads, i =>
        {
            clipCounts[i] = Build(models[i], materials, labels);
            report.Step("Building models", Interlocked.Increment(ref done), models.Count);
        });

        var built = models.Zip(clipCounts).Where(m => m.Second != null).ToList();
        if (built.Count == 0) throw new ExtractException("No model could be read from these files.");
        File.WriteAllText(Path.Combine(output, "anim_manifest.json"), JsonSerializer.Serialize(
            built.Select(m => new { id = m.First.Id, cat = m.First.Category, name = m.First.Name, glb = m.First.File, n = m.Second }), Json));
        File.WriteAllText(Path.Combine(output, "anim_db.json"), JsonSerializer.Serialize(
            labels.OrderBy(l => l.Key, StringComparer.Ordinal)
                .ToDictionary(l => l.Key, l => new { type = l.Value.Type, gesture = l.Value.Label, source = l.Value.Source }), Json));
        Directory.Delete(_work, true);
        return built.Count;
    }

    private string Exported(string package, string extension) =>
        Path.Combine(_work, "FungorGame", "Content", package.Replace('/', Path.DirectorySeparatorChar) + extension);

    private async Task Export(string title, IEnumerable<string> packages, EMeshFormat format)
    {
        var all = packages.Distinct().ToList();
        var options = new ExportOptions(meshFormat: format, textureFormat: ETextureFormat.Png);
        for (var start = 0; start < all.Count; start += Batch)
        {
            report.Step(title, start, all.Count);
            var session = new ExportSession();
            foreach (var package in all.Skip(start).Take(Batch))
            {
                if (files.TryLoad<UObject>(package) is not { } asset) continue;
                try { session.Add(asset); }
                catch (NotSupportedException) { /* a blueprint or similar that shares the naming scheme */ }
            }
            if (session.HasQueuedItems) await session.RunAsync(_work, options);
        }
        report.Step(title, all.Count, all.Count);
    }

    /// <summary>Returns the number of animations, or null if the package turned out not to be a readable mesh.</summary>
    private int? Build(Model model, Materials materials, ConcurrentDictionary<string, Gesture> labels)
    {
        var mesh = Exported(model.Mesh, ".glb");
        if (!File.Exists(mesh)) return null;
        try
        {
            var glb = Glb.Load(mesh);
            UseVertexColours(glb);
            materials.Apply(glb, model.Mesh);
            foreach (var (name, file) in ClipFiles(model))
            {
                Clips.Add(glb, name, file);
                labels[name] = Gestures.Describe(name, model.Category == "player");
            }
            var clips = glb.Array("animations").Count;
            glb.Save(Path.Combine(output, model.File));
            return clips;
        }
        catch (Exception e) when (e is not IOException || e is InvalidDataException)
        {
            report.Warn($"{model.Id}: {e.Message}");
            return null;
        }
    }

    // a composite animation exports as several files: <name>_SEQ1, <name>_SEQ2, ...
    private IEnumerable<(string Name, string File)> ClipFiles(Model model) =>
        from clip in model.Clips
        let file = Exported(clip, ".ueanim")
        where Directory.Exists(Path.GetDirectoryName(file))
        from found in Directory.EnumerateFiles(Path.GetDirectoryName(file)!, Path.GetFileNameWithoutExtension(file) + "_SEQ*.ueanim").Append(file)
        where File.Exists(found)
        let name = Path.GetFileNameWithoutExtension(found)
        orderby name
        select (name, found);

    // the exporter keeps Unreal's vertex colours (baked shading) under a private name
    private static void UseVertexColours(Glb glb)
    {
        foreach (var primitive in glb.Array("meshes").SelectMany(m => m!["primitives"]!.AsArray()))
        {
            var attributes = primitive!["attributes"]!.AsObject();
            if (attributes["_UE_COLOR_0"] is not { } colour) continue;
            attributes.Remove("_UE_COLOR_0");
            if (attributes["COLOR_0"] != null) continue;
            attributes["COLOR_0"] = colour;

            // zero alpha means the artist left that vertex unpainted, not that it is black
            var accessor = glb.Array("accessors")[(int)colour]!;
            if ((string?)accessor["type"] != "VEC4") continue;
            if ((int)accessor["componentType"]! == UnsignedByte)
                glb.EditElements((int)colour, 4, c => { if (c[3] == 0) c.Fill(255); });
            else if ((int)accessor["componentType"]! == Float)
                glb.EditElements((int)colour, 16, c => { var v = MemoryMarshal.Cast<byte, float>(c); if (v[3] == 0) v.Fill(1); });
        }
    }
}
