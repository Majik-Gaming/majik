using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Pay the activation's costs and resolve its ordered instructions, checking the later condition (CR 602.2b, 608.2c).</summary>
public sealed class ActivatedConditionalStepsFamily : ActivatedLineFamily
{
    public const string FamilyName = "activated-conditional-steps";

    public ActivatedConditionalStepsFamily() : base(FamilyName, "CR 602.2b", "CR 608.2c", "CR 608.2h") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352462426" };

    protected override IReadOnlyList<string> RequiredWords { get; } = [": Draw ", ", "];

    private protected override bool Candidate(string line) => line.Contains(": Draw ", StringComparison.Ordinal)
        && (line.Contains(". If ", StringComparison.Ordinal) || line.Contains(". Then if ", StringComparison.Ordinal));

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        OrderedSteps.Read(phrase with { Text = SliceInfo.Lower(phrase.Text) }, grammar);

    private protected override bool CouldWriteFrame(ActivatedAbilityDef frame) => frame.Effect is EffectDef.Instructions
    {
        Steps: [EffectDef.Draw { Count: QuantityDef.Fixed }, EffectDef.Conditional
            { Condition: ConditionDef.YouControl, Then: EffectDef.GainLife { Amount: QuantityDef.Fixed } }],
    };

    private protected override bool Accepts(ActivatedAbilityDef frame) => CouldWriteFrame(frame)
        && frame is { Targets.Count: 0, Costs: [CostDef.Mana, CostDef.SacrificeSelf] } && frame.Timing == TimingDef.AnyTime;

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "draw-then-life";
}
