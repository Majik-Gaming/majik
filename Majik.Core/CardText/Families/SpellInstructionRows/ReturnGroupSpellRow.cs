using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>The whole group is chosen on resolution. A named player is a target; the group's permanents are
/// not (CR 115.1, 400.3, 608.2c).</summary>
internal sealed class ReturnGroupSpellRow : SpellInstructionRow
{
    private const string Verb = "return ";

    internal override string Id => "return-group";

    internal override bool Candidate(string paragraph) =>
        ReturnToOwnersHandEffectFamily.HasReturnWords(paragraph)
        && RemovalPhrase.NamesAGroup(paragraph.AsSpan(Verb.Length));

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        words.Text.StartsWith(Verb, StringComparison.Ordinal) && RemovalPhrase.NamesAGroup(words.Text.AsSpan(Verb.Length))
            ? grammar.Read<EffectDef.ReturnToOwnersHand>(NodeKind.Effect, words) : null;

    internal override bool Accepts(SpellDef spell) => Render(spell) is not null;

    internal override string? Render(SpellDef spell) => spell switch
    {
        { Targets.Count: 0, Effect: EffectDef.ReturnToOwnersHand { Who: Affected.Each group } } =>
            ReturnToOwnersHandEffectFamily.GroupWords(group, _ => null),
        { Targets: [var target], Effect: EffectDef.ReturnToOwnersHand { Who: Affected.ControlledByTarget { Slot: 0 } controlled } } =>
            ReturnToOwnersHandEffectFamily.GroupWords(controlled, _ => target),
        _ => null,
    };
}
