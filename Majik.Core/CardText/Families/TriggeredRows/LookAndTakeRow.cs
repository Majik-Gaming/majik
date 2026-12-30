using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Look privately, then optionally reveal and take one card; or reveal them all, take one and put the rest into
/// the graveyard (CR 608.2d, 701.20).</summary>
internal sealed class LookAndTakeRow : TriggerInstructionRow
{
    internal override string Id => "look-and-take";

    internal override bool Records(EffectDef effect) => effect is EffectDef.LookAndTakeToHand;

    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.LookAndTakeToHand look && HasOneOrTwoKinds(look) && LookAndTakePhrase.Print(look) is not null;

    internal override bool Joins(EffectDef effect) => false;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        (phrase.Text.StartsWith("look at the top ", StringComparison.Ordinal)
                && phrase.Text.Contains("You may reveal ", StringComparison.Ordinal)
                && phrase.Text.EndsWith("in a random order", StringComparison.Ordinal)
            || phrase.Text.StartsWith("reveal the top ", StringComparison.Ordinal)
                && phrase.Text.EndsWith("into your graveyard", StringComparison.Ordinal))
        && LookAndTakePhrase.Read(SliceInfo.Sentence(phrase.Text)) is { } look && HasOneOrTwoKinds(look)
            ? look
            : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.LookAndTakeToHand look && LookAndTakePhrase.Print(look) is { } text
            ? SliceInfo.Lower(text)
            : null;

    private static bool HasOneOrTwoKinds(EffectDef.LookAndTakeToHand look) =>
        look.Reveals || look.What is not CostSpellFilter.Either { Right: CostSpellFilter.Either };
}
