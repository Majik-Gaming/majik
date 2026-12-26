using Majik.Core.CardData.MDFCs;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Players;

namespace Majik.Core.Game.Casting;

/// <summary>
/// CR 601.2a / 608.2 — what spell a way of casting a card casts, as the cast
/// dispatcher and the offer's dry run both read it.
/// </summary>
internal static class CastDefinitions
{
    /// <summary>
    /// <paramref name="resolved"/>, the definition read from the card, or the
    /// plain permanent spell (CR 608.3) when there is none and the card is a
    /// permanent. Null for an instant or sorcery with no definition: it would
    /// do nothing, so it is not cast.
    /// </summary>
    public static SpellDefinition? OrPermanent(ICard card, SpellDefinition? resolved)
    {
        if (resolved is not null) return resolved;
        var permanent = CurrentCharacteristics.HasType(card, CardType.Creature)
            || CurrentCharacteristics.HasType(card, CardType.Artifact)
            || CurrentCharacteristics.HasType(card, CardType.Enchantment)
            || CurrentCharacteristics.HasType(card, CardType.Planeswalker)
            || CurrentCharacteristics.HasType(card, CardType.Battle);
        return permanent ? PlainPermanent : null;
    }

    /// <summary>The definition a way to cast <paramref name="card"/> casts:
    /// a split half's or an adventure's own (CR 709.3, 716.3), a back face's
    /// (CR 712.3), else the card's. Null: it has none.</summary>
    public static SpellDefinition? Of(
        ICard card, Player caster, IAlternativeCost? alternative, MdfcFace? back, GameContext ctx)
    {
        if (alternative is IFaceCastCost face) return face.Definition(card, caster, ctx);
        if (back is not null)
        {
            return caster.Game?.Services is { } services
                ? back.BuildDefinition(caster, static raw => raw, services.Stack, services.Zones)
                : Plain();
        }
        // A context with no resolver (a bare test context) knows no card's text.
        if (ctx.SpellDefinitions is not { } definitions) return Plain();
        return OrPermanent(card, definitions(card, caster));
    }

    internal static SpellDefinition PlainPermanent =>
        Plain() with { ProgramOrigin = new(Form: Spells.SpellProgramForm.Permanent) };

    private static SpellDefinition Plain() => SpellDefinition.Vanilla(static _ => Array.Empty<Abilities.IEffect>());
}
