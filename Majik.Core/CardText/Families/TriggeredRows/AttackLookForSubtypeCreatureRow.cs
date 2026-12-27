using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The attack gives its ability's controller a private look and may put one creature
/// with any listed subtype onto the battlefield (CR 508.3a, 603.3a, 701.20e).</summary>
internal sealed class AttackLookForSubtypeCreatureRow : TriggerInstructionRow
{
    internal const string Name = "attack-look-for-subtype-creature";

    internal override string Id => Name;

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.Attack;

    internal override bool Records(EffectDef effect) => effect is EffectDef.LookForSubtypeCreatureToBattlefield;

    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.LookForSubtypeCreatureToBattlefield look
        && LookForSubtypeCreaturePhrase.Print(look) is not null;

    internal override bool Joins(EffectDef effect) => false;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.StartsWith("look at the top ", StringComparison.Ordinal)
        && phrase.Text.Contains("You may put ", StringComparison.Ordinal)
        && phrase.Text.EndsWith("in a random order", StringComparison.Ordinal)
            ? LookForSubtypeCreaturePhrase.Read(SliceInfo.Sentence(phrase.Text))
            : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.LookForSubtypeCreatureToBattlefield look
        && LookForSubtypeCreaturePhrase.Print(look) is { } text ? SliceInfo.Lower(text) : null;
}
