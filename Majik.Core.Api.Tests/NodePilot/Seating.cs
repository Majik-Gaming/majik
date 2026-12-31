using System.Runtime.CompilerServices;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.NodePilot;

/// <summary>Who is who under a generated scenario, for the node pilot's games and the whole-line families' alike
/// (line-shape proof design 4.6).</summary>
internal static class Seating
{
    internal static (Player You, Player Owner, Player Active) Roles(Variant variant, TestGame g) => variant switch
    {
        Variant.ThreeSeats => g.Players.Count < 3
            ? throw new InvalidOperationException("ThreeSeats needs a scene of three seats.")
            : (g.Carol, g.Carol, g.Alice),
        Variant.ControlChange => (g.Alice, g.Bob, g.Alice),
        // The copy is made by, and is controlled by, the other player; the original stays with its owner.
        Variant.Copy => (g.Bob, g.Alice, g.Bob),
        _ => (g.Alice, g.Alice, g.Alice),
    };
}

/// <summary>
/// One game of a card under a generated scenario: who "you" are, who opposes you and how the card comes to be on your
/// battlefield (owned, taken from its owner, or a token copy). A whole-line family plays its card here, so the same
/// per-card game runs plain and under the three generated scenarios with nothing written for a card.
/// </summary>
internal sealed class Table
{
    private static readonly ConditionalWeakTable<TestGame, Table> Tables = new();
    private static readonly AsyncLocal<StrongBox<int>?> Opened = new();

    private static readonly AsyncLocal<int> Floor = new();
    internal static int RequestedSeats => Floor.Value;

    internal static int MinimumSeats => Math.Max(2, Floor.Value);

    private readonly TestGame _game;

    private Table(TestGame game, Variant variant)
    {
        _game = game;
        Variant = variant;
        (You, Owner, Active) = Seating.Roles(variant, game);
    }

    public Variant Variant { get; }
    public Player You { get; }
    public Player Owner { get; }
    public Player Active { get; }

    /// <summary>The first seat that is not you.</summary>
    public Player Foe => _game.Players.First(p => !ReferenceEquals(p, You));

    /// <summary>The seats a two-player game between you and your foe never touches (CR 102.3).</summary>
    public IEnumerable<Player> Bystanders => _game.Players.Where(p => !ReferenceEquals(p, You) && !ReferenceEquals(p, Foe));

    /// <summary>A game for the scenario. The caller disposes it.</summary>
    /// <param name="atLeast">Seats a card asks for whatever the scenario, up to five: a condition that counts
    /// opponents cannot hold at two.</param>
    /// <param name="commanders">The commanders of each seat in seat order, for a game of the Commander format (CR 903.3):
    /// a seat beyond the list, or with null, has none.</param>
    public static TestGame New(Variant variant = Variant.Plain, string[]? deck = null, int atLeast = 2,
        string[]?[]? commanders = null)
    {
        // CR 903.3: honour the whole-card seat floor when every added seat has a commander.
        var floor = commanders is null || commanders.Length >= Floor.Value ? Floor.Value : 0;
        var seats = Math.Max(Math.Max(atLeast, floor), variant == Variant.ThreeSeats ? 3 : 2);
        TestSeat? Seat(int number) => seats >= number ? new TestSeat(Deck: deck, Commanders: CommandersOf(number)) : null;
        string[]? CommandersOf(int number) => commanders is not null && commanders.Length >= number ? commanders[number - 1] : null;
        var game = new TestGame(Seat(1), Seat(2), Seat(3), dave: Seat(4), erin: Seat(5),
            format: commanders is null ? GameFormat.Modern : GameFormat.Commander);
        if (variant == Variant.Copy) game.UseRiotCounterForUnscriptedEntry();
        var table = new Table(game, variant);
        Tables.Add(game, table);
        if (!ReferenceEquals(table.Active, game.Alice)) game.SetTurn(table.Active);
        Count();
        return game;
    }

    /// <summary>Every game opened in this test until the result is disposed has at least this many seats, whatever a
    /// line game asks for.</summary>
    public static IDisposable SeatAtLeast(int seats)
    {
        Floor.Value = seats;
        return new Unseat();
    }

    private sealed class Unseat : IDisposable
    {
        public void Dispose() => Floor.Value = 0;
    }

    public static Table Of(TestGame game) => Tables.GetValue(game, g => new Table(g, Variant.Plain));

    /// <summary>Counts a game opened without <see cref="New"/>.</summary>
    internal static void Count()
    {
        if (Opened.Value is { } count) count.Value++;
    }

    /// <summary>Counts the games opened from here on in this test.</summary>
    public static StrongBox<int> CountGames() => Opened.Value = new StrongBox<int>();

    /// <summary>The card on your battlefield since an earlier turn, untapped.</summary>
    public Permanent Put(string name)
    {
        var card = Arrive(name);
        card.ClearSummoningSickness();
        if (card.IsTapped) card.Untap();
        return card;
    }

    /// <summary>The card comes under your control now: a card of yours put there, another player's taken (CR 108.3,
    /// 110.2), or a token copy of theirs (CR 707.2).</summary>
    public Permanent Arrive(string name)
    {
        if (Variant != Variant.Copy && ReferenceEquals(Owner, You))
        {
            Sustain(name);
            return InStartingPosition(You, name);
        }
        return TakeNow(Stage(name));
    }

    /// <summary>The card on its owner's battlefield, before <see cref="TakeNow"/> makes it yours.</summary>
    public Permanent Stage(string name)
    {
        Sustain(name);
        return InStartingPosition(Owner, name);
    }

    // The games of a card's other lines start with a viable creature from a previous turn (CR 704.5f).
    // The entry family's games exercise how it actually receives the counters.
    internal static void SustainEntryBody(Permanent card)
    {
        if (card is Creature && card.GetEffectiveToughness() == 0
            && card.Definition?.Faces[0].Abilities.OfType<OwnEntryCountersDef>()
                .FirstOrDefault(frame => frame.Kind == CounterType.PlusOnePlusOne) is { } entry)
            card.Counters.Add(entry.Kind, entry.Amount is QuantityDef.Fixed fixedAmount ? fixedAmount.Value : 1);
    }

    private Permanent InStartingPosition(Player player, string name)
    {
        var card = (Permanent)_game.Place(player, name);
        SustainEntryBody(card);
        return card;
    }

    // CR 704.5f. A creature whose size is counted dies on an empty board, so a game of its other lines starts with some
    // of what it counts, for its owner and for whoever takes or copies it.
    private static readonly Dictionary<string, (string Card, ZoneType Zone)> Counted = new(StringComparer.Ordinal)
    {
        ["Cantivore"] = ("Pacifism", ZoneType.Graveyard),
        ["Cognivore"] = ("Shock", ZoneType.Graveyard),
        ["Drift of the Dead"] = ("Snow-Covered Swamp", ZoneType.Battlefield),
        ["Flora Colossus"] = ("Forest", ZoneType.Battlefield),
        ["Golgari Raiders"] = ("Grizzly Bears", ZoneType.Graveyard),
        ["Magnivore"] = ("Divination", ZoneType.Graveyard),
        ["Melek, Reforged Researcher"] = ("Opt", ZoneType.Graveyard),
        ["Nightmare"] = ("Swamp", ZoneType.Battlefield),
        ["Revenant"] = ("Grizzly Bears", ZoneType.Graveyard),
        ["Splinterfright"] = ("Grizzly Bears", ZoneType.Graveyard),
        ["Sturmgeist"] = ("Grizzly Bears", ZoneType.Hand),
        ["Terravore"] = ("Forest", ZoneType.Graveyard),
    };

    private void Sustain(string name) => Sustain(_game, name, Owner, You);

    /// <summary>Gives each of <paramref name="players"/> some of what <paramref name="name"/> counts, if it counts.</summary>
    internal static void Sustain(TestGame game, string name, params Player[] players)
    {
        if (!Counted.TryGetValue(name, out var fodder))
        {
            var countsControlledLands = NamedCardFactory.DeclaredDefinitionOf(name)?.Faces[0].Abilities.Any(ability =>
                ability is CountedPowerToughnessDef { Toughness: Quantity.CountOf { Selector: ZoneSelector
                {
                    Zone: ZoneType.Battlefield, Filter: ObjectFilter.And
                    {
                        A: ObjectFilter.HasCardType { Type: CardType.Land }, B: ObjectFilter.ControlledByYou,
                    },
                } } }) == true;
            if (!countsControlledLands) return;
            fodder = ("Forest", ZoneType.Battlefield);
        }
        foreach (var player in players.Distinct())
            for (var i = 0; i < 4; i++)
                game.Place(player, fodder.Card, fodder.Zone);
    }

    /// <summary>You gain control of the card, or get a token copy of it in its place, now.</summary>
    public Permanent TakeNow(Permanent staged)
    {
        if (Variant != Variant.Copy)
        {
            _game.Services.Effects.Register(ControlEffects.Gain(staged, You));
            return staged;
        }

        var triggers = _game.Services.Triggers;
        var mark = triggers.PendingCount;
        var copy = TokenFactory.CreateCopies(staged, You, 1, _game.Services.Zones).Single();
        SustainEntryBody(copy);
        // The copy keeps what it copied (CR 707.2); the original goes, so its other lines do not act on the opponent's side.
        ScenarioKit.Leave(_game, staged, ZoneType.Exile);
        // As with a card these games put straight onto the battlefield, abilities that trigger on getting there are not
        // this proof's: what they do (return a land, sacrifice unless paid) is their own line's.
        triggers.Withdraw(triggers.QueuedSince(mark));
        return copy;
    }
}
