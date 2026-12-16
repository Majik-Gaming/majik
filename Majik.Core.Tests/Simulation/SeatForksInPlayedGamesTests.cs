using System.Reflection;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// CR 400.2, 401.2, 402.3 — games of real decks, forked for a seat as it is asked for an action: the
/// cards the seat cannot see are put in another order in the live game, and the fork is the same in
/// every field, plays on the same and leaves the live game as it was.
/// </summary>
[Trait("Category", "Guard")]
public sealed class SeatForksInPlayedGamesTests
{
    private static readonly string[] Decks =
    [
        "Forest,Forest,Forest,Forest,Forest,Forest,Forest,Forest,Llanowar Elves,Elvish Mystic,Grizzly Bears,Grizzly Bears," +
        "Rancor,Giant Growth,Eternal Witness,Kalonian Tusker,Stinkweed Imp,Wurmcoil Engine,Mulldrifter,Wood Elves",
        "Mountain,Mountain,Mountain,Mountain,Mountain,Mountain,Mountain,Swamp,Lightning Bolt,Lightning Bolt,Orcish Bowmasters," +
        "Goblin Guide,Monastery Swiftspear,Searing Blaze,Rest in Peace,Drannith Magistrate,Leyline of the Void,Fatal Push,Swamp,Swamp",
    ];

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 2)]
    [InlineData(3, 3)]
    [InlineData(4, 2)]
    public async Task TheOrderOfUnseenCardsIsInNoFieldAndNoPlayOfTheFork(int seed, int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var game = new TestGame(alice: new(Deck: Decks[0].Split(',')), bob: new(Deck: Decks[1].Split(',')),
            carol: seats == 3 ? new(Deck: Decks[0].Split(',')) : null, seed: seed);
        var asked = 0;
        var (forks, compared, refused, stacks) = (0, 0, 0, 0);
        foreach (var player in game.Players)
            game.SetAgent(player, Watched.Of(new HeuristicBotAgent(), () =>
            {
                if (asked++ % 5 != 0 || forks >= 24) return Task.CompletedTask;
                forks++;
                return CompareAsync(player);
            }));

        await game.PlayFromStartAsync(turns: 9);

        Assert.True(compared >= 8, $"only {compared} of {forks} forks were compared ({refused} refused)");
        Assert.True(stacks > 0, "no fork was made with a spell or ability on the stack");

        async Task CompareAsync(Player viewer)
        {
            var one = await ReadAsync(viewer);
            var libraries = game.Players.Select(p => p.Zones.Library.CardsView.ToArray()).ToArray();
            var random = new GameRandom(forks);
            foreach (var player in game.Players)
            {
                var cards = player.Zones.Library.CardsView.ToList();
                random.Shuffle(cards);
                ((Zone)player.Zones.Library).HoldAgain(cards);
            }
            var other = await ReadAsync(viewer);
            for (var i = 0; i < libraries.Length; i++) ((Zone)game.Players[i].Zones.Library).HoldAgain(libraries[i]);

            Assert.Equal(one.Refusal, other.Refusal);
            if (one.Refusal != SeatForkRefusal.None)
            {
                refused++;
                return;
            }
            compared++;
            if (game.Services.Stack.Count > 0) stacks++;
            Same(one.AsMade, other.AsMade, "as made");
            Same(one.PlayedOn, other.PlayedOn, "played on");
        }

        async Task<(SeatForkRefusal Refusal, string AsMade, string PlayedOn)> ReadAsync(Player viewer)
        {
            var plan = Plan(game.Game, viewer);
            // One copy first: a card makes its empty state when it is first read (#4849).
            GameBuilder.BuildCopy(game.Players, game.Services.Stack, game.Context().TurnState, game.Services.Cards);
            var before = GameGraph.Of(game.Game).Describe();
            var made = SandboxGame.TryFromSeat(game.Players, plan, new GameRandom(5), _ => new HeuristicBotAgent(),
                out var sandbox, out _, out var refusal, game.Services.Stack, game.Context().TurnState, game.Services.Cards);
            string asMade = "", playedOn = "";
            if (made)
            {
                asMade = SeatForkReadout.Of(sandbox!.Game, sandbox.State);
                // What the search hands on to its own copies of the fork.
                // Nothing through which the live game could be asked: values both may hold are not counted.
                var live = GameGraph.Of(game.Game).Paths;
                var reached = GameGraph.Of(sandbox.Game, sandbox.State).Paths
                    .Where(p => live.ContainsKey(p.Key) && (p.Key is IPlayerAgent or Majik.Core.Decisions.IDecider
                        || SimRebinder.Classify(p.Key.GetType()) is SimRebinder.Kind.Card or SimRebinder.Kind.Player
                            or SimRebinder.Kind.Zone or SimRebinder.Kind.Service))
                    .Select(p => p.Value).ToList();
                Assert.True(reached.Count == 0, string.Join("\n", reached.Take(12)));
                var active = game.Services.Effects.ActivePlayer ?? viewer;
                await sandbox.UncheckedDriver.ResumeGameAsync(PhaseStateType.PostCombatMain, sandbox.State.PlayerFor(active),
                    game.Game.TurnNumber, game.Game.TurnNumber + 2);
                playedOn = string.Join("\n", sandbox.Game.Players.Select(p => p.Name + " " + p.LifeTotal + ": "
                    + string.Join(" | ", Enum.GetValues<ZoneType>().Where(z => z != ZoneType.None)
                        .Select(z => z + "=" + string.Join(",", p.Zones.GetZone(z).CardsView.Select(c => c.Name + c.InstanceId))))));
            }
            Unchanged(before, GameGraph.Of(game.Game).Describe());
            return (refusal, asMade, playedOn);
        }
    }

    /// <summary>
    /// CR 400.2, 401.2 — one game over two sets of decks, which differ in the cards that stay in the libraries: every
    /// seat's fork is the same at each decision, whatever building those cards did to the game's ids and clock.
    /// </summary>
    [Theory]
    [InlineData(11, 2)]
    [InlineData(12, 2)]
    [InlineData(13, 3)]
    [InlineData(14, 4)]
    public async Task TheCardsNobodyDrewAreInNoFieldOfAFork(int seed, int seats)
    {
        // No card here looks through a library: what is found there would be another game.
        string[] decks = [Decks[0].Replace("Wood Elves", "Elvish Visionary"), Decks[1]];
        string[] others = ["Wurmcoil Engine", "Rest in Peace", "Cloud Key", "Leyline of the Void", "Emperor of Bones", "Plains",
            "Glasspool Mimic // Glasspool Shore", "Bonesplitter", "Orcish Bowmasters", "Stinkweed Imp"];
        var played = Enumerable.Range(0, seats).Select(i => decks[i % 2].Split(',')).ToArray();

        var (forks, undrawn) = await PlayAsync(played);
        var i = 0;
        var changed = played.Select((deck, seat) => deck.Select((name, at) => undrawn[seat][at] ? others[i++ % others.Length] : name).ToArray()).ToArray();
        Assert.True(i >= seats * 4, $"only {i} cards were never drawn");
        var (again, _) = await PlayAsync(changed);

        Assert.Equal(forks.Count, again.Count);
        for (var at = 0; at < forks.Count; at++) Same(forks[at], again[at], $"decision {at} of {forks.Count}");
        var made = forks.Count(text => text.Contains('\n'));
        Assert.True(made >= 20, $"only {made} of {forks.Count} forks were made");

        async Task<(List<string> Forks, bool[][] Undrawn)> PlayAsync(string[][] with)
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var game = new TestGame(alice: new(Deck: with[0]), bob: new(Deck: with[1]),
                carol: seats > 2 ? new(Deck: with[2]) : null, dave: seats > 3 ? new(Deck: with[3]) : null, seed: seed);
            var start = game.Players.Select(p => p.Zones.Library.CardsView.Select(card => (Card: (Card)card, Moves: ((Card)card).Ref.Incarnation)).ToArray()).ToArray();
            var read = new List<string>();
            var asked = 0;
            foreach (var player in game.Players)
                game.SetAgent(player, Watched.Of(new HeuristicBotAgent(), () =>
                {
                    if (asked++ % 7 != 0 || read.Count >= 60) return Task.CompletedTask;
                    for (var viewer = 0; viewer < seats; viewer++)
                        read.Add(SeatForkReadout.OfAFork(game, viewer, _ => "Elvish Mystic", out _));
                    return Task.CompletedTask;
                }));
            await game.PlayFromStartAsync(turns: 8);
            return (read, [.. start.Select(cards => cards.Select(c => c.Card.Zone == ZoneType.Library && c.Card.Ref.Incarnation == c.Moves).ToArray())]);
        }
    }

    private static SeatForkPlan Plan(Majik.Core.Game.Game game, Player viewer)
    {
        string[] prints = ["Forest", "Elvish Mystic", "Mountain", "Lightning Bolt", "Orcish Bowmasters"];
        var i = 0;
        return new(viewer, game.Players
            .SelectMany(p => Enum.GetValues<ZoneType>().Where(z => z != ZoneType.None).SelectMany(z => p.Zones.GetZone(z).CardsView))
            .Where(card => !SeatCardView.Of(viewer, card).MayKnowFace)
            .ToDictionary(card => card, _ => prints[i++ % prints.Length]));
    }

    private static void Unchanged(string before, string after)
    {
        var (was, now) = (before.Split('\n'), after.Split('\n'));
        var changed = was.Except(now).Select(line => "- " + line).Concat(now.Except(was).Select(line => "+ " + line)).Take(6);
        Assert.True(before == after, "the live game changed\n" + string.Join("\n", changed.Select(l => l.Length > 700 ? l[..700] : l)));
    }

    private static void Same(string one, string other, string what)
    {
        var difference = SeatForkReadout.Difference(one, other);
        Assert.True(difference.Length == 0, $"{what}: the forks differ\n{difference}");
    }

    /// <summary>An agent that is <paramref name="agent"/>, with something done each time it is asked for an action.</summary>
    public class Watched : DispatchProxy
    {
        private IPlayerAgent _agent = null!;
        private Func<Task> _asked = null!;
        private bool _takesBack;

        /// <summary>One that takes back every cast as it is asked for a target or for mana (CR 732.1).</summary>
        internal static IPlayerAgent TakingBack(IPlayerAgent agent)
        {
            var proxy = Of(agent, () => Task.CompletedTask);
            ((Watched)(object)proxy)._takesBack = true;
            return proxy;
        }

        internal static IPlayerAgent Of(IPlayerAgent agent, Func<Task> asked)
        {
            var proxy = Create<IPlayerAgent, Watched>();
            ((Watched)(object)proxy)._agent = agent;
            ((Watched)(object)proxy)._asked = asked;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? arguments)
        {
            if (_takesBack && method!.Name is nameof(IPlayerAgent.ChooseTargetsAsync)) throw new CastCancelledException();
            if (method!.Name != nameof(IPlayerAgent.ChoosePriorityActionAsync)) return method.Invoke(_agent, arguments);
            return After();

            async Task<PriorityAction> After()
            {
                await _asked();
                return await (Task<PriorityAction>)method.Invoke(_agent, arguments)!;
            }
        }
    }
}
