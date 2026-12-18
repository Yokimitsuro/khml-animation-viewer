using System.IO.Compression;
using System.Text.RegularExpressions;
using CUE4Parse.Encryption.Aes;
using CUE4Parse.FileProvider;
using CUE4Parse.MappingsProvider.Usmap;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Objects.Core.Misc;
using CUE4Parse.UE4.Versions;

namespace KhmlExtract;

/// <summary>The game's packages: the base pak inside the APK plus, if available, the downloaded ones.</summary>
public sealed class GameFiles : IDisposable
{
    private const string Content = "FungorGame/Content/";
    private readonly DefaultFileProvider _provider;
    private readonly Dictionary<string, List<string>> _byName;

    /// <summary>Package paths below Content, without extension, sorted.</summary>
    public IReadOnlyList<string> Packages { get; }

    private GameFiles(DefaultFileProvider provider)
    {
        _provider = provider;
        Packages = provider.Files.Keys
            .Where(k => k.StartsWith(Content, StringComparison.OrdinalIgnoreCase) && k.EndsWith(".uasset"))
            .Select(k => k[Content.Length..^".uasset".Length])
            .Order(StringComparer.Ordinal).ToList();
        _byName = Packages.GroupBy(p => p[(p.LastIndexOf('/') + 1)..], StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>False if only the APK's base package is available.</summary>
    public bool HasDownloadedData { get; private init; }

    public static GameFiles Open(string apk, string? gameFolder, string key, string work, Report report)
    {
        key = Regex.Replace(key, @"\s+", "");
        if (key.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) key = key[2..];
        if (!Regex.IsMatch(key, "^[0-9a-fA-F]{64}$")) throw new ExtractException("The AES key must be 64 hex characters.");
        if (!File.Exists(apk)) throw new ExtractException("The APK no longer exists at that location.");

        report.Step("Reading the APK");
        Directory.CreateDirectory(work);
        UnpackBasePak(apk, work);

        report.Step("Looking for the game's downloaded data");
        var downloaded = FindPaks(gameFolder ?? Path.GetDirectoryName(Path.GetFullPath(apk))!);
        if (gameFolder != null && downloaded.Count == 0)
            throw new ExtractException("That folder has no game data. Pick the one that contains the pakchunk folders.");

        report.Step("Opening the game files");
        var provider = new DefaultFileProvider(new DirectoryInfo(work), SearchOption.TopDirectoryOnly,
            new VersionContainer(EGame.GAME_UE5_3), StringComparer.OrdinalIgnoreCase);
        provider.Initialize();
        foreach (var pak in downloaded) provider.RegisterVfs(pak);
        if (provider.SubmitKey(new FGuid(), new FAesKey("0x" + key)) == 0)
            throw new ExtractException("The AES key does not open these files.");

        // assets are saved without property names; the mappings describe the stock Unreal 5.3 classes
        using var mappings = typeof(GameFiles).Assembly.GetManifestResourceStream("engine.usmap")!;
        using var bytes = new MemoryStream();
        mappings.CopyTo(bytes);
        provider.MappingsContainer = new EmbeddedMappings(bytes.ToArray());

        return new GameFiles(provider) { HasDownloadedData = downloaded.Count > 0 };
    }

    /// <summary>The game's downloaded paks below a folder, one per name even if there are several copies.</summary>
    private static List<FileInfo> FindPaks(string folder)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 6, IgnoreInaccessible = true };
        return new DirectoryInfo(folder).EnumerateFiles("pakchunk*-Android*.pak", options)
            .Where(f => !f.Name.StartsWith("pakchunk0-"))   // comes from the APK
            .GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .Select(copies => copies.MaxBy(f => f.Length)!).ToList();
    }

    /// <summary>APK (or an XAPK containing it) -> assets/main.obb.png -> pakchunk0.</summary>
    private static void UnpackBasePak(string apk, string work)
    {
        var temp = new List<string>();
        try
        {
            ZipArchive Nested(ZipArchiveEntry entry)
            {
                var file = Path.Combine(work, $"nested{temp.Count}.zip");
                temp.Add(file);
                entry.ExtractToFile(file, true);
                return ZipFile.OpenRead(file);
            }

            bool TakePaks(ZipArchive archive)
            {
                if (archive.GetEntry("assets/main.obb.png") is not { } entry) return false;
                using var obb = Nested(entry);
                var paks = obb.Entries.Where(e => e.FullName.StartsWith("FungorGame/Content/Paks/")).ToList();
                foreach (var pak in paks) pak.ExtractToFile(Path.Combine(work, pak.Name), true);
                return paks.Count > 0;
            }

            using var outer = ZipFile.OpenRead(apk);
            if (TakePaks(outer)) return;
            foreach (var inner in outer.Entries.Where(e => e.Name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase)))
            {
                using var archive = Nested(inner);
                if (TakePaks(archive)) return;
            }
            throw new ExtractException("That APK is not Kingdom Hearts: Missing Link, or it is only a split part of it. Pick the base APK.");
        }
        catch (InvalidDataException)
        {
            throw new ExtractException("That file is not a valid APK.");
        }
        finally
        {
            foreach (var file in temp) File.Delete(file);
        }
    }

    public T? TryLoad<T>(string package) where T : UObject
    {
        try { return _provider.LoadPackageObject(Content + package) as T; }
        catch { return null; }
    }

    /// <summary>The package with this name; if several share it, the one closest to <paramref name="near"/>.</summary>
    public string? Find(string name, string near)
    {
        if (!_byName.TryGetValue(name, out var all)) return null;
        return all.MaxBy(p => p.Zip(near).TakeWhile(c => c.First == c.Second).Count());
    }

    public void Dispose() => _provider.Dispose();

    private sealed class EmbeddedMappings : UsmapTypeMappingsProvider
    {
        private readonly byte[] _bytes;
        public EmbeddedMappings(byte[] bytes) { _bytes = bytes; Load(bytes); }
        public override void Reload() => Load(_bytes);
    }
}
