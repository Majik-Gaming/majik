using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>An activated line whose later instruction has a condition of its own, "Draw a card. If you control an Angel, you gain 5
/// life" (CR 602.2b, 608.2c). Every cost of the shared rows and every step <see cref="OrderedSteps"/> joins is read; a target of a
/// later step is refused there. Lines with "instead" are other instructions.</summary>
public sealed class ActivatedConditionalStepsFamily : ActivatedLineFamily
{
    public const string FamilyName = "activated-conditional-steps";

    public ActivatedConditionalStepsFamily() : base(FamilyName, "CR 602.2b", "CR 608.2c", "CR 608.2h") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352462426" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [": ", ", ", "."];

    private protected override bool Candidate(string line) => line.Contains(". If ", StringComparison.Ordinal)
        || line.Contains(". Then if ", StringComparison.Ordinal);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        OrderedSteps.Read(phrase with { Text = SliceInfo.Lower(phrase.Text) }, grammar, static step =>
            OrderedSteps.Independent(step) || step is EffectDef.PutCounters
            { Who: Affected.Each { Filter: ZoneSelector { Filter.ReadsEntryHistory: true } } });

    private protected override bool CouldWriteFrame(ActivatedAbilityDef frame) => frame.Effect is EffectDef.Instructions joined
        && (joined.Steps.Any(static step => step is EffectDef.PutCounters)
            ? joined.Steps is [EffectDef.PutCounters put, EffectDef.Conditional
                { Condition: ConditionDef.CountersPutThisWay counters, Then: EffectDef.Draw { Count: QuantityDef.Fixed } }]
                && counters.Follows(put)
            : joined.Steps.Any(static step => step is EffectDef.Conditional));

    private protected override bool Accepts(ActivatedAbilityDef frame) => CouldWriteFrame(frame);

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "then-if";
}
