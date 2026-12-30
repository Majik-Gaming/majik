using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "[cost]: This land becomes a copy of target [permanent]." with no duration (CR 115.1, 602.1, 611.2a, 707.2; layer 1,
/// CR 613.2a). The source takes the copiable values of the target, its abilities with them, for as long as it stays the same
/// permanent (CR 400.7). A copy that ends and a copy with an exception are read elsewhere.
/// </summary>
public sealed class LastingCopyActivationFamily : ActivatedLineFamily
{
    public const string FamilyName = "lasting-copy";

    public LastingCopyActivationFamily() : base(FamilyName,
        "CR 115.1", "CR 400.7", "CR 602.1", "CR 608.2b", "CR 611.2a", "CR 613.2a", "CR 707.2") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=362027400" };

    protected override IReadOnlyList<string> RequiredWords => [BecomeCopyPhrase.Verb];

    private protected override bool Candidate(string line) =>
        line.Contains(BecomeCopyPhrase.Verb, StringComparison.Ordinal) && !line.Contains(" until ", StringComparison.Ordinal);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        BecomeCopyPhrase.ReadLasting(phrase, grammar);

    // CR 107.3a: "mana value X" is the X a cost announces, so the target reads X exactly when the cost has one.
    private protected override bool Accepts(ActivatedAbilityDef frame) =>
        frame is { Targets.Count: 1, Effect: EffectDef.BecomeCopy { Lasting: true, Of: CopiedObject.Target { Slot: 0 } } }
        && frame.Targets[0].Filter.ReadsAnnouncedX == frame.Costs.Any(SimpleActivationFamily.PaysTokenBatchX);

    private protected override bool AcceptsCost(CostDef cost) =>
        base.AcceptsCost(cost) || SimpleActivationFamily.PaysTokenBatchX(cost);

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "permanent";

    private protected override string? PrintInstruction(EffectDef effect, IRenderer renderer) =>
        BecomeCopyPhrase.Write(effect, renderer.Target);
}
