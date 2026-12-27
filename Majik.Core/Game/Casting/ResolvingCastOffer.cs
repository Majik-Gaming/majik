using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Game.Casting;

/// <summary>CR 608.2g, 400.7. A resolving instruction offers one cast from objects it already identified.
/// The caller owns their visibility scope and any subsequent moves.</summary>
internal readonly record struct ResolvingCastOffer(Player Caster, EffectCast Price)
{
    private const string FreeCastLabel = "Cast without paying its mana cost";

    internal ValueTask<bool> FromLibraryAsync(ResolutionContext resolution, IReadOnlyList<ICard> shown,
        HiddenZoneReveals.Scope scope, bool revealed, bool showWhenNoCast = false) =>
        OfferAsync(resolution, shown, Price.ForLibrarySelection(scope),
            revealed ? Pool.Revealed : Pool.LookedAt, showWhenNoCast: showWhenNoCast);

    internal ValueTask<bool> FromExileAsync(ResolutionContext resolution, Card card, ObjectRef exiled, string sourceName,
        string? question = null) =>
        OfferAsync(resolution, [card], Price.ForExiledObject(exiled), Pool.Exile, sourceName, question);

    internal ValueTask<bool> FromHandAsync(ResolutionContext resolution) =>
        OfferAsync(resolution, Caster.Zones.Hand.CardsView, Price, Pool.Hand);

    private async ValueTask<bool> OfferAsync(ResolutionContext resolution, IReadOnlyList<ICard> cards,
        EffectCast price, Pool pool, string? sourceName = null, string? question = null, bool showWhenNoCast = false)
    {
        var caster = Caster;
        if (caster.HasLost || resolution.Game is not { CastWhileResolving: { } cast, WhyNotCastWhileResolving: { } whyNot } game)
            return false;

        var eligible = new List<ICard>();
        var offered = new Dictionary<ICard, (ObjectRef Object, EffectCast Cast)>(ReferenceEqualityComparer.Instance);
        var showing = price.LibrarySelection;
        var shown = showing is null ? null : new List<ICard>(cards.Count);
        foreach (var card in cards)
        {
            if (showing is not null)
            {
                if (!showing.Shows(card)) continue;
                shown!.Add(card);
            }
            if (card is not Card current) continue;
            var reference = current.Ref;
            if (!StillCurrent(current, reference, showing, pool, price)) continue;

            var permission = showing is null ? price : price.ForRevealedLibraryObject(reference);
            if (whyNot(caster, card, permission) is null && offered.TryAdd(card, (reference, permission)))
                eligible.Add(card);
        }
        // The instruction can still let its controller inspect a private look with no legal cast (CR 701.20e).
        if (caster.HasLost || eligible.Count == 0 && !(showWhenNoCast && pool == Pool.LookedAt && shown!.Count > 0))
            return false;

        var label = price.WithoutPayingManaCost ? FreeCastLabel : "Cast a spell";
        var decisions = resolution.Decisions;
        var ct = resolution.Ct;
        var choice = pool switch
        {
            Pool.Revealed => await decisions.FromRevealedAsync(caster, game, shown!, eligible, optional: true, label,
                price, ct).ConfigureAwait(false),
            Pool.LookedAt => await decisions.FromLookedAtAsync(caster, game, shown!, eligible, label, price, ct)
                .ConfigureAwait(false),
            Pool.Exile => await decisions.MayCastAsync(caster, game, eligible[0], price,
                question ?? (price.WithoutPayingManaCost ? $"Cast {eligible[0].Name} without paying its mana cost?" : $"Cast {eligible[0].Name}?"),
                BotIntent.CardAdvantage, sourceName, ct).ConfigureAwait(false) ? eligible[0] : null,
            _ => await decisions.MayCastFromHandAsync(caster, game, price, eligible, BotIntent.CardAdvantage, ct)
                .ConfigureAwait(false),
        };

        // CastWhileResolving lists the legal ways again, then uses the normal cast pipeline (CR 601.2).
        return !caster.HasLost && choice is Card chosen && offered.TryGetValue(chosen, out var offer)
            && StillCurrent(chosen, offer.Object, showing, pool, offer.Cast)
            && await cast(caster, chosen, pool == Pool.Hand ? offer.Cast.ForHandObject(offer.Object) : offer.Cast, ct)
                .ConfigureAwait(false);
    }

    private bool StillCurrent(Card card, ObjectRef reference, HiddenZoneReveals.Scope? showing, Pool pool, EffectCast price) =>
        card.Ref == reference && (pool switch
        {
            Pool.Revealed or Pool.LookedAt => card.Zone == ZoneType.Library
                && ReferenceEquals(card.HeldBy, Caster.Zones.Library) && showing!.Shows(card),
            Pool.Exile => card.Zone == ZoneType.Exile && !card.IsExiledFaceDown && price.ExiledObject == reference,
            _ => card.Zone == ZoneType.Hand && ReferenceEquals(card.HeldBy, Caster.Zones.Hand),
        });

    private enum Pool { Revealed, LookedAt, Exile, Hand }
}
