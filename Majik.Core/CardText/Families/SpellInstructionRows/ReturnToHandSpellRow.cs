using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>The permanent targets are announced when casting and each legal target moves to its owner (CR 400.3, 608.2b).</summary>
internal sealed class ReturnToHandSpellRow : SpellInstructionRow
{
    internal override string Id => "return-to-hand";

    internal override bool Candidate(string paragraph) =>
        ReturnToOwnersHandEffectFamily.HasReturnWords(paragraph) && paragraph.Contains("target ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        words.Text.StartsWith("return ", StringComparison.Ordinal)
        && words.Text.Contains("target ", StringComparison.Ordinal)
        && !RemovalPhrase.NamesAGroup(words.Text["return ".Length..])
        && !words.Text.Contains(" with mana value X", StringComparison.Ordinal)
            ? grammar.Read<EffectDef.ReturnToOwnersHand>(NodeKind.Effect, words) : null;

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets: [var spec], Effect: EffectDef.ReturnToOwnersHand
            { Who: Affected.Target { Slot: 0, JoinedSource: null, NoEach: false } target } }
        && spec.Filter is not Targeting.AnnouncedXSelector
        && (spec.MaximumQuantity is null || spec.MaximumQuantity == QuantityDef.AnnouncedX)
        && ReturnToOwnersHandEffectFamily.ReadsCount(spec)
        && RemovalPhrase.NamesBattlefieldTarget(spec) && target.Distributive == (spec.Max > 1);
}
