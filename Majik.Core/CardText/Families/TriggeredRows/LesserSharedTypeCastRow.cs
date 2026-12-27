using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>An optional cast from hand and the token made if it is not cast (CR 608.2c, 608.2g–h, 118.9).</summary>
internal sealed class LesserSharedTypeCastRow : TriggerInstructionRow
{
    internal const string Prefix = "you may cast a spell with lesser mana value that shares a card type with it "
        + "from your hand without paying its mana cost. If you don't, ";

    internal override string Id => "lesser-shared-type-cast";
    internal override bool SaysItsOwnMay => true;
    internal override bool Joins(EffectDef effect) => false;
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.NewToken;
    internal override bool Records(EffectDef effect) => effect is EffectDef.CastLesserSharedTypeFromHand;
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.CastLesserSharedTypeFromHand cast && CanMake(cast.Otherwise);

    private static bool CanMake(EffectDef.CreateCreatureTokens tokens) =>
        tokens is { Count: QuantityDef.Fixed { Value: 1 }, EachPlayer: false } && CreatureTokenEffectFamily.CanWrite(tokens);

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (!phrase.HasAnnouncedCastCharacteristics || phrase.AsStep || !phrase.Text.StartsWith(Prefix, StringComparison.Ordinal))
            return null;
        return session.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, phrase with { Text = phrase.Text[Prefix.Length..] })
            is { } tokens && CanMake(tokens) ? new EffectDef.CastLesserSharedTypeFromHand(tokens) : null;
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.CastLesserSharedTypeFromHand cast && CanMake(cast.Otherwise)
            ? Prefix + new CreatureTokenEffectFamily().Render(cast.Otherwise, renderer)
            : null;
}
