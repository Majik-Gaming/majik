using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Spells;
using Majik.Core.Zones;

namespace Majik.Core.Cards;

/// <summary>
/// CR 401.2 — what a player may tell about their own library. Nobody may look
/// at it, so what it holds is worked out: the deck the player was dealt, less
/// every card of theirs they can see, plus the library cards they see now.
/// Which of the unseen cards are in the library and which are elsewhere (exiled
/// face down) is not known and is never read. A player dealt no deck knows
/// only the cards they see.
/// </summary>
public static class SeatLibrary
{
    // A deck larger than this is marked on the heap.
    private const int OnStack = 512;

    /// <summary>Whether a search of <paramref name="viewer"/>'s library could
    /// find a land with one of <paramref name="subtypes"/> (any land when
    /// empty). False only when it is certain there is none.</summary>
    public static bool MayHoldLand(Player viewer, IReadOnlyList<CardSubtype> subtypes)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        ArgumentNullException.ThrowIfNull(subtypes);
        var deck = viewer.DealtDeck;
        Span<bool> seen = deck.Count <= OnStack ? stackalloc bool[deck.Count] : new bool[deck.Count];
        seen.Clear();

        var unknown = 0;
        var library = viewer.Zones.Library.CardsView;
        for (var i = 0; i < library.Count; i++)
        {
            if (!SeatCardView.Of(viewer, library[i]).TryGetFace(out var face))
            {
                unknown++;
                continue;
            }
            Mark(deck, seen, library[i]);
            if (face.HasType(CardType.Land) && HasAny(face, subtypes)) return true;
        }
        if (unknown == 0) return false;

        var unseen = MarkSeen(viewer, deck, seen);
        // More unknown cards than the deck accounts for: any of them could be it.
        if (unknown > unseen) return true;
        for (var i = 0; i < deck.Count; i++)
            if (!seen[i] && deck[i].IsLand && deck[i].HasAny(subtypes)) return true;
        return false;
    }

    /// <summary>The most cards of <paramref name="viewer"/>'s library that can have one of <paramref name="names"/>
    /// (CR 201.2): a ceiling, and 0 only when it is certain there is none.</summary>
    internal static int MostNamed(Player viewer, IReadOnlyList<string> names)
    {
        var deck = viewer.DealtDeck;
        Span<bool> seen = deck.Count <= OnStack ? stackalloc bool[deck.Count] : new bool[deck.Count];
        seen.Clear();

        var unknown = 0;
        var known = 0;
        var library = viewer.Zones.Library.CardsView;
        for (var i = 0; i < library.Count; i++)
        {
            if (!SeatCardView.Of(viewer, library[i]).MayKnowFace)
            {
                unknown++;
                continue;
            }
            Mark(deck, seen, library[i]);
            if (HasAny(CardNames.Current(library[i]), names)) known++;
        }
        if (unknown == 0) return known;

        // An unknown card that the deck does not account for could have any name.
        var possible = Math.Max(0, unknown - MarkSeen(viewer, deck, seen));
        for (var i = 0; i < deck.Count; i++)
            if (!seen[i] && HasAny(new ObjectNames(deck[i].Names.ElementAtOrDefault(0), deck[i].Names.ElementAtOrDefault(1)), names))
                possible++;
        return known + Math.Min(unknown, possible);
    }

    private static bool HasAny(ObjectNames card, IReadOnlyList<string> names)
    {
        for (var i = 0; i < names.Count; i++)
            if (card.Has(names[i])) return true;
        return false;
    }

    /// <summary>How many cards of <paramref name="viewer"/>'s library are
    /// certainly not lands (a floor, never a guess).</summary>
    public static int SurelyNonland(Player viewer)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        var deck = viewer.DealtDeck;
        Span<bool> seen = deck.Count <= OnStack ? stackalloc bool[deck.Count] : new bool[deck.Count];
        seen.Clear();

        var unknown = 0;
        var nonland = 0;
        var library = viewer.Zones.Library.CardsView;
        for (var i = 0; i < library.Count; i++)
        {
            if (!SeatCardView.Of(viewer, library[i]).TryGetFace(out var face))
            {
                unknown++;
                continue;
            }
            Mark(deck, seen, library[i]);
            if (!face.HasType(CardType.Land)) nonland++;
        }
        if (unknown == 0) return nonland;

        var unseen = MarkSeen(viewer, deck, seen);
        var unseenLands = 0;
        for (var i = 0; i < deck.Count; i++)
            if (!seen[i] && deck[i].IsLand) unseenLands++;
        // Every unseen land could be among the unknown cards of the library.
        return nonland + Math.Max(0, Math.Min(unknown, unseen) - unseenLands);
    }

    /// <summary>The mana values of the nonland cards <paramref name="viewer"/>
    /// may still draw: those seen in the library, and every unseen card of
    /// their deck while the library holds an unknown one.</summary>
    public static List<int> LikelyNonlandManaValues(Player viewer)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        var deck = viewer.DealtDeck;
        Span<bool> seen = deck.Count <= OnStack ? stackalloc bool[deck.Count] : new bool[deck.Count];
        seen.Clear();

        var values = new List<int>();
        var unknown = 0;
        var library = viewer.Zones.Library.CardsView;
        for (var i = 0; i < library.Count; i++)
        {
            if (!SeatCardView.Of(viewer, library[i]).TryGetFace(out var face))
            {
                unknown++;
                continue;
            }
            Mark(deck, seen, library[i]);
            if (!face.HasType(CardType.Land)) values.Add(face.ManaValue);
        }
        if (unknown != 0)
        {
            MarkSeen(viewer, deck, seen);
            for (var i = 0; i < deck.Count; i++)
                if (!seen[i] && !deck[i].IsLand) values.Add(deck[i].ManaValue);
        }
        // Supply a multiset, even when setup order happens to be draw order.
        values.Sort();
        return values;
    }

    /// <summary>Known library faces and the unseen entries from the dealt deck that could still be there (CR 401.2).
    /// Each occurrence is retained; an unseen card created or introduced during play contributes no name.</summary>
    internal static List<string> PossibleLibraryNames(Player viewer, out bool unidentified)
    {
        var deck = viewer.DealtDeck;
        Span<bool> seen = deck.Count <= OnStack ? stackalloc bool[deck.Count] : new bool[deck.Count];
        seen.Clear();
        var names = new List<string>();
        var unknown = 0;
        foreach (var card in viewer.Zones.Library.CardsView)
        {
            if (!SeatCardView.Of(viewer, card).TryGetFace(out var face))
            {
                unknown++;
                continue;
            }
            Mark(deck, seen, card);
            names.Add(face.Name);
        }
        unidentified = unknown > 0 && unknown > MarkSeen(viewer, deck, seen);
        if (unknown == 0) return names;
        for (var i = 0; i < deck.Count; i++)
            if (!seen[i] && deck[i].Names.FirstOrDefault() is { } name) names.Add(name);
        return names;
    }

    /// <summary>The names of <paramref name="viewer"/>'s own cards as they know them:
    /// those of the deck they were dealt and those they see now. The library is not
    /// read, so a card exiled from it unseen changes nothing.</summary>
    public static IReadOnlySet<string> OwnNames(Player viewer)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var deck = viewer.DealtDeck;
        for (var i = 0; i < deck.Count; i++) names.UnionWith(deck[i].Names);
        var zones = viewer.Zones;
        foreach (var zone in new[] { zones.Hand, zones.Battlefield, zones.Graveyard, zones.Exile, zones.Command })
            foreach (var card in zone.RetainedCardsView)
                if (SeatCardView.Of(viewer, card).MayKnowFace) names.UnionWith(CardNames.Of(card));
        return names;
    }

    /// <summary>Deck-list names of cards owned by <paramref name="owner"/> that <paramref name="viewer"/>
    /// can identify on any battlefield, in the graveyard or in exile (CR 108.3, 702.26d, 708.5).</summary>
    public static IEnumerable<string> VisibleDeckNames(Player viewer, Player owner) =>
        (owner.Game?.Players ?? [owner])
        .SelectMany(p =>
        {
            var battlefield = p.Zones.Battlefield;
            return battlefield is Zone { MayHoldPhasedOutCards: true } ? battlefield.RetainedCardsView : battlefield.GetCards();
        })
        .Where(card => ReferenceEquals(card.Owner, owner))
        .Concat(owner.Zones.Graveyard.GetCards())
        .Concat(owner.Zones.Exile.GetCards())
        .Select(card => card is not Permanent { IsToken: true } && SeatCardView.Of(viewer, card).TryGetFace(out var face)
            ? face.Name : null)
        .OfType<string>();

    /// <summary>For a copy of a game in which <paramref name="player"/>'s hidden
    /// cards were replaced by <paramref name="viewer"/>'s guess. The copy still
    /// carries the list that seat was really dealt, which the guesser does not
    /// know: what it was dealt there is the <paramref name="guessed"/> cards and
    /// those of theirs the viewer can see.</summary>
    public static void Redeal(Player viewer, Player player, IEnumerable<ICard> guessed)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(guessed);
        var battlefields = player.Game is { } game
            ? game.Players.SelectMany(p => p.Zones.Battlefield.RetainedCardsView)
            : player.Zones.Battlefield.RetainedCardsView;
        var seen = battlefields
            .Concat(player.Zones.Graveyard.CardsView)
            .Concat(player.Zones.Exile.CardsView)
            .Concat(player.Zones.Command.CardsView)
            .Where(card => card is not Permanent { IsToken: true } && ReferenceEquals(card.Owner, player)
                && SeatCardView.Of(viewer, card).MayKnowFace)
            .Select(card => (ICard?)ZoneService.StandsFor(card) ?? card);
        player.DealtDeck = DealtDeck.Of([.. guessed, .. seen]);
    }

    // Marks the deck's cards the viewer can see outside the library; returns
    // how many are left unmarked.
    private static int MarkSeen(Player viewer, DealtDeck deck, Span<bool> seen)
    {
        if (deck.Count == 0) return 0;
        if (viewer.Game is { } game)
        {
            var players = game.Players;
            for (var p = 0; p < players.Count; p++)
            {
                // CR 110.2 — the viewer's permanents may be under another's control.
                MarkVisible(viewer, deck, seen, players[p].Zones.Battlefield.RetainedCardsView);
            }
            foreach (var entry in game.Services.Stack.ObjectsTopFirst) MarkSpell(viewer, deck, seen, entry);
            MarkSpell(viewer, deck, seen, game.Services.Stack.CurrentlyResolving);
        }
        else
        {
            MarkVisible(viewer, deck, seen, viewer.Zones.Battlefield.RetainedCardsView);
        }
        MarkVisible(viewer, deck, seen, viewer.Zones.Hand.CardsView);
        MarkVisible(viewer, deck, seen, viewer.Zones.Graveyard.CardsView);
        MarkVisible(viewer, deck, seen, viewer.Zones.Exile.CardsView);
        MarkVisible(viewer, deck, seen, viewer.Zones.Command.CardsView);

        var reserve = viewer.Zones.Sideboard.CardsView;
        for (var i = 0; i < reserve.Count; i++) Mark(deck, seen, reserve[i]);

        var unseen = 0;
        for (var i = 0; i < seen.Length; i++)
            if (!seen[i]) unseen++;
        return unseen;
    }

    private static void MarkVisible(Player viewer, DealtDeck deck, Span<bool> seen, IReadOnlyList<ICard> cards)
    {
        for (var i = 0; i < cards.Count; i++)
            if (SeatCardView.Of(viewer, cards[i]).MayKnowFace) Mark(deck, seen, cards[i]);
    }

    private static void MarkSpell(Player viewer, DealtDeck deck, Span<bool> seen, Stack.IStackObject? entry)
    {
        // CR 707.10 — a copy of a spell is no card of the deck.
        if (entry is not ISpell spell || entry is Spells.Spell { IsCopy: true }) return;
        if (SeatCardView.Of(viewer, spell).MayKnowFace) Mark(deck, seen, spell.Card);
    }

    // The physical card: a face-down or back-face object stands for it
    // (CR 708.9, 712.6a).
    private static void Mark(DealtDeck deck, Span<bool> seen, ICard card)
    {
        if (card is Permanent { IsToken: true }) return;
        var index = deck.IndexOf((ZoneService.StandsFor(card) ?? card).InstanceId);
        if (index >= 0) seen[index] = true;
    }

    private static bool HasAny(SeatCardFace face, IReadOnlyList<CardSubtype> subtypes)
    {
        if (subtypes.Count == 0) return true;
        for (var i = 0; i < subtypes.Count; i++)
            if (face.HasSubtype(subtypes[i])) return true;
        return false;
    }
}
