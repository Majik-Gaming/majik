using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// CR 400.2, 401.2, 402.3, 406.3, 708.5 — what a seat may not see is not in its fork. Each test plays
/// one public history over different hidden cards, gives every unseen card the same assigned print and
/// reads every field the two forks reach (<see cref="SeatForkReadout"/>): they are the same.
/// </summary>
[Trait("Category", "Guard")]
public sealed class SeatForkNoninterferenceTests
{
    public enum Where { Hand, Library, OwnLibrary, Exile, FaceDown, Manifest, Cloak }

    private static readonly string[] Prints =
    [
        "Grizzly Bears", "Forest", "Rest in Peace", "Drannith Magistrate", "Stinkweed Imp", "Orcish Bowmasters",
        "Urborg, Tomb of Yawgmoth", "Leyline of the Void", "Wurmcoil Engine", "Lightning Bolt",
    ];

    [Theory]
    [InlineData(Where.Hand)]
    [InlineData(Where.Library)]
    [InlineData(Where.OwnLibrary)]
    [InlineData(Where.Exile)]
    [InlineData(Where.FaceDown)]
    [InlineData(Where.Manifest)]
    [InlineData(Where.Cloak)]
    public void AnotherHiddenPrintGivesTheSameFork(Where where)
    {
        var first = Read("Grizzly Bears");
        foreach (var print in Prints.Skip(1))
        {
            if (where == Where.FaceDown && print == "Lightning Bolt") continue;
            AssertSame(first, Read(print), print);
        }

        string Read(string print)
        {
            using var ids = SameIds();
            using var game = new TestGame(
                alice: new(Deck: ["Plains", where == Where.OwnLibrary ? print : "Island"]),
                bob: new(Deck: where is Where.Library or Where.Manifest or Where.Cloak ? [print, "Swamp"] : ["Swamp"]));
            switch (where)
            {
                case Where.Hand: game.Place(game.Bob, print, ZoneType.Hand); break;
                case Where.Exile:
                    game.Services.Zones.ExileFaceDown(game.Place(game.Bob, print, ZoneType.Library), ZoneType.Library, [game.Bob], game.Bob);
                    break;
                case Where.FaceDown: ((Permanent)game.Place(game.Bob, print)).MarkFaceDown(); break;
                case Where.Manifest: ManifestEffect.Resolve(game.Bob, game.Services.Zones); break;
                case Where.Cloak: CloakEffect.Cloak(game.Bob, game.Services.Zones); break;
            }
            return ReadFork(game);
        }
    }

    [Fact]
    public void HiddenRegistrationsLeaveNoCapacityOrCacheTrace()
    {
        var baseline = Read("Forest");
        foreach (var name in new[] { "Orcish Bowmasters", "Stinkweed Imp", "Bloodsoaked Champion" })
            AssertSame(baseline, Read(name), name);

        static string Read(string name)
        {
            using var ids = SameIds();
            using var game = new TestGame(bob: new(Deck: Enumerable.Repeat(name, 9).ToArray()), carol: new());
            game.Place(game.Alice, "Bloodsoaked Champion");
            using var look = HiddenZoneReveals.Show([game.Bob.Zones.Library.CardsView[0]], ZoneType.Library, [game.Carol]);
            return ReadFork(game);
        }
    }

    [Fact]
    public void SeatIdsAreIndependentOfTheShuffleSeedAndContinueInChildren()
    {
        Assert.Equal(Sequence(0), Sequence(1701));

        static Guid[] Sequence(int seed)
        {
            using var game = new TestGame(seed: seed);
            game.Game.StartWith(new DeterministicIdSource(seed));
            var trusted = GameBuilder.BuildCopy(game.Players).Game;
            var trustedId = trusted.IdSource!.NextId();
            Assert.True(GameBuilder.TryBuildSeatCopy(trusted.Players, Plan(trusted), out var first, out _));
            var parent = first!.Value.Game;
            var id = parent.IdSource!.NextId();
            Assert.NotEqual(trustedId, id);
            var expected = ((DeterministicIdSource)parent.IdSource).ForACopy().NextId();
            Assert.True(GameBuilder.TryBuildSeatCopy(parent.Players, Plan(parent), out var second, out _));
            var next = second!.Value.Game.IdSource!.NextId();
            Assert.NotEqual(id, next);
            Assert.Equal(expected, parent.IdSource.NextId());
            return [id, next];
        }
    }

    /// <summary>CR 401.2 — the order of a library, its owner's own included.</summary>
    [Fact]
    public void TheOrderOfALibraryIsNotInTheFork()
    {
        AssertSame(Read(["Forest", "Grizzly Bears", "Wurmcoil Engine"], []), Read(["Forest", "Grizzly Bears", "Wurmcoil Engine"], [2, 0, 1]), "order");

        static string Read(string[] deck, int[] order)
        {
            using var ids = SameIds();
            using var game = new TestGame(alice: new(Deck: deck), bob: new(Deck: deck));
            if (order.Length > 0)
                foreach (var player in game.Players) Reorder(player, order);
            return ReadFork(game);
        }
    }

    /// <summary>CR 400.2, 608.2h — a card all have seen goes to its owner's library or hand. What it last
    /// was stays known; which hidden card it is now does not.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APublicPastDoesNotNameAHiddenCard(bool commander)
    {
        var places = new[] { 0, 1, 2, 3 }.Select(Read).ToArray();
        foreach (var other in places.Skip(1)) AssertSame(places[0], other, "place");
        Assert.Contains(commander ? "Kozilek, Butcher of Truth" : "Wurmcoil Engine", places[0], StringComparison.Ordinal);

        string Read(int place)
        {
            using var ids = SameIds();
            using var game = new TestGame(format: commander ? GameFormat.Commander : GameFormat.Modern,
                alice: commander ? new(Commanders: ["Isamaru, Hound of Konda"]) : null, bob: commander
                ? new(Deck: ["Forest", "Island", "Swamp"], Commanders: ["Kozilek, Butcher of Truth"])
                : new(Deck: ["Wurmcoil Engine", "Forest", "Island", "Swamp"]));
            var seen = commander ? game.CommandersOf(game.Bob)[0] : (Card)game.Bob.Zones.Library.CardsView[0];
            for (var i = 0; commander && i < 3; i++) game.Script(game.Bob).QueueYesNo(false);
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(seen, seen.Zone, ZoneType.Battlefield, game.Bob);
            game.Services.Zones.MoveCard(seen, ZoneType.Battlefield, ZoneType.Library);
            if (place == 3)
            {
                // Drawn again, or another card was: the seat cannot tell.
                Reorder(game.Bob, Order(game.Bob, seen, 0));
            }
            else
            {
                Reorder(game.Bob, Order(game.Bob, seen, place + 1));
            }
            game.Services.Zones.MoveCard(game.Bob.Zones.Library.CardsView[0], ZoneType.Library, ZoneType.Hand, game.Bob);
            return ReadFork(game);
        }

        static int[] Order(Player player, Card card, int to)
        {
            var cards = player.Zones.Library.CardsView.ToList();
            var at = cards.IndexOf(card);
            var rest = Enumerable.Range(0, cards.Count).Where(i => i != at).ToList();
            rest.Insert(Math.Min(to, rest.Count), at);
            return [.. rest];
        }
    }

    /// <summary>CR 400.7, 406.3, 708.5 — the same with the card put face down from the library: how often it has
    /// moved, its id and its record do not say whether it is the one all have seen, whatever is then done to it.</summary>
    [Theory]
    [InlineData(Where.Manifest)]
    [InlineData(Where.Cloak)]
    [InlineData(Where.Exile)]
    public void APublicPastDoesNotNameAFaceDownCard(Where where)
    {
        var first = Read(0);
        AssertSame(first, Read(1), "another card is face down");
        AssertSame(first, Read(2), "the third card is face down");
        Assert.Contains("Wurmcoil Engine", first, StringComparison.Ordinal);

        string Read(int place)
        {
            using var ids = SameIds();
            using var game = new TestGame(bob: new(Deck: ["Wurmcoil Engine", "Forest", "Island"]));
            var seen = (Card)game.Bob.Zones.Library.CardsView[0];
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(seen, seen.Zone, ZoneType.Battlefield, game.Bob);
            game.Services.Zones.MoveCard(seen, ZoneType.Battlefield, ZoneType.Library);
            var at = game.Bob.Zones.Library.CardsView.ToList().IndexOf(seen);
            var rest = Enumerable.Range(0, 3).Where(i => i != at).ToList();
            rest.Insert(place, at);
            Reorder(game.Bob, [.. rest]);
            var hidden = game.Bob.Zones.Library.CardsView[0];
            switch (where)
            {
                case Where.Manifest: ManifestEffect.Resolve(game.Bob, game.Services.Zones); break;
                case Where.Cloak: CloakEffect.Cloak(game.Bob, game.Services.Zones); break;
                default: game.Services.Zones.ExileFaceDown(hidden, ZoneType.Library, [game.Bob], game.Bob); break;
            }
            if (where != Where.Exile)
            {
                var permanent = game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>().Single();
                permanent.Tap();
                permanent.Counters.Add(Majik.Core.Counters.CounterType.PlusOnePlusOne, 1);
                ((Permanent)game.Place(game.Alice, "Bonesplitter")).AttachTo(permanent);
            }
            return ReadFork(game);
        }
    }

    /// <summary>CR 401.2, 406.3 — a private look at one Forest must not tell which Forest was shuffled away.</summary>
    [Fact]
    public void APrivateLookDoesNotTellWhichOfTwoTwinsWasShuffledAway()
    {
        AssertSame(Read(0), Read(1), "the other twin");

        static string Read(int lookedAt)
        {
            using var ids = SameIds();
            using var game = new TestGame(bob: new(Deck: ["Forest", "Forest", "Mountain"]));
            using var scope = game.Game.EnterScope();
            var cards = game.Bob.Zones.Library.CardsView.ToArray();
            var zones = game.Services.Zones;
            zones.MoveCard(cards[0], ZoneType.Library, ZoneType.Battlefield, game.Bob);
            zones.MoveCard(cards[0], ZoneType.Battlefield, ZoneType.Library);
            zones.ExileFaceDown(cards[2], ZoneType.Library, [game.Bob], game.Bob);
            zones.ExileFaceDown(cards[lookedAt], ZoneType.Library, [game.Alice], game.Bob);
            var refused = ReadForkOrRefusal(game, 0, out var refusal);
            Assert.Equal(SeatForkRefusal.ReturnedCard, refusal);
            // The other players have not seen it again.
            return refused + ReadFork(game, 1);
        }
    }

    /// <summary>A player's agent may remember what that player has seen: a copy that would take one is refused.</summary>
    [Fact]
    public void APlayersAgentIsNotCopied()
    {
        using var game = new TestGame(bob: new(Deck: ["Forest"]));
        var check = new OpeningHandLeylineAlternativeCost(game.Services.Zones, game.Players.ToDictionary(
            player => player, _ => (Majik.Core.Players.Agents.IPlayerAgent)new Majik.Core.Players.Agents.HeuristicBotAgent()))
            .Attach(game.Services.EventBus);

        Assert.False(GameBuilder.TryBuildSeatCopy(game.Players, Plan(game.Game), out var copy, out var refusal));
        Assert.Equal(SeatForkRefusal.PlayerAgent, refusal);
        Assert.Null(copy);

        game.Services.EventBus.Unsubscribe(check);
        Assert.True(GameBuilder.TryBuildSeatCopy(game.Players, Plan(game.Game), out _, out _));
    }

    // The same ids in both games, as two replays of one seed have.
    internal static IDisposable SameIds() => DeterministicIdScope.Push(new DeterministicIdSource(7));

    internal static void Reorder(Player player, int[] order)
    {
        var library = player.Zones.Library;
        var cards = library.CardsView.ToArray();
        ((Zone)library).HoldAgain([.. order.Select(i => cards[i])]);
    }

    internal static string ReadFork(TestGame game, int viewer = 0)
    {
        var text = ReadForkOrRefusal(game, viewer, out var refusal);
        Assert.True(refusal == SeatForkRefusal.None, refusal.ToString());
        return text;
    }

    internal static string ReadForkOrRefusal(TestGame game, int viewer, out SeatForkRefusal refusal)
    {
        var plan = Plan(game.Game, viewer);
        if (!GameBuilder.TryBuildSeatCopy(game.Players, plan, out var copy, out refusal)) return refusal.ToString();
        Assert.True(GameBuilder.TryBuildSeatCopy(copy!.Value.Game.Players, Plan(copy.Value.Game, viewer), out var child, out refusal),
            refusal.ToString());
        return SeatForkReadout.Of(copy.Value.Game, copy.Value.State) + "\n=== child"
            + SeatForkReadout.Of(child!.Value.Game, child.Value.State);
    }

    private static SeatForkPlan Plan(Majik.Core.Game.Game game, int seat = 0)
    {
        var viewer = game.Players[seat];
        return new(viewer, game.Players
            .SelectMany(p => Enum.GetValues<ZoneType>().Where(z => z != ZoneType.None).SelectMany(z => p.Zones.GetZone(z).CardsView))
            .Where(card => !SeatCardView.Of(viewer, card).MayKnowFace)
            .ToDictionary(card => card, _ => "Elvish Mystic"));
    }

    internal static void AssertSame(string one, string other, string what)
    {
        var difference = SeatForkReadout.Difference(one, other);
        Assert.True(difference.Length == 0, $"{what}: the forks differ\n{difference}");
    }
}
