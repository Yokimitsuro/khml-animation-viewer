using System.Text.RegularExpressions;

namespace KhmlExtract;

/// <param name="Type">Which part of the body the clip moves.</param>
/// <param name="Source">"name" if the label comes from the file name, "inferred(...)" if it is a guess, "cutscene" or "none".</param>
public sealed record Gesture(string Type, string Label, string Source);

/// <summary>Best available label for a clip. Few clips have a real name; most are only numbered.</summary>
public static partial class Gestures
{
    [GeneratedRegex(@"^A_(cn\d+|[a-z]{1,2}\d+|pf|pm)_?(.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex ClipName();

    [GeneratedRegex(@"_c(\d+)")]
    private static partial Regex Shot();

    [GeneratedRegex(@"\d{4}")]
    private static partial Regex ActionNumber();

    // most specific first
    private static readonly (string Token, string Label)[] Names =
    [
        ("WalkRunAngry", "Walk/Run (angry)"), ("WalkRun", "Walk / Run"), ("StartJump", "Jump start"), ("Jump", "Jump"),
        ("Move", "Move"), ("Parry", "Parry"), ("TripleShoot", "Triple shot"), ("ChargeShoot", "Charged shot"), ("Shoot", "Shoot"),
        ("DarkBallHomming", "Homing dark ball"), ("DarkBallRain", "Dark ball rain"), ("DarkPunch", "Dark punch"),
        ("WarpPunch", "Warp punch"), ("Warp", "Warp"), ("AirBlowFront", "Air blow (front)"), ("BlowEnd", "Blow end"),
        ("Stagger", "Stagger"), ("Charge", "Charge"), ("StartAnim", "Start"),
    ];

    // guesses from numbers that characters share; always reported as inferred
    private static readonly Dictionary<string, string> Numbers = new()
    {
        ["0010"] = "Idle / wait", ["0011"] = "Idle (var)", ["0020"] = "Idle (var)", ["0030"] = "Turn", ["0040"] = "Walk",
        ["0050"] = "Run / move", ["0060"] = "Brake / stop", ["0070"] = "Damage / hit", ["0071"] = "Damage", ["0072"] = "Damage",
        ["0080"] = "Stagger", ["0150"] = "Jump", ["0160"] = "Fall", ["0170"] = "Land", ["0250"] = "Special",
        ["0290"] = "Defeat / death", ["0291"] = "Defeat", ["0292"] = "Defeat", ["0293"] = "Defeat", ["0320"] = "Reaction",
        ["0500"] = "Appear / spawn", ["0501"] = "Appear", ["0502"] = "Appear",
        ["0660"] = "Special state", ["0661"] = "Special state", ["0662"] = "Special state", ["0663"] = "Special state",
    };

    public static Gesture Describe(string clip, bool player)
    {
        var match = ClipName().Match(clip);
        var (owner, rest) = match.Success ? (match.Groups[1].Value, match.Groups[2].Value) : ("", clip);

        foreach (var (token, label) in Names)
            if (rest.Contains(token, StringComparison.OrdinalIgnoreCase)) return new Gesture("body", label, "name");
        if (owner.StartsWith("bt") && Shot().Match(rest) is { Success: true } shot)
            return new Gesture("body", $"Cutscene shot {int.Parse(shot.Groups[1].Value)}", "cutscene");
        if (ActionNumber().Match(rest) is not { Success: true, Value: var number })
            return new Gesture("body", "(unnamed)", "none");
        if (player && number[0] == '1') return new Gesture("body", $"Combat action (ID {number})", "inferred(ID player)");
        if (Numbers.TryGetValue(number, out var known)) return new Gesture("body", known, "inferred(ID)");
        return int.Parse(number) switch
        {
            >= 200 and <= 289 => new Gesture("body", "Attack", "inferred(ID 02xx=attack)"),
            >= 1000 and <= 1999 => new Gesture("body", "Body action", "inferred(ID)"),
            _ => new Gesture("body", $"Action (ID {number})", "inferred(ID)"),
        };
    }
}
