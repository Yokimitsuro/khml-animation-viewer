using System.Numerics;
using System.Text.Json.Nodes;
using CUE4Parse.UE4.Assets.Exports.Material;
using CUE4Parse.UE4.Assets.Exports.Texture;

namespace KhmlExtract;

/// <summary>
/// Reproduces in glTF what the game's character materials do. They tint a near-neutral diffuse
/// texture at runtime: three colours picked per pixel by a mask texture (clothes), or one colour
/// for the whole surface (skin, hair). glTF has no equivalent, so the result is baked in.
/// </summary>
public sealed class Materials(GameFiles files)
{
    private sealed record Tint(Dictionary<char, Vector3> Masked, Vector3? Whole, string? Mask)
    {
        public bool Any => Masked.Count > 0 || Whole != null;
        public Vector3 Channel(char c) => Masked.GetValueOrDefault(c, Vector3.One);
    }

    public void Apply(Glb glb, string meshPackage)
    {
        foreach (var node in glb.Array("materials"))
        {
            var material = node!.AsObject();
            if (files.Find((string?)material["name"] ?? "", meshPackage) is not { } package) continue;
            var tint = ReadTint(package);
            if (material["pbrMetallicRoughness"] is not JsonObject pbr) material["pbrMetallicRoughness"] = pbr = [];

            if (pbr["baseColorTexture"] is JsonObject slot)
            {
                var texture = glb.Array("textures")[(int)slot["index"]!]!;
                if (Bake(glb, (int)texture["source"]!, package, tint) is { } baked)
                {
                    // a copy, because another material may use the same texture with other colours
                    var copy = texture.DeepClone();
                    copy["source"] = baked;
                    glb.Array("textures").Add(copy);
                    slot["index"] = glb.Array("textures").Count - 1;
                }
            }
            else
            {
                // e.g. teeth: the texture belongs to the parent material, the instance only colours it
                if (InheritedDiffuse(package) is var (name, png))
                    pbr["baseColorTexture"] = new JsonObject { ["index"] = glb.AddTexture(glb.AddImage(name, png)) };
                Vector3? flat = tint.Masked.Count > 0 ? Average(tint.Masked.Values) : null;
                if ((tint.Whole ?? flat) is { } colour)
                    pbr["baseColorFactor"] = new JsonArray(Clamp(colour.X), Clamp(colour.Y), Clamp(colour.Z), 1f);
            }

            material.Remove("alphaMode");
            material.Remove("alphaCutoff");
            if (!CutsByDiffuseAlpha(package)) continue;
            material["alphaMode"] = "MASK";
            material["alphaCutoff"] = 0.3333f;   // the project's OpacityMaskClipValue
            material["doubleSided"] = true;
        }
    }

    private static Vector3 Average(IReadOnlyCollection<Vector3> colours) => colours.Aggregate(Vector3.Zero, (a, b) => a + b) / colours.Count;
    private static float Clamp(float v) => Math.Clamp(v, 0, 1);

    private Tint ReadTint(string package)
    {
        // some instances are stubs whose values live in a sibling with or without the "_h" suffix
        foreach (var candidate in new[] { package, package + "_h", package.EndsWith("_h") ? package[..^2] : package })
        {
            if (files.TryLoad<UMaterialInstanceConstant>(candidate) is not { } material) continue;
            var masked = new Dictionary<char, Vector3>();
            var hair = new List<Vector3>();
            Vector3? whole = null;
            foreach (var p in material.VectorParameterValues)
            {
                if (p.ParameterValue is not { } c) continue;
                var colour = new Vector3(c.R, c.G, c.B);
                switch (p.Name)
                {
                    case "Color_Rch" or "Color_Gch" or "Color_Bch": masked[p.Name[6]] = colour; break;
                    case "Diffuse_Hue": whole = colour; break;
                    case "HairColor1" or "HairColor2": hair.Add(colour); break;
                }
            }
            var mask = material.TextureParameterValues.FirstOrDefault(t => t.Name == "ColorMaskTexture")?.ParameterValue?.Name;
            var tint = new Tint(masked, whole ?? (hair.Count > 0 ? Average(hair) : null), mask);
            if (tint.Any) return tint;
        }
        return new Tint([], null, null);
    }

    /// <summary>
    /// Texture alpha is only opacity when the material is masked and its DiffuseAlpha switch is on
    /// (Keyblade chains). Elsewhere it stores other data, such as which texels are glowing eyes.
    /// </summary>
    private bool CutsByDiffuseAlpha(string package)
    {
        EBlendMode? mode = null;
        bool? diffuseAlpha = null;
        var current = files.TryLoad<UMaterialInterface>(package);
        for (var depth = 0; current != null && depth < 8; depth++)
        {
            if (current is UMaterialInstance instance)
            {
                // unlike its name suggests, the override flag is not cooked; a non-default value means overridden
                if (instance.BasePropertyOverrides is { BlendMode: not EBlendMode.BLEND_Opaque } overrides) mode ??= overrides.BlendMode;
                diffuseAlpha ??= instance.StaticParameters?.StaticSwitchParameters?.FirstOrDefault(s => s.Name == "DiffuseAlpha")?.Value;
                current = instance.Parent?.Load() as UMaterialInterface;
            }
            else
            {
                mode ??= (current as UMaterial)?.BlendMode;
                current = null;
            }
        }
        return mode == EBlendMode.BLEND_Masked && diffuseAlpha == true;
    }

    private int? Bake(Glb glb, int image, string package, Tint tint)
    {
        if (!tint.Any) return null;
        var source = glb.Array("images")[image]!;
        var name = (string?)source["name"] ?? "";
        Pixels? mask = null;
        if (tint.Masked.Count > 0)
        {
            // clothes name their textures T_<x>_D (diffuse) and T_<x>_A (tint mask)
            var maskName = tint.Mask ?? (name.EndsWith("_D") ? name[..^1] + "A" : "");
            if (files.Find(maskName, package) is { } path && files.TryLoad<UTexture2D>(path) is { } texture) mask = Pixels.From(texture);
        }
        if (mask == null && tint.Whole == null) return null;

        var pixels = Pixels.FromPng(glb.View((int)source["bufferView"]!));
        if (mask != null) pixels.Tint(mask, tint.Channel('R'), tint.Channel('G'), tint.Channel('B'));
        else pixels.Tint(tint.Whole!.Value);
        return glb.AddImage(name, pixels.ToPng());
    }

    /// <summary>The T_[x]_D next to the material whose [x] is the longest prefix of the material's own name.</summary>
    private (string Name, byte[] Png)? InheritedDiffuse(string package)
    {
        var slash = package.LastIndexOf('/') + 1;
        if (!package[slash..].StartsWith("MI_")) return null;
        var own = package[(slash + 3)..];
        var best = files.Packages
            .Where(p => p.StartsWith(package[..slash] + "T_") && p.EndsWith("_D") && p.LastIndexOf('/') == slash - 1
                        && own.StartsWith(p[(slash + 2)..^2]))
            .MaxBy(p => p.Length);
        if (best == null || files.TryLoad<UTexture2D>(best) is not { } texture || Pixels.From(texture) is not { } pixels) return null;
        return (best[slash..], pixels.ToPng());
    }
}
