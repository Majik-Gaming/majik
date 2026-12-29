using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.CardText.Families;

public sealed class ActivatedOptionalTopRevealFamily : ActivatedLineFamily
{
    public const string FamilyName = "activated-optional-top-reveal";

    public ActivatedOptionalTopRevealFamily() : base(FamilyName, "CR 602.2b", "CR 608.2c", "CR 701.20", "CR 701.25",
        "CR 121.2", "CR 614.6", "CR 400.7") => Info = Info with
    {
        Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350981247",
        Form = ProofForm.PerCardGames,
    };

    protected override IReadOnlyList<string> RequiredWords { get; } =
        [": Surveil ", OptionalTopRevealWords.Reveal, OptionalTopRevealWords.NoDraw];

    private protected override bool Candidate(string line) => RequiredWords.All(word => line.Contains(word, StringComparison.Ordinal));

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        OptionalTopRevealWords.Read(phrase, grammar, LibraryOperation.Surveil, requiresFallback: true);

    private protected override bool CouldWriteFrame(ActivatedAbilityDef frame) => Accepts(frame);

    private protected override bool Accepts(ActivatedAbilityDef frame) =>
        frame is { Targets.Count: 0, Costs: [CostDef.Mana, CostDef.TapSelf] }
        && frame.Timing == TimingDef.AnyTime
        && OptionalTopRevealWords.Shape(frame.Effect, LibraryOperation.Surveil, requiresFallback: true) is not null;

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "";

    private protected override string? PrintInstruction(EffectDef effect, IRenderer renderer) =>
        OptionalTopRevealWords.Write(effect, LibraryOperation.Surveil, requiresFallback: true, renderer);
}
