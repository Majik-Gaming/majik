using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>One chosen permanent paid as a sacrifice, with the object that payment created named by "that card".</summary>
public sealed class ReturnCostCardActivationFamily : ActivatedLineFamily
{
    public const string FamilyName = "return-cost-card-activation";
    private const string Instruction = "Return that card to the battlefield under its owner's control at the beginning of the next end step";
    private static readonly EffectDef.ReturnCostCard Return = new(ReturnTime.NextEndStep, ReturnedUnder.Owner);

    public ReturnCostCardActivationFamily()
        : base(FamilyName, "CR 400.7j", "CR 602.2b", "CR 603.7", "CR 701.21a", "CR 707.10")
        => Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348708826",
            Form = ProofForm.Scenarios,
        };

    protected override IReadOnlyList<string> RequiredWords { get; } = [": " + Instruction];

    private protected override bool Candidate(string line) => line.Contains(": " + Instruction, StringComparison.Ordinal);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        phrase.Text == Instruction ? Return : null;

    private protected override string? PrintInstruction(EffectDef effect, IRenderer renderer) =>
        effect == Return ? Instruction : null;

    private protected override bool AcceptsEffect(EffectDef effect) => effect is EffectDef.ReturnCostCard;

    private protected override bool AcceptsCost(CostDef cost) =>
        base.AcceptsCost(cost) || ActivationCostRows.AnotherNontokenCreature.Accepts(cost);

    private protected override bool Accepts(ActivatedAbilityDef frame) => frame.Targets.Count == 0
        && frame.Timing == TimingDef.AnyTime && frame.Effect == Return
        && frame.Costs is [CostDef.Mana, CostDef.Sacrifice sacrifice]
        && ActivationCostRows.AnotherNontokenCreature.Accepts(sacrifice);

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "next-end-step";
}
