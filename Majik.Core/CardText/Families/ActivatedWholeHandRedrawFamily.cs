using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The activated carrier for the whole-hand discard and redraw (CR 602.2b, 608.2c).</summary>
public sealed class ActivatedWholeHandRedrawFamily : ActivatedLineFamily
{
    public const string FamilyName = "activated-whole-hand-redraw";

    // The pool's activations also need loyalty, power-up, an oil-counter reduction or a stash count after sacrifice.
    // The basic costs and the redraw use the same frame and instruction readers now, proved on a fixture.
    public override bool ReadsNoLineYet => true;

    public ActivatedWholeHandRedrawFamily() : base(FamilyName, "CR 602.2b", "CR 608.2c", "CR 701.9a") =>
        Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=350972802",
            Form = ProofForm.PerCardGames,
        };

    protected override IReadOnlyList<string> RequiredWords { get; } = ["your hand"];

    private protected override bool Candidate(string line) => line.Contains(": ", StringComparison.Ordinal);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        WholeHandRedrawPhrase.Read(phrase, grammar);

    private protected override bool CouldWriteFrame(ActivatedAbilityDef frame) =>
        WholeHandRedrawPhrase.Matches(frame.Effect);

    private protected override bool Accepts(ActivatedAbilityDef frame) =>
        CouldWriteFrame(frame) && WholeHandRedrawPhrase.Takes(frame.Effect, frame.Targets);

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "";
}
