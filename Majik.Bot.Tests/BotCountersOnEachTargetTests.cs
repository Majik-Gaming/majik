using System.Collections;
using Majik.Bot.Heuristic;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Bot.Tests;

/// <summary>What both bots do with "put a counter on each of up to N target creatures" and "support N" (CR 122.6, 701.41a):
/// the two judgments every request of several targets has, whether the instruction stands alone, after a payment, in a
/// spell or before another sentence.</summary>
public sealed class BotCountersOnEachTargetTests(ITestOutputHelper output)
{
    private static TestGame Seats(int seats, bool client, string[]? deck = null)
    {
        TestSeat Seat() => new(Deck: deck ?? [.. Enumerable.Repeat("Island", 12)]);
        var game = new TestGame(Seat(), Seat(), seats > 2 ? Seat() : null, dave: seats > 3 ? Seat() : null);
        game.SetAgent(game.Alice, Bot(game.Alice, client));
        return game;
    }

    private static IPlayerAgent Bot(Player player, bool client) =>
        client ? new BotPlayerAgent(player, new BotConfig("Default")) : new HeuristicBotAgent();

    private static Permanent Put(TestGame game, Player owner, string name)
    {
        var permanent = (Permanent)game.Place(owner, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }

    private static int Plus(Permanent permanent) => permanent.Counters.Count(CounterType.PlusOnePlusOne);

    private static Card Placement(Player owner, CounterType kind, int upTo) => (Card)DefinitionBuild.Build(
        CardDefinition.Enchantment("Fixture Placement", "").WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf("this enchantment"),
            new EffectDef.PutCounters(new Affected.Target(0, Distributive: true), kind, 1),
            Seq.Of(TargetPhraseFamily.Describe(new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Creature)), 0, upTo,
                new TargetRules()))))).Build(), owner);

    public static TheoryData<int, bool> Tables() => new() { { 2, false }, { 2, true }, { 4, false }, { 4, true } };

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task GoodCountersGoToItsOwnAndStunToAnOpponents(int seats, bool client)
    {
        foreach (var kind in new[] { CounterType.PlusOnePlusOne, CounterType.MinusOneMinusOne, CounterType.Stun })
        {
            using var game = Seats(seats, client);
            Permanent[] mine = [Put(game, game.Alice, "Hill Giant"), Put(game, game.Alice, "Hill Giant")];
            var theirs = game.Players.Skip(1).SelectMany(foe => new[] { Put(game, foe, "Hill Giant"), Put(game, foe, "Hill Giant") }).ToArray();

            game.Enter(game.Alice, Placement(game.Alice, kind, 2));
            await game.ResolveAsync();

            var good = kind == CounterType.PlusOnePlusOne;
            Assert.Equal(good ? 2 : 0, mine.Sum(p => p.Counters.Count(kind)));
            Assert.Equal(good ? 0 : 2, theirs.Sum(p => p.Counters.Count(kind)));
        }
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public async Task APaidSupportHelpsItsTwoBestAndIsNotPaidForNobody(int seats, bool client)
    {
        foreach (var alone in new[] { false, true })
        {
            using var game = Seats(seats, client);
            var mascot = Put(game, game.Alice, "Jubilant Mascot");
            Permanent[] mine = alone ? [] : [Put(game, game.Alice, "Hill Giant"), Put(game, game.Alice, "Hill Giant")];
            var theirs = game.Players.Skip(1).Select(foe => Put(game, foe, "Colossal Dreadmaw")).ToArray();
            var lands = Enumerable.Range(0, 4).Select(_ => Put(game, game.Alice, "Plains")).ToArray();
            game.SetTurn(game.Alice);

            await game.BeginStepAsync(StepStateType.BeginningOfCombat);

            Assert.All(mine, p => Assert.Equal(1, Plus(p)));
            Assert.All(theirs.Append(mascot), p => Assert.Equal(0, Plus(p)));
            Assert.Equal(alone ? 0 : 4, lands.Count(land => land.IsTapped));
        }
    }

    [Theory]
    [InlineData("Lead by Example", "Forest", false)]
    [InlineData("Lead by Example", "Forest", true)]
    [InlineData("Shoulder to Shoulder", "Plains", false)]
    [InlineData("Shoulder to Shoulder", "Plains", true)]
    public async Task ASupportSpellHelpsTwoOfItsOwn(string name, string land, bool client)
    {
        using var game = Seats(4, client);
        Permanent[] mine = [Put(game, game.Alice, "Hill Giant"), Put(game, game.Alice, "Hill Giant")];
        var theirs = game.Players.Skip(1).Select(foe => Put(game, foe, "Colossal Dreadmaw")).ToArray();
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        for (var i = 0; i < 3; i++) Put(game, game.Alice, land);
        game.SetTurn(game.Alice);

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [])));
        await game.ResolveAsync();

        Assert.All(mine, p => Assert.Equal(1, Plus(p)));
        Assert.All(theirs, p => Assert.Equal(0, Plus(p)));
    }

    // The bigger creature can't attack this turn, so the counters that stay are worth more on the two that can.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CountersBeforeAnAttackGoFirstToThoseReadyForIt(bool client)
    {
        using var game = Seats(2, client);
        var tapped = Put(game, game.Alice, "Colossal Dreadmaw");
        using (game.Game.EnterScope()) tapped.Tap();
        Permanent[] ready = [Put(game, game.Alice, "Grizzly Bears"), Put(game, game.Alice, "Grizzly Bears")];
        Put(game, game.Alice, "Agent Bishop, Man in Black");
        game.SetTurn(game.Alice);

        await game.BeginStepAsync(StepStateType.BeginningOfCombat);

        Assert.All(ready, p => Assert.Equal(1, Plus(p)));
        Assert.Equal(0, Plus(tapped));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWideBoardCostsPassesOverItsCreaturesAndNoSubsets(bool client)
    {
        int Reads(int size)
        {
            using var game = Seats(2, client);
            game.SetTurn(game.Alice);
            var pool = new CountedCandidates([.. Enumerable.Range(0, size).Select(_ => (object)Put(game, game.Alice, "Grizzly Bears"))]);
            var request = new TargetRequest("up to five target creatures", 0, 5, pool)
            {
                Effect = new EffectDef.PutCounters(new Affected.Target(0, Distributive: true), CounterType.PlusOnePlusOne, 1),
            };
            var picked = client ? TargetPolicy.Pick(game.Context(), game.Alice, request)
                : new HeuristicBotAgent().ChooseTargetsAsync(game.Context(), request).GetAwaiter().GetResult();
            Assert.Equal(Math.Min(5, size), picked.Distinct().Count());
            return pool.Reads;
        }

        var one = Reads(1);
        var hundred = Reads(100);
        output.WriteLine($"{Reads(0)}, {one} and {hundred} candidate reads for 0, 1 and 100 creatures.");
        Assert.InRange(hundred, 100, 100 * one);
    }

    private sealed class CountedCandidates(object[] items) : IReadOnlyList<object>
    {
        public int Reads { get; private set; }
        public int Count => items.Length;
        public object this[int index]
        {
            get
            {
                Reads++;
                return items[index];
            }
        }

        public IEnumerator<object> GetEnumerator()
        {
            for (var i = 0; i < Count; i++) yield return this[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    // Four bots with the class in their decks. No counter goes to the wrong side.
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    public async Task ASeededFourSeatGame_PutsCountersOnTheRightSide(int seed, bool client)
    {
        string[] cards = ["Beverly Crusher, Ship's Doctor", "Aerie Auxiliary", "Shoulder to Shoulder", "Jubilant Mascot",
            "Lead by Example", "Joraga Auxiliary", "Divination", "Arcade Cabinet"];
        var order = new Random(seed);
        TestSeat Seat()
        {
            var deck = Enumerable.Repeat("Plains", 14).Concat(Enumerable.Repeat("Forest", 6)).Concat(Enumerable.Repeat("Island", 4))
                .Concat(Enumerable.Repeat("Grizzly Bears", 8)).Concat(cards.SelectMany(card => Enumerable.Repeat(card, 3))).ToArray();
            order.Shuffle(deck);
            return new TestSeat(Deck: deck);
        }

        using var game = new TestGame(Seat(), Seat(), Seat(), seed: seed, dave: Seat());
        foreach (var player in game.Players) game.SetAgent(player, Bot(player, client));
        int own = 0, wrong = 0;
        game.Services.EventBus.Subscribe<CounterAddedEvent>(e =>
        {
            var by = game.Services.Stack.CurrentlyResolving?.Controller;
            if (by is null || e.CounterType != CounterType.PlusOnePlusOne) return;
            if (e.Target is Permanent { Controller: { } holder } && holder == by) own++;
            else wrong++;
        });

        var result = await game.PlayFromStartAsync(turns: 60).WaitAsync(HangGuard.Bound);

        output.WriteLine($"seed={seed} client={client} own={own} wrong={wrong} winner={result.Winner?.Name ?? "none"}");
        Assert.True(own > 0);
        Assert.Equal(0, wrong);
    }
}
