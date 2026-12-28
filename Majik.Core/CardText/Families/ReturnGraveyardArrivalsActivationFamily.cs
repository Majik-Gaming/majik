using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A sacrifice of the source to return qualifying cards to hand (CR 400.7, 602.2b, 701.21a).</summary>
public sealed class ReturnGraveyardArrivalsActivationFamily()
    : ActivatedLineFamily(FamilyName, "CR 400.7", "CR 602.2b", "CR 701.21a")
{
    public const string FamilyName = "return-graveyard-arrivals-activation";

    protected override IReadOnlyList<string> RequiredWords { get; } = [": Return to your hand all "];

    private protected override bool Candidate(string line) =>
        line.Contains(": Return to your hand all ", StringComparison.Ordinal)
        && line.EndsWith(GraveyardArrivalPhrase.Plural + ".", StringComparison.Ordinal);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        GraveyardArrivalGroup.ReadHand(SliceInfo.Lower(phrase.Text));

    private protected override string? PrintInstruction(EffectDef effect, IRenderer renderer) =>
        GraveyardArrivalGroup.PrintHand(effect) is { } words ? SliceInfo.Sentence(words) : null;

    private protected override bool AcceptsEffect(EffectDef effect) => effect is EffectDef.ReturnFromGraveyard;

    private protected override bool Accepts(ActivatedAbilityDef frame) =>
        frame is { Costs: [CostDef.SacrificeSelf], Targets.Count: 0, Timing: var timing }
        && timing == TimingDef.AnyTime && GraveyardArrivalGroup.PrintHand(frame.Effect) is not null;

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "sacrifice";
}
