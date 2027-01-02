using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Create two 1/1 white Soldier creature tokens.": one to twelve identical creature tokens as a spell paragraph of an
/// instant or sorcery, an adventurer card's inset read alone (CR 111.2, 111.4, 608.2c, 716.3b, 721.3b), read by
/// <see cref="SpellLineFamily"/>. The parameters are the paragraph.</summary>
public sealed class FixedCreatureTokenSpellFamily : SpellLineFamily
{
    internal override bool ReadsFuseSpellPair => true;

    public const string FamilyName = "fixed-creature-token-spell";

    public FixedCreatureTokenSpellFamily() : base(FamilyName, "CR 111.2", "CR 111.4", "CR 608.2c", "CR 614.16", "CR 701.7a") =>
        Info = Info with { Item = "https://github.com/users/bg9m9r/projects/4?pane=issue&itemId=349056096" };

    protected override bool ReadsInsetFaces => true;

    private protected override bool Candidate(string paragraph) => paragraph.StartsWith("Create ", StringComparison.Ordinal);

    private protected override EffectDef? ReadInstruction(Phrase words, IGrammar grammar) =>
        grammar.Read<EffectDef>(NodeKind.Effect, words);

    private protected override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.CreateCreatureTokens { Count: QuantityDef.Fixed, Abilities: [] or [QuotedAbilityDef] } tokens }
        && CreatureTokenEffectFamily.CanWrite(tokens);

    private protected override string PartitionOfFrame(SpellDef spell) => "";

    private protected override string Parameters(string partition, SpellDef spell, string words) => SliceInfo.Sentence(words) + ".";

    private protected override string? Instruction(LineReading reading) =>
        reading.Parameters.EndsWith('.') ? SliceInfo.Lower(reading.Parameters[..^1]) : null;

    // Its files on main hold the call on one line.
    private protected override string Call(string declare, string effect) => $"Spell({declare}, {effect})";
}
