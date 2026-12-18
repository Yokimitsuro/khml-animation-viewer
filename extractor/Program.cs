using System.Text.Json;
using KhmlExtract;

// khml-extract --apk <file> --out <folder> [--game <folder>] [--attached]
//
// The APK only ships the game's base package. The rest was downloaded by the game itself, so
// that data is looked for in --game or, without it, in the folders around the APK. If there is
// none, whatever the APK contains is extracted.
//
// The AES key is read from standard input, never from the command line, where other
// programs could see it. Progress is reported on standard output, one JSON object per line.
// With --attached, closing standard input stops the program.

var report = new Report();
string? Option(string name)
{
    var i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

string? game = Option("--game"), apk = Option("--apk"), output = Option("--out");
if (apk == null || output == null)
{
    Console.Error.WriteLine("usage: khml-extract --apk <file> --out <folder> [--game <folder>]   (AES key on stdin)");
    return 2;
}

// Everything is built in a scratch folder and moved into place only once complete, so a
// cancelled or failed run can never be mistaken for a finished one.
output = Path.GetFullPath(output);
var scratch = output + ".partial";
try
{
    var key = Console.ReadLine() ?? "";
    if (args.Contains("--attached"))
        new Thread(() => { while (Console.ReadLine() != null) { } Environment.Exit(3); }) { IsBackground = true }.Start();
    if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
    Directory.CreateDirectory(scratch);

    var apkFiles = Path.Combine(scratch, "apk");
    int models;
    bool complete;
    using (var files = GameFiles.Open(apk, game, key, apkFiles, report))
    {
        models = await new Extraction(files, scratch, report).Run();
        complete = files.HasDownloadedData;
    }

    Directory.Delete(apkFiles, true);
    if (Directory.Exists(output)) Directory.Delete(output, true);
    Directory.Move(scratch, output);
    report.Done(models, complete);
    return 0;
}
catch (Exception e)
{
    try { if (Directory.Exists(scratch)) Directory.Delete(scratch, true); } catch { /* the original error matters more */ }
    report.Error(e is ExtractException or IOException ? e.Message : $"Unexpected error: {e.Message}");
    if (e is not ExtractException) Console.Error.WriteLine(e);
    return 1;
}

namespace KhmlExtract
{
    /// <summary>A problem the user can act on; its message is shown as is.</summary>
    public sealed class ExtractException(string message) : Exception(message);

    public sealed class Report
    {
        private readonly Lock _gate = new();
        private readonly TextWriter _out = Console.Out;

        // libraries log to the console; keep standard output for progress lines only
        public Report() => Console.SetOut(Console.Error);

        private void Write(object line)
        {
            lock (_gate) { _out.WriteLine(JsonSerializer.Serialize(line)); _out.Flush(); }
        }

        public void Step(string text, int done = 0, int total = 0) => Write(new { step = text, done, total });
        public void Warn(string text) => Write(new { warning = text });
        public void Error(string text) => Write(new { error = text });

        /// <param name="complete">False if only the models inside the APK could be extracted.</param>
        public void Done(int models, bool complete) => Write(new { finished = true, models, complete });
    }
}
