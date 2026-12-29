using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"~ gets +1/+1 until end of turn", "Target creature gets -X/-X until end of turn", "Creatures you control get +1/+0
/// until end of turn": the affected creatures get the power and toughness the two numbers give, each fixed once as the
/// instruction resolves and ending in cleanup (CR 608.2h, 613.4c, 514.2).</summary>
public sealed class PumpEffectFamily : INodeFamily<EffectDef.ModifyPt>
{
    private static readonly System.Text.RegularExpressions.Regex Printed = EffectPhrases.Compile(
        $@"^(?<s>[^.]+?) (?<v>gets?) (?<p>{EffectPhrases.Pt})/(?<t>{EffectPhrases.Pt}) (?<d>{EffectPhrases.DurationWords})$");

    public string Id => "effect.pump";

    public NodeKind Kind => NodeKind.Effect;

    public Type NodeType => typeof(EffectDef.ModifyPt);

    public FamilyInfo Info { get; } = new()
    {
        Rules = ["CR 608.2h", "CR 613.4c", "CR 514.2", "CR 611.2c"],
        Item = SliceInfo.Item,
        Form = ProofForm.Scenarios,
        Exclusions = [new ScenarioExclusion(Scenario.Replacement, "CR 613.4c, 614.1: a power and toughness change is a continuous effect (CR 611.1), not an event; no replacement effect modifies it")],
    };

    public EffectDef.ModifyPt? Read(Phrase phrase, IGrammar grammar) => ReadParts(phrase, grammar, sweep: false);

    internal static EffectDef.ModifyPt? ReadSweep(Phrase phrase, IGrammar grammar) => ReadParts(phrase, grammar, sweep: true);

    private static EffectDef.ModifyPt? ReadParts(Phrase phrase, IGrammar grammar, bool sweep)
    {
        if (Printed.Match(phrase.Text) is not { Success: true } m) return null;
        var subject = m.Groups["s"].Value;
        var who = sweep ? AffectedGroupFamily.ReadSweepGroup(SliceInfo.Lower(subject), phrase.Card)
            : EffectPhrases.Subject(grammar, phrase, subject);
        if (who is null || sweep && who is Affected.Each { ManaValue: not null }) return null;
        if (!EffectPhrases.Agrees(who, m.Groups["v"].Value, "get")) return null;
        return EffectPhrases.Duration(grammar, phrase, m.Groups["d"].Value) is { } duration
            ? EffectPhrases.Pump(grammar, phrase, who, m.Groups["p"].Value, m.Groups["t"].Value, duration)
            : null;
    }

    public string Render(EffectDef.ModifyPt node, IRenderer renderer) =>
        Print(node, renderer, renderer.Render(NodeKind.Filter, node.Who));

    internal static string Print(EffectDef.ModifyPt node, IRenderer renderer, string subject) =>
        $"{subject} {EffectPhrases.Verb(node.Who, "get")} " +
        $"{EffectPhrases.Pair(renderer, node.Power, node.Toughness)} {renderer.Render(NodeKind.Duration, node.Duration)}";
}
