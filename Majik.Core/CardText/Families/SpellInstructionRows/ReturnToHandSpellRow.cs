using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>The permanent targets are announced when casting and each legal target moves to its owner (CR 400.3, 608.2b).</summary>
internal sealed class ReturnToHandSpellRow : SpellInstructionRow
{
    internal override string Id => "return-to-hand";

    internal override bool Candidate(string paragraph) =>
        ReturnToOwnersHandEffectFamily.HasReturnWords(paragraph)
        && !RemovalPhrase.NamesAGroup(paragraph.AsSpan("Return ".Length))
        && paragraph.Contains("target ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        words.Text.StartsWith("return ", StringComparison.Ordinal)
        && words.Text.Contains("target ", StringComparison.Ordinal)
        && !RemovalPhrase.NamesAGroup(words.Text.AsSpan("return ".Length))
        && !words.Text.Contains(" with mana value X", StringComparison.Ordinal)
            ? grammar.Read<EffectDef.ReturnToOwnersHand>(NodeKind.Effect, words with { ExactX = true }) : null;

    internal override bool Accepts(SpellDef spell) => spell is
        {
            Targets: [var first, var second],
            Effect: EffectDef.ReturnToOwnersHand { Who: Affected.TargetGroup { Slots: [0, 1] }, OneOwner: false, YourHand: false },
        } && RemovalPhrase.NamesBattlefieldTarget(first) && RemovalPhrase.NamesBattlefieldTarget(second)
        || spell is { Targets: [var spec], Effect: EffectDef.ReturnToOwnersHand
            { Who: Affected.Target { Slot: 0, JoinedSource: null, NoEach: false } target } }
        && spec.Filter is not Targeting.AnnouncedXSelector
        && (spec.MaximumQuantity is null || spec.MaximumQuantity == QuantityDef.AnnouncedX)
        && ReadsCount(spec)
        && RemovalPhrase.NamesBattlefieldTarget(spec) && target.Distributive == (spec.Max > 1);

    internal static bool ReadsCount(TargetSpec spec) =>
        (spec.Min == spec.Max || spec.Max > 1 && spec.Min == 0 || spec is { Min: 1, Max: 2 })
        && (!spec.CountIsX || spec.Description == "X target nonland permanents");
}
