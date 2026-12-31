using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 602.2b, 608.2b, 701.3. A paid activation moves its source attachment to its one announced target.</summary>
public sealed class ActivatedAttachSourceFamily : ActivatedLineFamily
{
    internal const string FamilyName = "activated-attach-source";

    public ActivatedAttachSourceFamily() : base(FamilyName, "CR 602.2b", "CR 608.2b", "CR 701.3") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=363254797",
            Form = ProofForm.PerCardGames,
        };

    protected override IReadOnlyList<string> RequiredWords { get; } = [": Attach ", " to "];

    private protected override bool Candidate(string line) => line.Contains(": Attach ", StringComparison.Ordinal);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        AttachSourceRow.ReadMove(phrase, grammar);

    private protected override string? PrintInstruction(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.AttachSource attach ? AttachSourceRow.RenderMove(attach, renderer) : null;

    private protected override bool AcceptsEffect(EffectDef effect) =>
        effect is EffectDef.AttachSource { Bearer: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null } };

    private protected override bool Accepts(ActivatedAbilityDef frame) =>
        frame.Targets is [{ Min: 1, Max: 1, CountIsX: false, MaximumQuantity: null, EachOpponent: false,
            Filter: ZoneSelector { Zone: ZoneType.Battlefield } }];

    private protected override bool AcceptsCost(CostDef cost) =>
        ActivationCostRows.IsFixedMana(cost) || ActivationCostRows.Life.Accepts(cost);

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "target";
}
