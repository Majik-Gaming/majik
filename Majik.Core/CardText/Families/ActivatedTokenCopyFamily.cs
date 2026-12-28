using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>One activated instruction that makes a copy for a named creator (CR 111.2, 602.2b, 707.2).
/// The frame owns its costs and target choices, and the shared copy instruction owns the result.</summary>
public sealed class ActivatedTokenCopyFamily : ActivatedLineFamily
{
    public const string FamilyName = "activated-token-copy";

    public ActivatedTokenCopyFamily() : base(FamilyName, "CR 111.2", "CR 602.2b", "CR 608.2h", "CR 707.2")
        => Info = Info with
        {
            Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=352984399",
            Form = ProofForm.PerCardGames,
        };

    public override bool ReadsNoLineYet => true;

    protected override IReadOnlyList<string> RequiredWords { get; } = ["a token that's a copy of "];

    private protected override bool Candidate(string line) =>
        line.Contains("a token that's a copy of ", StringComparison.Ordinal) && line.Contains(": ", StringComparison.Ordinal);

    private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
        TokenCopyPhrase.ReadTriggered(phrase with { Text = SliceInfo.Lower(phrase.Text), Referent = Referent.Source }, grammar)
            is { Creator: not null, Count: QuantityDef.Fixed { Value: 1 },
                Of: CopiedObject.Target or CopiedObject.ThisObject { PrintedReference: not "it" } } read
            ? read : null;

    private protected override bool AcceptsEffect(EffectDef effect) =>
        effect is EffectDef.CreateTokenCopies { Creator: not null, Count: QuantityDef.Fixed { Value: 1 },
            Of: CopiedObject.Target or CopiedObject.ThisObject { PrintedReference: not "it" } };

    private protected override bool Accepts(ActivatedAbilityDef frame) =>
        TokenCopyPhrase.Takes((EffectDef.CreateTokenCopies)frame.Effect, frame.Targets);

    private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "";

    private protected override string? PrintInstruction(EffectDef effect, IRenderer renderer) =>
        TokenCopyPhrase.WriteTriggered(effect, renderer.Target);
}
