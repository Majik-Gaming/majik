using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Zones;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Keywords;

internal enum DiscoverOutcome { None, Cast, PutInHand }

/// <summary>CR 701.57c. The exiled incarnation and its mana value before any cast or move to hand.</summary>
internal readonly record struct DiscoveredCard(ObjectRef Object, int ManaValue);

/// <summary>CR 400.7h, 608.2h. The exact cast successor and the mana value observed on the stack.</summary>
internal readonly record struct DiscoverCast(Guid SpellId, ObjectRef Object, int LastKnownManaValue)
{
    internal int ManaValueAt(ResolutionContext context)
    {
        if (ResolvingGame.Stack(context, null) is { } stack)
            foreach (var entry in stack.ObjectsTopFirst)
                if (entry is Spell { Card: Card { Zone: ZoneType.Stack } card } spell
                    && spell.Id == SpellId && card.Ref == Object)
                    return SpellManaValue.Of(spell);
        return LastKnownManaValue;
    }
}

internal readonly record struct DiscoverResult(int Amount, DiscoveredCard? Discovered = null,
    DiscoverOutcome Outcome = DiscoverOutcome.None, DiscoverCast? Cast = null)
{
    internal int? DiscoveredManaValue(ResolutionContext context) =>
        Discovered is { } card ? Cast?.ManaValueAt(context) ?? card.ManaValue : null;
}

[CastsWhileResolving]
internal static class DiscoverAction
{
    private readonly record struct Exiled(Card Card, ObjectRef Object)
    {
        internal bool IsCurrent => !Card.HasLeftTheGame && Card.Zone == ZoneType.Exile && Card.Ref == Object;
        internal bool IsFaceUp => IsCurrent && !Card.IsExiledFaceDown;
        internal ZoneMove To(ZoneType zone) => new(Card, zone) { ExpectedObject = Object };
    }

    /// <summary>CR 701.57. Complete one discovery and return the facts of that resolution.</summary>
    internal static async ValueTask<DiscoverResult> RunAsync(ResolutionContext context, Player player, int amount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        player = ResolvingGame.PlayerFor(context, player);
        var result = new DiscoverResult(amount);
        if (player.HasLost || ResolvingGame.Zones(context, player.Game?.Services.Zones) is not { } zones) return result;

        var library = player.Zones.Library.CardsView;
        var examined = new HashSet<Guid>();
        var exiles = new List<Exiled>();
        Card? discovered = null;
        while (!player.HasLost && library.Count > 0 && library[0] is Card top)
        {
            var original = top.Ref;
            // CR 609.3. A prevented move or a returned top card cannot make the scan advance.
            if (!examined.Add(original.CardId)) break;

            // If an immediate return removes the exile incarnation, use the characteristics of the card
            // as it was proposed for this ordinary face-up exile. Never read the later incarnation.
            var value = SpellManaValue.Of(top);
            var isLand = CurrentCharacteristics.HasType(top, CardType.Land);
            var moves = await zones.MoveCardsReportingAsync(
                [new ZoneMove(top, ZoneType.Exile) { ExpectedObject = original }], context).ConfigureAwait(false);
            if (player.HasLost) return result;
            if (!moves.Any(move => move.Original == original && move is { From: ZoneType.Library, To: ZoneType.Exile })) continue;

            var exile = new Exiled(top, original with { Incarnation = original.Incarnation + 1 });
            exiles.Add(exile);
            if (exile.IsCurrent)
            {
                value = SpellManaValue.Of(top);
                isLand = CurrentCharacteristics.HasType(top, CardType.Land);
            }

            // CR 701.57a and c. Only a nonland stops the exile, but the final land can be the discovered card.
            discovered = value <= amount ? top : null;
            result = result with { Discovered = discovered is null ? null : new DiscoveredCard(exile.Object, value) };
            if (discovered is not null && !isLand)
            {
                result = await OfferAsync(context, player, zones, exile, result).ConfigureAwait(false);
                break;
            }
        }

        if (player.HasLost) return result;
        var remaining = exiles.Where(exile => exile.IsCurrent).Select(exile => exile.To(ZoneType.Library)).ToList();
        if (remaining.Count > 1) GameRandomRegistry.ForOrder(player).Shuffle(remaining);
        if (remaining.Count > 0) await zones.MoveCardsToAsync(remaining, context).ConfigureAwait(false);

        // CR 701.57b. Discovery completes even at zero or with an empty library.
        if (!player.HasLost)
            player.Bus?.Publish(new KeywordActionEvent(KeywordActionFamilies.Discover, player, amount,
                discovered is null ? [] : [discovered]));
        return result;
    }

    private static async ValueTask<DiscoverResult> OfferAsync(ResolutionContext context, Player player, ZoneService zones,
        Exiled exile, DiscoverResult result)
    {
        if (!exile.IsFaceUp) return result;

        // CR 701.57a, 608.2g. The shared offer tests the proposed spell's face separately from the card.
        var free = EffectCast.WithoutPaying(result.Amount == int.MaxValue ? null : result.Amount + 1)
            .ForExiledObject(exile.Object);
        var card = exile.Card;
        if (context.Game is { CastWhileResolving: { } cast, WhyNotCastWhileResolving: { } whyNot } game
            && whyNot(player, card, free) is null
            && await context.Decisions.MayCastAsync(player, game, card, free, $"Cast {card.Name} without paying its mana cost?",
                BotIntent.CardAdvantage, context.SourceCard?.Name ?? context.Source?.Name, context.Ct).ConfigureAwait(false)
            && !player.HasLost && exile.IsFaceUp && whyNot(player, card, free) is null
            && await cast(player, card, free, context.Ct).ConfigureAwait(false))
        {
            var successor = exile.Object with { Incarnation = exile.Object.Incarnation + 1 };
            // CR 712.3. The shared cast path may put a back-face stand-in on the stack.
            var spell = game.Stack.ObjectsTopFirst.OfType<Spell>().FirstOrDefault(spell =>
                !spell.IsCopy && spell.Card is Card { Zone: ZoneType.Stack } onStack
                && (onStack.Ref == successor || onStack.BackFaceOf?.Ref == exile.Object));
            return result with
            {
                Outcome = DiscoverOutcome.Cast,
                Cast = spell?.Card is Card castCard ? new DiscoverCast(spell.Id, castCard.Ref, SpellManaValue.Of(spell)) : null,
            };
        }

        if (player.HasLost || !exile.IsFaceUp) return result;
        var moves = await zones.MoveCardsReportingAsync([exile.To(ZoneType.Hand)], context).ConfigureAwait(false);
        return moves.Any(move => move.Original == exile.Object && move is { From: ZoneType.Exile, To: ZoneType.Hand })
            ? result with { Outcome = DiscoverOutcome.PutInHand } : result;
    }
}
