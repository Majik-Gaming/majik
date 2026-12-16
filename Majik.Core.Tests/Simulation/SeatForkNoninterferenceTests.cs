using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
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
        foreach (var name in new[] { "Orcish Bowmasters", "Stinkweed Imp", "Bloodsoaked Champion", "Wurmcoil Engine" })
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

    /// <summary>CR 402.3 — a card seen in a hand is known to be there, not where it is among the others: that tells
    /// whether it was drawn before them.</summary>
    [Theory]
    [InlineData("Grizzly Bears", "Lightning Bolt")]
    [InlineData("Grizzly Bears", "Lightning Bolt", "Forest", "Swamp")]
    public void WhereASeenCardIsInAHandIsNotInTheFork(params string[] seen)
    {
        string[] hand = ["Forest", "Grizzly Bears", "Swamp", "Lightning Bolt"];
        var first = Read([0, 1, 2, 3]);
        foreach (var order in new int[][] { [1, 0, 2, 3], [3, 2, 1, 0], [2, 3, 0, 1] }) AssertSame(first, Read(order), string.Join(",", order));

        string Read(int[] order)
        {
            using var ids = SameIds();
            using var game = new TestGame(bob: new(Deck: hand));
            using var scope = game.Game.EnterScope();
            var cards = game.Bob.Zones.Library.CardsView.ToArray();
            foreach (var i in order) game.Services.Zones.MoveCard(cards[i], ZoneType.Library, ZoneType.Hand, game.Bob);
            using var look = HiddenZoneReveals.Show([.. game.Bob.Zones.Hand.CardsView.Where(card => seen.Contains(card.Name))], ZoneType.Hand, [game.Alice]);
            var fork = Fork(game, out _);
            Assert.Equal([.. seen.Order(StringComparer.Ordinal), .. Enumerable.Repeat("Elvish Mystic", 4 - seen.Length)],
                fork.Players[1].Zones.Hand.CardsView.Select(card => card.Name));
            return ReadFork(game);
        }
    }

    /// <summary>CR 701.20 — what one opponent was shown is known to that player alone, and so is which card it was.</summary>
    [Fact]
    public void WhatAnotherSeatWasShownIsNotInTheFork()
    {
        AssertSame(Read(0), Read(1), "another card shown");
        AssertSame(Read(0), Read(2), "another card shown");

        static string Read(int shown)
        {
            using var ids = SameIds();
            using var game = new TestGame(bob: new(Deck: ["Orcish Bowmasters", "Forest", "Leyline of the Void"]), carol: new());
            using var scope = game.Game.EnterScope();
            var cards = game.Bob.Zones.Library.CardsView.ToArray();
            game.Services.Zones.ExileFaceDown(cards[shown], ZoneType.Library, [game.Carol], game.Bob);
            // So that which card is the hidden one differs, and the order of the rest does not.
            foreach (var card in cards.Where((_, i) => i != shown)) game.Services.Zones.MoveCard(card, ZoneType.Library, ZoneType.Hand, game.Bob);
            Assert.True(SeatCardView.Of(game.Carol, cards[shown]).MayKnowFace);
            Assert.False(SeatCardView.Of(game.Alice, cards[shown]).MayKnowFace);
            return ReadFork(game);
        }
    }

    /// <summary>CR 708.4, 708.5 — a spell cast face down, whichever it is: no fork while it is on the stack, for
    /// everyone who may not look at it, and the same fork once it has resolved.</summary>
    [Fact]
    public async Task ASpellCastFaceDownIsNotNamed()
    {
        string[] creatures = ["Grizzly Bears", "Orcish Bowmasters", "Drannith Magistrate", "Wurmcoil Engine"];
        var first = await ReadAsync(creatures[0]);
        foreach (var name in creatures.Skip(1)) AssertSame(first, await ReadAsync(name), name);

        static async Task<string> ReadAsync(string name)
        {
            using var ids = SameIds();
            using var game = new TestGame(bob: new(Deck: [name, "Forest"]));
            var spell = (Permanent)game.Bob.Zones.Library.CardsView[0];
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(spell, ZoneType.Library, ZoneType.Hand, game.Bob);
            spell.MarkFaceDown();
            game.Services.Zones.MoveCard(spell, ZoneType.Hand, ZoneType.Stack, game.Bob);
            game.PushSpell(game.Bob, spell);
            var refused = ReadForkOrRefusal(game, 0, out var refusal);
            Assert.Equal(SeatForkRefusal.StackEntry, refusal);
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Battlefield, spell.Zone);
            Assert.True(spell.IsFaceDown);
            return refused + ReadFork(game);
        }
    }

    /// <summary>CR 732.1 — a spell whose casting was taken back was never cast.</summary>
    [Fact]
    public async Task ACastTakenBackIsNotInTheFork()
    {
        AssertSame(await ReadAsync(0), await ReadAsync(1), "one cast taken back");
        AssertSame(await ReadAsync(0), await ReadAsync(3), "three casts taken back");

        static async Task<string> ReadAsync(int times)
        {
            using var ids = SameIds();
            using var game = new TestGame();
            game.SetTurn(game.Bob);
            game.AddMana(game.Bob, "R");
            var bolt = game.Place(game.Bob, "Lightning Bolt", ZoneType.Hand);
            game.Place(game.Bob, "Forest", ZoneType.Hand);
            game.SetAgent(game.Bob, SeatForksInPlayedGamesTests.Watched.TakingBack(new HeuristicBotAgent()));
            for (var i = 0; i < times; i++)
            {
                try { Assert.False(await game.ActAsync(game.Bob, new PriorityAction.CastSpell(bolt, []))); }
                catch (CastCancelledException) { }
                Assert.Equal(ZoneType.Hand, bolt.Zone);
            }
            game.Leave(game.Place(game.Bob, "Grizzly Bears"), ZoneType.Graveyard);
            return ReadFork(game);
        }
    }

    /// <summary>CR 400.1, 402.3 — how many cards are in each zone is public and exact, and a choice made in the fork
    /// is made in the game by the handles its caller was given.</summary>
    [Fact]
    public async Task AChoiceMadeInTheForkIsMadeInTheGame()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Island"]), bob: new(Deck: ["Wurmcoil Engine", "Forest", "Swamp", "Grizzly Bears", "Plains"]));
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "R");
        var bolt = game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
        using (game.Game.EnterScope())
        {
            ManifestEffect.Resolve(game.Bob, game.Services.Zones);
            game.Services.Zones.ExileFaceDown(game.Bob.Zones.Library.CardsView[0], ZoneType.Library, [game.Bob], game.Bob);
            game.Services.Zones.MoveCard(game.Bob.Zones.Library.CardsView[0], ZoneType.Library, ZoneType.Hand, game.Bob);
        }
        var hidden = (Permanent)game.Bob.Zones.Battlefield.CardsView[0];

        var fork = Fork(game, out var handles);

        foreach (var (live, copied) in game.Players.Zip(fork.Players))
        foreach (var zone in Enum.GetValues<ZoneType>().Where(z => z != ZoneType.None))
            Assert.Equal(live.Zones.GetZone(zone).CardsView.Count, copied.Zones.GetZone(zone).CardsView.Count);
        var spell = fork.Players[0].Zones.Hand.CardsView.Single();
        var target = fork.Players[1].Zones.Battlefield.CardsView.Single();
        Assert.NotEqual(bolt.InstanceId, spell.InstanceId);
        Assert.NotEqual(hidden.InstanceId, target.InstanceId);
        Assert.Same(bolt, handles.LiveOf(spell));
        Assert.Same(hidden, handles.LiveOf(target));
        Assert.True(await game.CastAsync(game.Alice, handles.LiveOf(spell)!, handles.LiveOf(target)!));
        await game.ResolveAsync();
        game.CheckStateBasedActions();
        Assert.Empty(game.Bob.Zones.Battlefield.CardsView);
        // CR 708.9 — and it is seen then.
        Assert.Equal("Wurmcoil Engine", game.Bob.Zones.Graveyard.CardsView.Single().Name);
        Assert.Single(fork.Players[1].Zones.Battlefield.CardsView);
    }

    private static Majik.Core.Game.Game Fork(TestGame game, out SeatForkHandles handles)
    {
        Assert.True(SandboxGame.TryFromSeat(game.Players, Plan(game.Game), new Majik.Core.Random.GameRandom(1), _ => new HeuristicBotAgent(),
            out var sandbox, out var made, out var refusal, game.Services.Stack), refusal.ToString());
        handles = made!;
        return sandbox!.Game;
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
        return SeatForkReadout.OfAFork(game, viewer, _ => "Elvish Mystic", out refusal);
    }

    private static SeatForkPlan Plan(Majik.Core.Game.Game game) => SeatForkReadout.Plan(game, 0, _ => "Elvish Mystic");

    internal static void AssertSame(string one, string other, string what)
    {
        var difference = SeatForkReadout.Difference(one, other);
        Assert.True(difference.Length == 0, $"{what}: the forks differ\n{difference}");
    }
}
