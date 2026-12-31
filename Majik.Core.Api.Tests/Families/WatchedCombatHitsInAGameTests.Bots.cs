using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("a waiting trigger keeps its chooser, damaged player and target in a fork, one card for each of these roles")]
public sealed partial class WatchedCombatHitsInAGameTests
{
    private static IPlayerAgent Bot(Player player, bool shipped) =>
        shipped ? BotSeat.Create(player, "Midrange", seed: 7570) : new HeuristicBotAgent();

    private static TestGame OneCardLeft(int seats = 2)
    {
        var defender = new TestSeat(Deck: ["Mountain", "Mountain", "Mountain"]);
        var game = new TestGame(new TestSeat(Deck: ["Island"]), defender, carol: seats > 2 ? defender : null);
        var attacker = CombatDamageHits.Attacker(game, game.Alice, "");
        ((Permanent)game.Place(game.Alice, "Goggles of Night")).AttachTo(attacker);
        return game;
    }

    // CR 702.164c, 704.5c: toxic 2 and the ability's counter make three.
    [Theory]
    [InlineData(false, 6, false)]
    [InlineData(false, 7, true)]
    [InlineData(true, 6, false)]
    [InlineData(true, 7, true)]
    public async Task BothBotsAddToxicToThePoisonOfTheAbility(bool shipped, int poison, bool chumps)
    {
        using var game = WatchedAttackCohortInAGameTests.Seats(2);
        var attacker = (Permanent)game.Place(game.Alice, "Necrogen Rotpriest");
        attacker.ClearSummoningSickness();
        var blocker = new WatchedCreatureFixtures.Creature(Power: 0, Toughness: 1).Place(game, game.Bob);
        game.Bob.AddPoisonCounters(poison);
        game.SetAgent(game.Bob, Bot(game.Bob, shipped));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(!chumps, blocker.IsPresentOnBattlefield);
        Assert.Equal(chumps ? poison : poison + 3, game.Bob.PoisonCounters);
        Assert.False(game.Bob.HasLost);
    }

    // CR 510.4: each strike of a double striker fires the ability, two counters each time.
    [Theory]
    [InlineData(false, 5, false)]
    [InlineData(false, 6, true)]
    [InlineData(true, 5, false)]
    [InlineData(true, 6, true)]
    public async Task BothBotsCountBothStrikes(bool shipped, int poison, bool chumps)
    {
        using var game = WatchedAttackCohortInAGameTests.Seats(2);
        ((Permanent)game.Place(game.Alice, "Fynn, the Fangbearer")).Tap();
        var body = CardDefinition.Creature("Fixture Striker", "", 1, 1).WithKeyword("Double strike").WithKeyword("Deathtouch");
        var attacker = (Permanent)game.Place(game.Alice, (Permanent)DefinitionBuild.Build(body.Build(), game.Alice));
        attacker.ClearSummoningSickness();
        var blocker = new WatchedCreatureFixtures.Creature(Power: 0, Toughness: 1).Place(game, game.Bob);
        game.Bob.AddPoisonCounters(poison);
        game.SetAgent(game.Bob, Bot(game.Bob, shipped));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(!chumps, blocker.IsPresentOnBattlefield);
        Assert.Equal(chumps ? poison : poison + 4, game.Bob.PoisonCounters);
        Assert.False(game.Bob.HasLost);
    }

    // CR 603.2, 603.10: the creature is judged as it deals the damage, whatever happens to its counters afterwards.
    [Theory]
    [InlineData("Phlox, Unorthodox Doctor")]
    [InlineData("Yathan Tombguard")]
    public async Task TheCounterIsAskedForAtTheDamage(string name)
    {
        using var game = WatchedAttackCohortInAGameTests.Seats(4);
        game.Place(game.Alice, name);
        var counted = new WatchedCreatureFixtures.Creature(Counter: CounterType.PlusOnePlusOne).Place(game, game.Alice);
        var late = new WatchedCreatureFixtures.Creature().Place(game, game.Alice);
        counted.ClearSummoningSickness();
        late.ClearSummoningSickness();
        var draws = game.Record<CardDrawnEvent>();
        var before = 0;
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(counted, game.Bob), new(late, game.Carol)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            before = draws.Count;
            counted.Counters.Remove(CounterType.PlusOnePlusOne, 1);
            late.Counters.Add(CounterType.PlusOnePlusOne, 1);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(before + 1, draws.Count);
        Assert.Same(game.Alice, draws[^1].Player);
    }

    // CR 615.7: one point of prevention stops one of the two hits.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsKnowThatAUsedUpShieldStopsOneHitOnly(bool shipped)
    {
        using var game = WatchedAttackCohortInAGameTests.Seats(2);
        ((Permanent)game.Place(game.Alice, "Fynn, the Fangbearer")).Tap();
        var deathtouch = new WatchedCreatureFixtures.Creature(Power: 1, Keyword: "Deathtouch");
        Permanent[] attackers = [deathtouch.Place(game, game.Alice), deathtouch.Place(game, game.Alice)];
        foreach (var attacker in attackers) attacker.ClearSummoningSickness();
        for (var i = 0; i < 2; i++) new WatchedCreatureFixtures.Creature(Power: 0, Toughness: 1).Place(game, game.Bob);
        game.Bob.AddPoisonCounters(8);
        game.Services.Replacements.Register(new FiniteDamageShield(game.Bob, 1));
        game.SetAgent(game.Bob, Bot(game.Bob, shipped));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([.. attackers.Select(a => new AttackerDeclaration(a, game.Bob))]));

        await game.RunTurnAsync(game.Alice);

        Assert.False(game.Bob.HasLost);
    }

    // CR 509.1a: the defender may decline to block.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsKeepHomeAHitThatDecksThemAlthoughABlockerStands(bool shipped)
    {
        using var game = OneCardLeft();
        new WatchedCreatureFixtures.Creature(Power: 0, Toughness: 1).Place(game, game.Bob);
        game.SetAgent(game.Alice, Bot(game.Alice, shipped));
        var damage = game.Record<CombatDamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Empty(damage);
        Assert.False(game.Alice.HasLost);
    }

    // CR 510.3a: the draw never resolves against the last opponent. With another left, it does.
    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    public async Task BothBotsTakeTheWinThatComesBeforeTheDraw(bool shipped, int seats)
    {
        using var game = OneCardLeft(seats);
        game.Bob.LoseLife(19);
        game.SetAgent(game.Alice, Bot(game.Alice, shipped));

        await game.RunTurnAsync(game.Alice);

        Assert.False(game.Alice.HasLost);
        Assert.Equal(seats == 2, game.Bob.HasLost);
    }

    /// <summary>A trigger that waits in a fork keeps its dealer, its damaged player and its chooser, and resolves apart from
    /// the live game (CR 603.2, 608.2h).</summary>
    [Theory]
    [InlineData("Brood Sliver")]
    [InlineData("Synapse Sliver")]
    [InlineData("Edric, Spymaster of Trest")]
    [InlineData("Hammer of Ruin")]
    [InlineData("Fynn, the Fangbearer")]
    [InlineData("Curse of Stalked Prey")]
    [InlineData("Haliya, Ascendant Cadet")]
    public async Task AForkResolvesTheWaitingTriggerLikeTheLiveGame(string name)
    {
        using var live = WatchedAttackCohortInAGameTests.Seats(4);
        var watcher = (Permanent)live.Place(live.Alice, name);
        var ofAnother = name is "Brood Sliver" or "Synapse Sliver" or "Edric, Spymaster of Trest";
        var side = ofAnother ? live.Bob : live.Alice;
        var attacker = new WatchedCreatureFixtures.Creature(
            Type: name is "Brood Sliver" or "Synapse Sliver" ? CardSubtype.Sliver : null,
            Keyword: name == "Fynn, the Fangbearer" ? "Deathtouch" : null,
            Counter: name == "Haliya, Ascendant Cadet" ? CounterType.PlusOnePlusOne : null).Place(live, side);
        attacker.ClearSummoningSickness();
        if (name == "Curse of Stalked Prey") watcher.AttachAura(live.Carol);
        if (name == "Hammer of Ruin")
        {
            watcher.AttachTo(attacker);
            live.Script(side).QueueTargets([live.Place(live.Carol, "Bonesplitter")]);
        }
        SandboxGame? fork = null;
        live.Script(side).QueueAttackers(new CombatPlan([new(attacker, live.Carol)]));
        live.Script(side).QueueYesNo(true);
        live.Script(side).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            Assert.Single(live.Services.Stack.GetAll());
            fork = SandboxGame.From(live.Players, new GameRandom(7570), _ =>
            {
                var script = new ScriptedAgent { PlainAnswers = true };
                script.QueueYesNo(true);
                return script;
            }, live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
            return PriorityAction.Pass;
        });

        var before = Seats(live.Players);
        await live.RunTurnAsync(side);
        Assert.NotNull(fork);
        Assert.True(fork.State.IsComplete);
        Assert.Single(fork.Game.Services.Stack.GetAll());
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        Assert.Empty(fork.Game.Services.Stack.GetAll());
        Assert.NotEqual(before, Seats(live.Players));
        Assert.Equal(Seats(live.Players), Seats(fork.Game.Players));

        static string Seats(IReadOnlyList<Player> players) => string.Join(" | ", players.Select(p =>
            (p.LifeTotal, p.PoisonCounters, p.Zones.Hand.Count, p.Zones.Battlefield.Count, p.Zones.Graveyard.Count,
                p.Zones.Battlefield.CardsView.OfType<Permanent>().Sum(c => c.Counters.Count(CounterType.PlusOnePlusOne)))));
    }
}
