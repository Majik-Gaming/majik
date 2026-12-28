using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 602.2b, 701.10e. An activated counter doubling uses the same recipient and counter words as a spell
/// or trigger, after paying the printed activation costs.</summary>
public sealed class DoubleCountersActivationFamily : ActivatedLineFamily
{
    public DoubleCountersActivationFamily() : base(FamilyName, "CR 602.2b", "CR 701.10e", "CR 608.2b", "CR 608.2c")
        => Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348938601" };

    public const string FamilyName = "double-counters-activation";
    protected override IReadOnlyList<string> RequiredWords { get; } = [": ", " counter"];

    private protected override bool Candidate(string line) =>
        line.Contains(DoubleCountersEffectFamily.Prefix, StringComparison.OrdinalIgnoreCase);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar)
    {
        var words = phrase with { Text = SliceInfo.Lower(phrase.Text) };
        return (EffectDef?)grammar.Read<EffectDef.DoubleCounters>(NodeKind.Effect, words)
            ?? DoubleCountersEffectFamily.ReadAfterPlacement(words, grammar)
            ?? OrderedSteps.Read(words, grammar);
    }

    private protected override bool AcceptsEffect(EffectDef effect) => effect is EffectDef.DoubleCounters
        || effect is EffectDef.Instructions instructions && instructions.Steps.Any(step => step is EffectDef.DoubleCounters);

    private protected override bool Accepts(ActivatedAbilityDef frame)
    {
        // An activation has no event, so no permanent of one.
        if (frame.Effect is EffectDef.DoubleCounters effect)
            return effect.Who is not Affected.TriggeringPermanent && DoubleCountersEffectFamily.Takes(effect, frame.Targets);
        return AcceptsEffect(frame.Effect) && frame.Targets.All(DoubleCountersEffectFamily.IsPermanentTarget);
    }

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "double-counters";
}
