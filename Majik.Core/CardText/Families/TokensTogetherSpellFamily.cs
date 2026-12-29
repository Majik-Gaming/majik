using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Create ... and ...": a spell's one instruction creates several kinds together (CR 701.7a).</summary>
public sealed class TokensTogetherSpellFamily() : SpellLineFamily(TokensTogetherSpellFamily.FamilyName, "CR 701.7a", "CR 608.2h")
{
    public const string FamilyName = "tokens-together-spell";

    protected override IReadOnlyList<string> RequiredWords { get; } = ["Create ", " token"];

    protected override bool ReadsInsetFaces => true;

    private protected override bool Candidate(string paragraph) => TokensTogetherEffectFamily.Candidate(paragraph);

    private protected override EffectDef? ReadInstruction(Phrase words, IGrammar grammar) =>
        grammar.Read<EffectDef.CreateTokensTogether>(NodeKind.Effect, words with { ReadsTokenBatchAmount = true });

    private protected override bool Accepts(SpellDef spell) => spell is { Targets.Count: 0, Effect: EffectDef.CreateTokensTogether };

    private protected override string PartitionOfFrame(SpellDef spell) => "";
}
