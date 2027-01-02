using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "[costs]: Destroy target artifact.", "[costs]: Exile up to two target creatures an opponent controls.": an activation
/// whose whole effect destroys or exiles chosen battlefield targets (CR 602.2b, 115.1a, 608.2b, 701.8, 701.13a). The
/// targets are chosen before the costs are paid, so a permanent sacrificed to pay may have been one, and the ability then
/// does nothing to it (CR 601.2c, 601.2h, 608.2b). The effect is the one the spell and trigger families give.
/// </summary>
/// <remarks>The frame, what is refused and the citation are <see cref="ActivatedLineFamily"/>'s. The costs are its rows
/// and <see cref="ActivationCostRows.Further"/>, plus fixed plural sacrifices and written tap costs. A newly controlled
/// creature can pay a written tap cost (CR 302.6). A group without targets ("destroy all") is
/// <see cref="SimpleActivationFamily"/>'s, and the line <see cref="DestroyTargetFamily"/> prints stays that family's.</remarks>
public sealed class TargetedRemovalActivationFamily : ActivatedLineFamily
{
    public const string FamilyName = "targeted-removal-activation";

    /// <summary>The partition of "destroy".</summary>
    public const string Destroys = "destroy";

    /// <summary>The partition of "exile".</summary>
    public const string Exiles = "exile";

    public TargetedRemovalActivationFamily() : base(FamilyName, "CR 115.1a", "CR 601.2c", "CR 601.2h", "CR 602.2",
        "CR 602.2b", "CR 602.5b", "CR 602.5d", "CR 608.2b", "CR 109.5", "CR 113.7a", "CR 302.6", "CR 701.8", "CR 701.13a",
        "CR 701.19c", "CR 701.21a", "CR 702.12b", "CR 903.9a") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=348809445",
        Form = ProofForm.Scenarios,
        Partitions = [Destroys, Exiles],
    };

    private protected override bool Candidate(string line) => line.Contains("target ", StringComparison.Ordinal)
        && (line.Contains(": Destroy ", StringComparison.Ordinal) || line.Contains(": Exile ", StringComparison.Ordinal));

    // The frame hands over the sentence with its capital; the effect readers read it as inside a sentence.
    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        grammar.Read<EffectDef>(NodeKind.Effect, phrase with { Text = SliceInfo.Lower(phrase.Text) });

    private protected override bool AcceptsCost(CostDef cost) =>
        base.AcceptsCost(cost) || ActivationCostRows.Accepts(ActivationCostRows.Further, cost)
        || SimpleActivationFamily.PaysTokenBatchX(cost)
        || cost is CostDef.TapPermanents { ChoosesX: false } or CostDef.Sacrifice { Count: > 1, Group: null };

    private protected override bool Accepts(ActivatedAbilityDef frame) =>
        frame is { Targets.Count: 1, Effect: EffectDef.Destroy { Who: Affected.Target } or EffectDef.Exile { Who: Affected.Target } }
        && (frame.Targets[0].CountIsX || frame.Targets[0].Filter.ReadsAnnouncedX)
            == frame.Costs.Any(SimpleActivationFamily.PaysTokenBatchX);

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) =>
        frame.Effect is EffectDef.Destroy ? Destroys : Exiles;

    // "{1}, Sacrifice this creature: Destroy target artifact or enchantment." stays that family's.
    private protected override IReadOnlyList<IAbilitySourceWriter> Earlier => [new DestroyTargetFamily()];
}
