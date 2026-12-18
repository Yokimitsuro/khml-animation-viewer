using System.Text.RegularExpressions;

namespace KhmlExtract;

public sealed record Model(string Category, string Id, string Name, string Mesh, IReadOnlyList<string> Clips)
{
    public string File => $"anims/{Category}_{(Category == "player" ? "pm" : Id)}.glb";
}

/// <summary>Decides which packages are models and which animations belong to them.</summary>
public static partial class Catalog
{
    // helper assets that live next to the meshes and animations
    [GeneratedRegex("_Skeleton$|Physics|^ABP|_ABP|^MI_|^M_|^T_|^BS_|_rtgt|^BP_|Montage|BlendSpace|_kdi$|_bnm$|_skt$|AnimSet|^DT_|^DA_|curve|skelton|skeleton_preview|dummy", RegexOptions.IgnoreCase)]
    private static partial Regex Helper();

    [GeneratedRegex("^A_p[mf]_b_")]
    private static partial Regex PlayerBodyClip();

    private static readonly Dictionary<string, string> KnownNames = new()
    {
        ["e0012"] = "Darkside (boss)", ["cn9002"] = "Remus", ["n9002"] = "Remus (npc)", ["n9004"] = "NPC (twin-tails)",
    };

    private static readonly (string Folder, string Label)[] Characters =
        [("enemy", "Enemy"), ("custom_npc", "Custom NPC"), ("npc", "NPC"), ("wep", "Weapon")];

    private static readonly (string Folder, string Category)[] PlayerParts =
        [("outfit", "outfit"), ("hair", "hair"), ("face", "face"), ("AvatarParts", "accessory")];

    public static List<Model> Build(IReadOnlyList<string> packages)
    {
        var known = packages.ToHashSet();
        var clips = packages.Where(p => Base(p).StartsWith("A_") && !Helper().IsMatch(Base(p))).ToList();
        var models = new List<Model>
        {
            // the complete default body, with its own clips and the player's shots in the opening cutscene
            new("player", "pc", "pc — Player (body)", "Character/pc/outfit/common/skin/pm_skeleton_preview",
                clips.Where(p => (p.StartsWith("Character/pc/anm/") && PlayerBodyClip().IsMatch(Base(p)))
                    || (p.StartsWith("Cutscene/bt/Chapter_0010/0010_bt_01_010/Anim/") && p.EndsWith("_pm_b")
                        && !p.Contains("/Temporary/"))).ToList()),
        };

        foreach (var (folder, label) in Characters)
        {
            var root = $"Character/{folder}/";
            foreach (var id in packages.Where(p => p.StartsWith(root)).Select(p => p[root.Length..].Split('/')[0]).Distinct())
            {
                if (id is "common" or "anm") continue;
                var own = clips.Where(p => p.StartsWith(root) && p.Contains($"/{id}/")).ToList();
                var mesh = FindMesh(known, $"{root}{id}/", id);
                // story characters are assembled by blueprints but share the NPC's mesh (cn9002 -> n9002)
                if (folder == "custom_npc")
                    mesh = own.Count > 0 ? FindMesh(known, $"Character/npc/{id[1..]}/", id[1..]) : null;
                if (mesh != null)
                    models.Add(new Model(folder, id, $"{id} — {KnownNames.GetValueOrDefault(id, label)}", mesh, own));
            }
        }

        foreach (var (folder, category) in PlayerParts)
            models.AddRange(packages
                .Where(p => p.StartsWith($"Character/pc/{folder}/") && !Helper().IsMatch(Base(p)) && !Base(p).StartsWith("A_"))
                .Select(p => new Model(category, Base(p), Base(p), p, [])));
        return models;
    }

    private static string Base(string package) => package[(package.LastIndexOf('/') + 1)..];

    // <id>_00 for enemies and weapons, plain <id> for people
    private static string? FindMesh(HashSet<string> packages, string folder, string id) =>
        new[] { $"{folder}{id}_00", $"{folder}{id}" }.FirstOrDefault(packages.Contains);
}
