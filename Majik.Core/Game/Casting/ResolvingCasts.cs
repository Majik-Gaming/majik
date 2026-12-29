using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Game.Offering;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Game.Casting;

/// <summary>
/// CR 608.2g / 601.2b — how a cast an effect makes while it resolves is
/// announced: the ways the offer lists for the card
/// (<see cref="CastOptions.WhileResolving"/>), less those the dry run of the
/// stages refuses or that are outside the effect's restriction. The caster picks one.
/// Nothing here casts: the dispatcher does, as for
/// any cast.
/// </summary>
internal static class ResolvingCasts
{
    private const string Decline = "Don't cast it";

    /// <summary>The ways <paramref name="caster"/> could complete now.</summary>
    /// <param name="whyNot">With none, why the first is refused.</param>
    public static IReadOnlyList<CastOption> Ways(
        ICard card, Player caster, EffectCast effect, GameContext ctx, ContinuousEffectsService? layers,
        out string? whyNot)
    {
        if ((effect.LibrarySelection is not null || effect.ExiledObject is not null || effect.HandObject is not null)
            && !StillOffered(card, effect))
        {
            whyNot = "The card is no longer the object the effect offered (CR 400.7, 701.20d).";
            return [];
        }

        if (effect.LibrarySelection is not null && effect.RevealedLibraryObject is null)
        {
            if (card is not Card original)
            {
                whyNot = "The effect needs the original library card (CR 400.7, 701.20d).";
                return [];
            }
            effect = effect.ForRevealedLibraryObject(original.Ref);
        }

        var free = effect.WithoutPayingManaCost
            ? new CastFromExileAlternativeCost(
                effect.Suspend ? $"Cast {card.Name} from suspend" : "Cast without paying its mana cost",
                ManaCost.Zero, effect.Suspend)
            : null;
        var dry = new OfferDryRun(ctx, layers, caster);
        var ways = new List<CastOption>();
        string? refused = null;
        var listed = effect.Price is { } price
            ? [CastOptions.ForPrice(card, price)]
            : effect.Transformed
                ? CastOptions.Transformed(card)
                : CastOptions.WhileResolving(card, caster, ctx, free);
        foreach (var way in listed)
        {
            Examine(way);
            foreach (var paid in CastOptions.ExtraVariants(way)) Examine(paid);
        }
        whyNot = ways.Count > 0 ? null : refused ?? $"Cannot cast {card.Name}: there is no way to cast it.";
        return ways;

        void Examine(CastOption way)
        {
            var why = WhyOutsideRestriction(way, caster, effect);
            if (why is null && dry.Offer(way, effect, out why) is { } available) ways.Add(available);
            else refused ??= why;
        }
    }

    /// <summary>
    /// The way the caster takes, or null for none. The only way is not asked
    /// about when it is the card as the effect offers it. A choice of ways that
    /// all pay something else instead (a pitched card) or besides (a kicker, for
    /// a spell with a target only when kicked) may be declined: the player has
    /// agreed to cast the card, not to pay that.
    /// </summary>
    public static async Task<CastOption?> ChooseAsync(
        IReadOnlyList<CastOption> ways, Player caster, EffectCast effect, GameContext ctx, IPlayerAgent agent, CancellationToken ct)
    {
        var plain = ways.Any(w => w.Kind is not (CastOptions.OffspringKind or CastOptions.KickedKind)
            && !w.HasOptionalPrice
            && (w.Alternative is null or CastFromExileAlternativeCost or (IFaceCastCost and not FaceDownCastCost)));
        if (plain && ways.Count == 1) return ways[0];
        var labels = ways.Select(w => w.Label).ToList();
        if (!plain) labels.Add(Decline);
        var chosen = await AgentDecisions.Of(agent).Ask(
            new ChooseOption(caster, new DecisionContext(DecisionReason.CastWay) { View = ctx, Casting = effect }, labels)
            {
                Ways = ways,
            },
            ct).ConfigureAwait(false);
        var index = chosen.Count > 0 ? chosen[0] : ways.Count;
        if (caster.HasLost || index < 0 || index >= ways.Count) return null;
        var way = ways[index];
        return StillOffered(way.Card, effect) && WhyOutsideRestriction(way, caster, effect) is null ? way : null;
    }

    private static bool StillOffered(ICard card, EffectCast effect) =>
        (effect.LibrarySelection is null || effect.LibrarySelection.Shows(card))
        && (effect.RevealedLibraryObject is not { } library
            || card is Card { Zone: ZoneType.Library } shown && shown.Ref == library)
        && (effect.HandObject is not { } hand
            || card is Card { Zone: ZoneType.Hand } held && held.Ref == hand)
        && (effect.ExiledObject is not { } exile
            || card is Card { Zone: ZoneType.Exile, IsExiledFaceDown: false } exiled && exiled.Ref == exile);

    // CR 601.3e, 202.3 — check type and mana value on the same proposed spell. X is 0 (CR 107.3b).
    private static string? WhyOutsideRestriction(CastOption way, Player caster, EffectCast effect)
    {
        if (effect.Kinds == ResolvingSpellKinds.Any && effect.ManaValueBelow is null && effect.ManaValueAtMost is null)
            return null;

        var card = way.Card;
        var face = way.BackFace == true ? CastFaces.BackFace(card, caster) : CastFaces.For(card, way.Alternative);
        using var asCast = face is not null && card is Card concrete ? concrete.ReadAsFace(face) : null;
        if (effect.Kinds != ResolvingSpellKinds.Any
            && (CardTypeRules.Mask(CurrentCharacteristics.Types(card)) & (uint)effect.Kinds) == 0)
            return $"Cannot cast {card.Name} that way: its spell type is outside the offer (CR 601.3e).";

        if (effect.ManaValueBelow is null && effect.ManaValueAtMost is null) return null;
        var value = Rules.SpellManaValue.With(card, 0);
        if (effect.ManaValueBelow is { } below && value >= below)
            return $"Cannot cast {card.Name} that way: its mana value is not less than {below} (CR 202.3).";
        return effect.ManaValueAtMost is { } maximum && value > maximum
            ? $"Cannot cast {card.Name} that way: its mana value is greater than {maximum} (CR 202.3)."
            : null;
    }
}
