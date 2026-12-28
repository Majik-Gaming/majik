using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>Read a whole standing gain replacement (CR 119.10, 207.2c, 614.1a).</summary>
public sealed partial class LifeGainReplacementFamily : WholeLineFamily, IAbilitySourceWriter
{
    public const string FamilyName = "life-gain-replacement";

    public LifeGainReplacementFamily() : base(FamilyName, "CR 119.10", "CR 614.5", "CR 614.6", "CR 616.1") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=359237637" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [" would gain life", " life", " instead."];

    [GeneratedRegex(@"^(?:(?<word>[A-Z][A-Za-z' ]*) — )?If you would gain life(?: while you have (?<limit>[1-9][0-9]*) or less life)?, you gain twice that much life instead\.\z", RegexOptions.CultureInvariant)]
    private static partial Regex Multiply();

    [GeneratedRegex(@"^If you would gain life, you gain that much life plus (?<bonus>[1-9][0-9]*) instead\.\z", RegexOptions.CultureInvariant)]
    private static partial Regex Add();

    [GeneratedRegex(@"^(?:(?<word>[A-Z][A-Za-z' ]*) — )?If an opponent would gain life, that player loses that much life instead\.\z", RegexOptions.CultureInvariant)]
    private static partial Regex Lose();

    private const string None = "If a player would gain life, that player gains no life instead.";

    protected override LineReading? ReadPrintedLine(PrintedLine printed, CardEntity card, string text)
    {
        return LineText.IsA(card, "Instant") || LineText.IsA(card, "Sorcery") ? null : ReadReplacement(text);
    }

    // CR 717.3: the ability above the first level bar is an ordinary ability.
    internal static LifeGainReplacementDef? ReadClassTop(PrintedLine line) =>
        line.Section is { Kind: SectionKind.ClassLevel, Label: "1" } && ReadReplacement(line.Text) is { } reading
            ? Frame(reading) : null;

    private static LineReading? ReadReplacement(string text)
    {
        if (text == None) return new(FamilyName, "none");
        if (Multiply().Match(text) is { Success: true } times)
        {
            var limit = times.Groups["limit"];
            return !limit.Success || Number(limit.Value) is not null
                ? new(FamilyName, limit.Success ? "double;" + limit.Value : "double", Rest: Word(times)) : null;
        }
        if (Add().Match(text) is { Success: true } plus && Number(plus.Groups["bonus"].Value) is { } bonus)
            return new(FamilyName, $"add;{DefinitionLiterals.Number(bonus)}");
        return Lose().Match(text) is { Success: true } loss ? new(FamilyName, "lose", Rest: Word(loss)) : null;
    }

    private static string? Word(Match match) => match.Groups["word"] is { Success: true } word ? word.Value : null;
    private static int? Number(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;

    protected override string? PrintLine(LineReading reading) => Frame(reading) is { } frame ? Print(frame) : null;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        Frame(reading) is { } frame ? Seq.Of<AbilityDef>(frame) : null;

    private static LifeGainReplacementDef? Frame(LineReading reading) => reading.Parameters.Split(';') switch
    {
        ["double"] => new(TriggerPlayer.You, LifeGainChange.Multiply, 2, AbilityWord: reading.Rest),
        ["double", var limit] when Number(limit) is { } n => new(TriggerPlayer.You, LifeGainChange.Multiply, 2, n, reading.Rest),
        ["add", var bonus] when Number(bonus) is { } n && reading.Rest is null => new(TriggerPlayer.You, LifeGainChange.Add, n),
        ["none"] when reading.Rest is null => new(TriggerPlayer.APlayer, LifeGainChange.GainNone),
        ["lose"] => new(TriggerPlayer.AnOpponent, LifeGainChange.LoseInstead, AbilityWord: reading.Rest),
        _ => null,
    };

    private static string? Print(LifeGainReplacementDef frame)
    {
        var word = frame.AbilityWord is null ? "" : frame.AbilityWord + " — ";
        var whileLife = frame.WhileLifeAtMost is { } life ? $" while you have {DefinitionLiterals.Number(life)} or less life" : "";
        return frame switch
        {
            { Whose: TriggerPlayer.You, Change: LifeGainChange.Multiply, Number: 2 } =>
                $"{word}If you would gain life{whileLife}, you gain twice that much life instead.",
            { Whose: TriggerPlayer.You, Change: LifeGainChange.Add, Number: > 0, WhileLifeAtMost: null, AbilityWord: null } =>
                $"If you would gain life, you gain that much life plus {DefinitionLiterals.Number(frame.Number)} instead.",
            { Whose: TriggerPlayer.APlayer, Change: LifeGainChange.GainNone, Number: 0, WhileLifeAtMost: null, AbilityWord: null } => None,
            { Whose: TriggerPlayer.AnOpponent, Change: LifeGainChange.LoseInstead, Number: 0, WhileLifeAtMost: null } =>
                word + "If an opponent would gain life, that player loses that much life instead.",
            _ => null,
        };
    }

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not LifeGainReplacementDef frame || Print(frame) is null) return null;
        var writer = new DefinitionSourceWriter(cardName);
        return new AbilitySourceCall($"WithAbility({frame.SourceIn(writer)})", [.. writer.Namespaces]);
    }

    string? IAbilitySourceWriter.TryPrintAbility(AbilityDef ability) => ability is LifeGainReplacementDef frame ? Print(frame) : null;
}
