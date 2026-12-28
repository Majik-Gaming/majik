using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 602.2b, 701.10e. An activated counter doubling uses the same recipient and counter words as a spell
/// or trigger, after paying the printed activation costs.</summary>
public sealed class DoubleCountersActivationFamily() : ActivatedLineFamily(FamilyName, "CR 602.2b", "CR 701.10e", "CR 608.2b")
{
    public const string FamilyName = "double-counters-activation";
    private const string Marker = ": Double the number of ";

    protected override IReadOnlyList<string> RequiredWords { get; } = [Marker, " counter"];

    private protected override bool Candidate(string line) => line.Contains(Marker, StringComparison.Ordinal);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        grammar.Read<EffectDef.DoubleCounters>(NodeKind.Effect, phrase with { Text = SliceInfo.Lower(phrase.Text) });

    private protected override bool AcceptsEffect(EffectDef effect) => effect is EffectDef.DoubleCounters;

    private protected override bool Accepts(ActivatedAbilityDef frame) =>
        frame.Effect is EffectDef.DoubleCounters { Who: not Affected.TriggeringPermanent } effect
        && DoubleCountersEffectFamily.Takes(effect, frame.Targets);

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "double-counters";
}
